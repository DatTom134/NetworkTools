using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class Topology3DWindow : Window
{
    private readonly Topology3DSpaceService _spaceConfigService = new();
    private Topology3DSpaceConfig _spaceConfig = new();
    private IReadOnlyList<InventoryDevice> _devices = Array.Empty<InventoryDevice>();
    private IReadOnlyList<DiagramLink> _links = Array.Empty<DiagramLink>();
    private bool _initialized;
    private bool _pageReady;

    public event Action<InventoryDevice>? OpenInDeviceProfileRequested;

    public Topology3DWindow()
    {
        InitializeComponent();
        Width = Math.Max(980, SystemParameters.WorkArea.Width * 0.92);
        Height = Math.Max(660, SystemParameters.WorkArea.Height * 0.90);
        Loaded += async (_, _) => await InitializeWebViewAsync();
    }

    public void UpdateData(
        IReadOnlyList<InventoryDevice> devices,
        IReadOnlyList<DiagramLink> links,
        Topology3DSpaceConfig spaceConfig)
    {
        _devices = devices;
        _links = links;
        _spaceConfig = spaceConfig;
        if (_pageReady)
        {
            _ = PushDataAsync();
        }
    }

    private async Task InitializeWebViewAsync()
    {
        if (_initialized)
        {
            return;
        }

        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetworkTools",
                "WebView2");
            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await topology3dWebView.EnsureCoreWebView2Async(env);

            string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Topology3D");
            topology3dWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "topology3d.local",
                assetsDir,
                CoreWebView2HostResourceAccessKind.Allow);

            topology3dWebView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
            topology3dWebView.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess)
                {
                    _pageReady = true;
                    await PushDataAsync();
                }
            };
            topology3dWebView.Source = new Uri("https://topology3d.local/topology3d.html");
            _initialized = true;
        }
        catch (Exception ex)
        {
            topology3dWebView.Visibility = Visibility.Collapsed;
            lblFallback.Visibility = Visibility.Visible;
            lblFallback.Text =
                "Không thể khởi tạo Sơ đồ 3D (WebView2 Runtime chưa sẵn sàng trên máy này).\n" +
                $"Chi tiết: {ex.Message}";
        }
    }

    private const int MaxExportPngBytes = 15 * 1024 * 1024;
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    internal static bool IsTrustedTopologySource(string? source) =>
        Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(uri.Host, "topology3d.local", StringComparison.OrdinalIgnoreCase);

    private static bool HasValidPngHeader(byte[] bytes)
    {
        if (bytes.Length < PngSignature.Length)
        {
            return false;
        }

        for (int i = 0; i < PngSignature.Length; i++)
        {
            if (bytes[i] != PngSignature[i])
            {
                return false;
            }
        }

        return true;
    }

    private async void WebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsTrustedTopologySource(e.Source))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            string? msgType = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;

            if (msgType == "ready")
            {
                _pageReady = true;
                await PushDataAsync();
            }
            else if (msgType == "saveSpaceConfig" && doc.RootElement.TryGetProperty("spaceConfig", out var cfgProp))
            {
                Topology3DSpaceConfig? updated = JsonSerializer.Deserialize<Topology3DSpaceConfig>(
                    cfgProp.GetRawText(),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (updated is not null && updated.Buildings.Count > 0)
                {
                    updated.Elements ??= new List<Topology3DElement>();
                    updated.DevicePositions ??= new List<Topology3DDevicePosition>();
                    updated.HiddenDeviceIds ??= new List<Guid>();
                    _spaceConfig = updated;
                    await Task.Run(() => _spaceConfigService.Save(_spaceConfig));
                }
            }
            else if (msgType == "save3DLayout")
            {
                var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                if (doc.RootElement.TryGetProperty("buildings", out var bProp))
                {
                    List<Topology3DBuilding>? updatedBuildings = JsonSerializer.Deserialize<List<Topology3DBuilding>>(bProp.GetRawText(), jsonOpts);
                    if (updatedBuildings is not null && updatedBuildings.Count > 0)
                    {
                        _spaceConfig.Buildings = updatedBuildings;
                    }
                }

                if (doc.RootElement.TryGetProperty("elements", out var elProp))
                {
                    _spaceConfig.Elements = JsonSerializer.Deserialize<List<Topology3DElement>>(elProp.GetRawText(), jsonOpts) ?? new();
                }

                if (doc.RootElement.TryGetProperty("devicePositions", out var posProp))
                {
                    _spaceConfig.DevicePositions = JsonSerializer.Deserialize<List<Topology3DDevicePosition>>(posProp.GetRawText(), jsonOpts) ?? new();
                }

                if (doc.RootElement.TryGetProperty("hiddenDeviceIds", out var hidProp))
                {
                    _spaceConfig.HiddenDeviceIds = JsonSerializer.Deserialize<List<Guid>>(hidProp.GetRawText(), jsonOpts) ?? new();
                }

                if (doc.RootElement.TryGetProperty("customLinks", out var linkProp))
                {
                    _spaceConfig.CustomLinks = JsonSerializer.Deserialize<List<Topology3DCustomLink>>(linkProp.GetRawText(), jsonOpts) ?? new();
                }

                await Task.Run(() => _spaceConfigService.Save(_spaceConfig));
            }
            else if (msgType == "exportPng")
            {
                string? dataUrl = doc.RootElement.TryGetProperty("dataUrl", out var dataProp) ? dataProp.GetString() : null;
                if (!string.IsNullOrWhiteSpace(dataUrl))
                {
                    int commaIdx = dataUrl.IndexOf(',');
                    string base64 = commaIdx >= 0 ? dataUrl[(commaIdx + 1)..] : dataUrl;
                    if (base64.Length > (MaxExportPngBytes * 4L / 3L) + 16)
                    {
                        return;
                    }

                    byte[] bytes = Convert.FromBase64String(base64);
                    if (bytes.Length > MaxExportPngBytes || !HasValidPngHeader(bytes))
                    {
                        return;
                    }

                    var dlg = new Microsoft.Win32.SaveFileDialog
                    {
                        Title = "Xuất ảnh Sơ đồ 2D/3D",
                        Filter = "PNG Image (*.png)|*.png",
                        FileName = $"SoDo_NetworkTools_{DateTime.Now:yyyyMMdd_HHmmss}.png"
                    };
                    if (dlg.ShowDialog(this) == true)
                    {
                        await File.WriteAllBytesAsync(dlg.FileName, bytes);
                    }
                }
            }
            else if (msgType == "openProfile")
            {
                string? ip = doc.RootElement.TryGetProperty("ipAddress", out var ipProp) ? ipProp.GetString() : null;
                Guid devId = doc.RootElement.TryGetProperty("deviceId", out var idProp) && Guid.TryParse(idProp.GetString(), out Guid parsed)
                    ? parsed
                    : Guid.Empty;
                InventoryDevice? target = _devices.FirstOrDefault(d => devId != Guid.Empty && d.DeviceId == devId)
                    ?? (!string.IsNullOrWhiteSpace(ip)
                        ? _devices.FirstOrDefault(d => string.Equals(d.IpAddress, ip, StringComparison.OrdinalIgnoreCase))
                        : null);
                if (target is not null)
                {
                    OpenInDeviceProfileRequested?.Invoke(target);
                }
            }
        }
        catch
        {
            // Ignore malformed messages from WebView2.
        }
    }

    private async Task PushDataAsync()
    {
        if (!_pageReady || topology3dWebView.CoreWebView2 is null)
        {
            return;
        }

        var devices = _devices
            .Select(d => new
            {
                deviceId = d.DeviceId.ToString(),
                ipAddress = d.IpAddress,
                hostname = d.Hostname,
                deviceType = d.DeviceType,
                status = d.CurrentStatus,
                macAddress = d.MacAddress,
                location = d.Location,
                networkCidr = d.NetworkCidr,
                isWatchlisted = d.IsWatchlisted
            })
            .ToList();

        var links = _links.Select(l => new
        {
            fromDeviceId = l.FromDeviceId.ToString(),
            toDeviceId = l.ToDeviceId.ToString(),
            fromPort = l.FromPort,
            toPort = l.ToPort,
            linkType = l.LinkType
        }).ToList();

        var spaceConfig = new
        {
            buildings = _spaceConfig.Buildings.Select(b => new
            {
                name = b.Name,
                floorCount = b.FloorCount,
                floorPoints = b.FloorPoints?.Select(pt => new { x = pt.X, z = pt.Z }).ToList()
            }).ToList(),
            mappings = _spaceConfig.Mappings.Select(m => new { key = m.Key, buildingName = m.BuildingName, floorNumber = m.FloorNumber }).ToList(),
            elements = (_spaceConfig.Elements ?? new List<Topology3DElement>()).Select(e => new
            {
                id = e.Id,
                kind = e.Kind,
                buildingName = e.BuildingName,
                floorNumber = e.FloorNumber,
                label = e.Label,
                color = e.Color,
                x1 = e.X1,
                z1 = e.Z1,
                x2 = e.X2,
                z2 = e.Z2,
                points = e.Points?.Select(pt => new { x = pt.X, z = pt.Z }).ToList()
            }).ToList(),
            devicePositions = (_spaceConfig.DevicePositions ?? new List<Topology3DDevicePosition>()).Select(p => new
            {
                deviceId = p.DeviceId.ToString(),
                buildingName = p.BuildingName,
                floorNumber = p.FloorNumber,
                x = p.X,
                z = p.Z
            }).ToList(),
            hiddenDeviceIds = (_spaceConfig.HiddenDeviceIds ?? new List<Guid>()).Select(g => g.ToString()).ToList()
        };

        string json = JsonSerializer.Serialize(new { devices, links, spaceConfig });
        await topology3dWebView.ExecuteScriptAsync($"window.updateTopology3D({json});");
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            BtnMaximizeRestore_Click(sender, e);
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void BtnMaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            RootChrome.Margin = new Thickness(12);
            RootChrome.CornerRadius = new CornerRadius(18);
        }
        else
        {
            WindowState = WindowState.Maximized;
            RootChrome.Margin = new Thickness(0);
            RootChrome.CornerRadius = new CornerRadius(0);
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
