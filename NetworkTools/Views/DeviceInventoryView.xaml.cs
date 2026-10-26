using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NetworkTools;

/// <summary>
/// Trang danh mục thiết bị hiển thị bên trong vùng nội dung chính của MainWindow.
/// </summary>
public partial class DeviceInventoryView : UserControl
{
    private readonly DeviceInventoryService _service = new();
    private readonly ObservableCollection<InventoryDevice> _inventory = new();
    private bool _isInitializing;

    public DeviceInventoryView()
    {
        InitializeComponent();
        _isInitializing = true;
        foreach (InventoryDevice device in _service.Load())
        {
            _inventory.Add(device);
        }

        itemsDeviceCards.ItemsSource = _inventory;
        _isInitializing = false;
        RefreshCounters();
    }

    /// <summary>
    /// Hợp nhất kết quả quét gần nhất vào danh mục lưu trữ mà không mở cửa sổ riêng.
    /// </summary>
    public void RefreshFromScan(IEnumerable<HostScanResult> scanResults)
    {
        List<HostScanResult> latestScan = scanResults.ToList();
        if (latestScan.Count > 0)
        {
            DeviceInventoryService.MergeScanResults(_inventory, latestScan);
            try
            {
                _service.Save(_inventory);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"Không thể lưu tự động danh mục thiết bị.\n{ex.Message}",
                    "NetworkTools — lỗi lưu dữ liệu",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        RefreshCounters();
        ApplySearchFilter();
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplySearchFilter();

    private void ApplySearchFilter()
    {
        string query = txtDeviceSearch.Text.Trim();
        IEnumerable<InventoryDevice> filtered = _inventory.Where(device =>
            string.IsNullOrWhiteSpace(query) ||
            device.IpAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.Hostname.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.MacAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.Manufacturer.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.DeviceType.Contains(query, StringComparison.OrdinalIgnoreCase));

        itemsDeviceCards.ItemsSource = filtered.ToList();
    }

    private void DeviceType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || !IsLoaded)
        {
            return;
        }

        RefreshCounters();
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _service.Save(_inventory);
            RefreshCounters();
            MessageBox.Show(
                Window.GetWindow(this),
                "Danh mục thiết bị đã được lưu.",
                "NetworkTools",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                $"Không thể lưu danh mục thiết bị.\n{ex.Message}",
                "NetworkTools",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void RefreshCounters()
    {
        txtTotalCount.Text = _inventory.Count.ToString("N0");
        txtOnlineCount.Text = _inventory.Count(x => x.Status == "Online").ToString("N0");
        txtMacCount.Text = _inventory.Count(x => !string.IsNullOrWhiteSpace(x.MacAddress) && x.MacAddress != "—").ToString("N0");
        txtUnclassifiedCount.Text = _inventory.Count(x => x.DeviceType == "Chưa phân loại").ToString("N0");
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Xuất danh mục thiết bị",
            Filter = "CSV UTF-8 (*.csv)|*.csv",
            FileName = $"NetworkTools_Inventory_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            static string EscapeCsv(string? value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
            var lines = new List<string>
            {
                "IP,Hostname,MAC,Manufacturer,DeviceType,Status,PingMs,OpenTcpPorts,FirstSeen,LastSeen,Notes"
            };
            lines.AddRange(_inventory.Select(device => string.Join(",", new[]
            {
                device.IpAddress,
                device.Hostname,
                device.MacAddress,
                device.Manufacturer,
                device.DeviceType,
                device.Status,
                device.PingMs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                device.OpenTcpPorts,
                device.FirstSeen.ToString("O"),
                device.LastSeen.ToString("O"),
                device.Notes
            }.Select(EscapeCsv))));

            File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, lines), new UTF8Encoding(true));
            MessageBox.Show(Window.GetWindow(this), "Đã xuất danh mục thiết bị.", "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Không thể xuất CSV", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
