using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Trang riêng quản lý tập trung theo Thiết bị (1 thiết bị hỗ trợ 0, 1 hoặc nhiều IP và thuộc tính mở rộng).
/// </summary>
public partial class DeviceManagementView : UserControl
{
    private static readonly string[] DeviceTypeOptions =
    {
        "Chưa phân loại", "Máy tính", "Máy tính nhỏ (Mini PC)", "Máy tính công nghiệp",
        "Máy in", "Switch", "Switch core", "Router Wi-Fi", "Access Point",
        "Firewall", "Laptop", "Điện thoại", "Camera", "Server", "NAS", "Khác"
    };

    private static readonly string[] AllocationStateOptions =
    {
        "Đang sử dụng", "Giữ chỗ / Tạm vắng", "Đã thu hồi"
    };

    private readonly DeviceInventoryService _service = new();
    private readonly DeviceAuditLogService _auditLogService = new();
    private readonly ObservableCollection<InventoryDevice> _devices = new();
    private readonly ObservableCollection<string> _editingAssignedIps = new();
    private readonly ObservableCollection<string> _editingComponents = new();
    private readonly ObservableCollection<CustomAttrRow> _editingAttributes = new();
    private readonly ICollectionView _devicesView;
    private List<InventoryDevice> _baselineSnapshot = new();
    private InventoryDevice? _editingDevice;
    private string? _loadedStorageStamp;
    private bool _isLoading;

    public DeviceManagementView()
    {
        InitializeComponent();
        _devicesView = CollectionViewSource.GetDefaultView(_devices);
        _devicesView.Filter = FilterDevice;
        _devicesView.SortDescriptions.Add(new SortDescription(nameof(InventoryDevice.Hostname), ListSortDirection.Ascending));
        _devicesView.SortDescriptions.Add(new SortDescription(nameof(InventoryDevice.Ipv4SortKey), ListSortDirection.Ascending));
        lstMasterDevices.ItemsSource = _devicesView;
        lstAssignedIps.ItemsSource = _editingAssignedIps;
        lstAttachedComponents.ItemsSource = _editingComponents;
        lstEditCustomAttributes.ItemsSource = _editingAttributes;
        cmbEditDeviceType.ItemsSource = DeviceTypeOptions;
        cmbEditDeviceType.SelectedItem = "Chưa phân loại";
        cmbEditAllocationState.ItemsSource = AllocationStateOptions;
        cmbEditAllocationState.SelectedItem = "Đang sử dụng";
        EnterCreateMode();
    }

    private void DeviceManagementView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (MasterDetailGrid is null)
        {
            return;
        }

        MasterDetailGrid.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width < 760 ? 230 : 320);
    }

    public async Task ReloadFromStorageAsync(bool forceReload = false)
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        try
        {
            string stamp = await Task.Run(() => _service.GetStorageStamp());
            if (!forceReload && string.Equals(stamp, _loadedStorageStamp, StringComparison.Ordinal))
            {
                return;
            }

            List<InventoryDevice> loaded = await Task.Run(() => _service.Load());
            _devices.Clear();
            foreach (InventoryDevice d in loaded)
            {
                _devices.Add(d);
            }

            _baselineSnapshot = loaded.Select(CloneDevice).ToList();
            _loadedStorageStamp = stamp;
            RefreshDuplicateHostnameCounts();
            _devicesView.Refresh();
            UpdateListCount();

            if (_editingDevice is not null)
            {
                InventoryDevice? matched = _devices.FirstOrDefault(d => d.DeviceId == _editingDevice.DeviceId)
                    ?? _devices.FirstOrDefault(d => string.Equals(d.IpAddress, _editingDevice.IpAddress, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    lstMasterDevices.SelectedItem = matched;
                }
                else
                {
                    EnterCreateMode();
                }
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    private bool FilterDevice(object item)
    {
        if (item is not InventoryDevice d) return false;
        string q = txtDeviceListSearch?.Text?.Trim() ?? string.Empty;
        if (q.Length == 0) return true;
        return Contains(d.Hostname, q) || Contains(d.AssetTag, q) || Contains(d.DeviceType, q) ||
               Contains(d.Owner, q) || Contains(d.Location, q) || Contains(d.MacAddress, q) ||
               Contains(d.NetworkCidr, q) || d.AllAssignedIps.Any(ip => Contains(ip, q));
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void UpdateListCount()
    {
        txtDeviceListCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
    }

    private void TxtDeviceListSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _devicesView.Refresh();
        UpdateListCount();
    }

    private async void BtnReload_Click(object sender, RoutedEventArgs e) =>
        await ReloadFromStorageAsync(forceReload: true);

    private async void BtnImportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CsvImportWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.ImportCompleted)
        {
            await ReloadFromStorageAsync(forceReload: true);
            ToastHost.Show("Nhập CSV thành công", dialog.ImportSummaryMessage, ToastKind.Success);
        }
    }

    private void BtnNewDevice_Click(object sender, RoutedEventArgs e)
    {
        lstMasterDevices.SelectedItem = null;
        EnterCreateMode();
    }

    private void LstMasterDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (lstMasterDevices.SelectedItem is InventoryDevice selected)
        {
            LoadDeviceIntoEditor(selected);
        }
    }

    private void EnterCreateMode()
    {
        _editingDevice = null;
        txtEditorModeTitle.Text = "Chế độ: Thêm thiết bị mới";
        txtEditorModeSubtitle.Text = "Tên thiết bị và mã tài sản là định danh chính; địa chỉ IP có thể gắn 0, 1 hoặc nhiều IP.";
        txtEditorDeviceId.Text = "ID: Mới";
        brdDuplicateNameBadge.Visibility = Visibility.Collapsed;
        btnDeleteDevice.IsEnabled = false;

        txtEditHostname.Clear();
        cmbEditDeviceType.SelectedItem = "Chưa phân loại";
        cmbEditAllocationState.SelectedItem = "Đang sử dụng";
        txtEditAssetTag.Clear();
        txtEditOwner.Clear();
        txtEditLocation.Clear();
        txtEditCidr.Clear();
        txtEditMac.Clear();
        txtEditManufacturer.Clear();
        txtEditNotes.Clear();
        txtAddAssignedIp.Clear();
        txtAddComponent.Clear();
        _editingAssignedIps.Clear();
        _editingComponents.Clear();
        _editingAttributes.Clear();
        txtEditHostname.Focus();
    }

    private void LoadDeviceIntoEditor(InventoryDevice device)
    {
        _editingDevice = device;
        string displayName = string.IsNullOrWhiteSpace(device.Hostname) || device.Hostname == "—"
            ? (string.IsNullOrWhiteSpace(device.AssetTag) ? device.IpAddress : device.AssetTag)
            : device.Hostname;
        txtEditorModeTitle.Text = $"Hồ sơ: {displayName}";
        txtEditorModeSubtitle.Text = $"Loại: {device.DeviceType} · Trạng thái: {device.CurrentStatus}";
        txtEditorDeviceId.Text = $"ID: {device.DeviceId.ToString()[..8]}";
        if (device.HasDuplicateHostname)
        {
            txtDuplicateNameBadge.Text = device.DuplicateHostnameBadge;
            brdDuplicateNameBadge.Visibility = Visibility.Visible;
        }
        else
        {
            brdDuplicateNameBadge.Visibility = Visibility.Collapsed;
        }
        btnDeleteDevice.IsEnabled = true;

        txtEditHostname.Text = device.Hostname == "—" ? string.Empty : device.Hostname;
        cmbEditDeviceType.SelectedItem = DeviceTypeOptions.Contains(device.DeviceType) ? device.DeviceType : "Chưa phân loại";
        cmbEditAllocationState.SelectedItem = AllocationStateOptions.Contains(device.AllocationState) ? device.AllocationState : "Đang sử dụng";
        txtEditAssetTag.Text = device.AssetTag;
        txtEditOwner.Text = device.Owner;
        txtEditLocation.Text = device.Location;
        txtEditCidr.Text = device.NetworkCidr;
        txtEditMac.Text = device.MacAddress == "—" ? string.Empty : device.MacAddress;
        txtEditManufacturer.Text = device.Manufacturer == "—" ? string.Empty : device.Manufacturer;
        txtEditNotes.Text = device.Notes;
        txtAddAssignedIp.Clear();
        txtAddComponent.Clear();

        _editingAssignedIps.Clear();
        foreach (string ip in device.AllAssignedIps)
        {
            _editingAssignedIps.Add(ip);
        }

        _editingComponents.Clear();
        if (device.AttachedComponents is not null)
        {
            foreach (string component in device.AttachedComponents)
            {
                _editingComponents.Add(component);
            }
        }

        _editingAttributes.Clear();
        if (device.CustomAttributes is not null)
        {
            foreach (var pair in device.CustomAttributes.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                _editingAttributes.Add(new CustomAttrRow(pair.Key, pair.Value));
            }
        }
    }

    private void BtnResetForm_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is not null)
        {
            LoadDeviceIntoEditor(_editingDevice);
        }
        else
        {
            EnterCreateMode();
        }
    }

    private void BtnAddAssignedIp_Click(object sender, RoutedEventArgs e)
    {
        string ip = txtAddAssignedIp.Text?.Trim() ?? string.Empty;
        if (!IPAddress.TryParse(ip, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            MessageBox.Show(Window.GetWindow(this), "Địa chỉ IPv4 không hợp lệ.", "IP không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            txtAddAssignedIp.Focus();
            return;
        }

        if (_editingAssignedIps.Any(x => string.Equals(x, ip, StringComparison.OrdinalIgnoreCase)))
        {
            txtAddAssignedIp.Clear();
            return;
        }

        // Cảnh báo nếu IP này đang được gắn cho một thiết bị khác (không chặn nếu có lý do đặc biệt).
        InventoryDevice? conflictOwner = _devices.FirstOrDefault(d =>
            !ReferenceEquals(d, _editingDevice) &&
            d.AllAssignedIps.Any(assigned => string.Equals(assigned, ip, StringComparison.OrdinalIgnoreCase)));
        if (conflictOwner is not null)
        {
            MessageBoxResult proceed = MessageBox.Show(
                Window.GetWindow(this),
                $"IP {ip} hiện đã được gắn cho thiết bị \"{conflictOwner.Hostname}\" ({conflictOwner.DeviceType}).\nBạn vẫn muốn gắn IP này?",
                "Cảnh báo trùng IP",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (proceed != MessageBoxResult.Yes)
            {
                return;
            }
        }

        _editingAssignedIps.Add(ip);
        txtAddAssignedIp.Clear();
        txtAddAssignedIp.Focus();
    }

    private void BtnRemoveAssignedIp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string ip })
        {
            _editingAssignedIps.Remove(ip);
        }
    }

    private void BtnAddComponent_Click(object sender, RoutedEventArgs e)
    {
        string component = txtAddComponent.Text?.Trim() ?? string.Empty;
        if (component.Length == 0)
        {
            return;
        }

        _editingComponents.Add(component);
        txtAddComponent.Clear();
        txtAddComponent.Focus();
    }

    private void BtnRemoveComponent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string component })
        {
            _editingComponents.Remove(component);
        }
    }

    private void BtnAddCustomAttr_Click(object sender, RoutedEventArgs e)
    {
        string key = txtNewAttrKey.Text?.Trim() ?? string.Empty;
        string val = txtNewAttrValue.Text?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return;
        }

        CustomAttrRow? existing = _editingAttributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _editingAttributes.Remove(existing);
        }

        _editingAttributes.Add(new CustomAttrRow(key, val));
        txtNewAttrKey.Clear();
        txtNewAttrValue.Clear();
        txtNewAttrKey.Focus();
    }

    private void BtnRemoveCustomAttr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            CustomAttrRow? existing = _editingAttributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                _editingAttributes.Remove(existing);
            }
        }
    }

    private async void BtnSaveDevice_Click(object sender, RoutedEventArgs e)
    {
        string hostname = txtEditHostname.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(hostname) && string.IsNullOrWhiteSpace(txtEditAssetTag.Text) && _editingAssignedIps.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Hãy nhập ít nhất Tên thiết bị (Hostname), Mã tài sản hoặc 1 địa chỉ IP.", "Thiếu thông tin", MessageBoxButton.OK, MessageBoxImage.Warning);
            txtEditHostname.Focus();
            return;
        }

        string cidr = txtEditCidr.Text?.Trim() ?? string.Empty;
        if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
        {
            MessageBox.Show(Window.GetWindow(this), "Dải mạng CIDR phải hợp lệ, ví dụ 192.168.1.0/24.", "CIDR không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            txtEditCidr.Focus();
            return;
        }

        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CustomAttrRow row in _editingAttributes)
        {
            attrs[row.Key] = row.Value;
        }

        bool isNew = _editingDevice is null;
        InventoryDevice target = _editingDevice ?? new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            FirstSeen = DateTime.Now,
            LastSeen = DateTime.MinValue,
            OpenTcpPorts = "Not scanned"
        };

        target.IpAddress = _editingAssignedIps.Count > 0 ? _editingAssignedIps[0] : "—";
        target.AdditionalIps = _editingAssignedIps.Skip(1).ToList();
        target.NetworkCidr = cidr.Length > 0 ? NormalizeCidr(cidr) : string.Empty;
        target.Hostname = string.IsNullOrWhiteSpace(hostname) ? "—" : hostname;
        target.DeviceType = cmbEditDeviceType.SelectedItem as string ?? "Chưa phân loại";
        target.AllocationState = cmbEditAllocationState.SelectedItem as string ?? "Đang sử dụng";
        target.MacAddress = string.IsNullOrWhiteSpace(txtEditMac.Text) ? "—" : txtEditMac.Text.Trim();
        target.Manufacturer = string.IsNullOrWhiteSpace(txtEditManufacturer.Text) ? "—" : txtEditManufacturer.Text.Trim();
        target.AssetTag = txtEditAssetTag.Text?.Trim() ?? string.Empty;
        target.Owner = txtEditOwner.Text?.Trim() ?? string.Empty;
        target.Location = txtEditLocation.Text?.Trim() ?? string.Empty;
        target.Notes = txtEditNotes.Text?.Trim() ?? string.Empty;
        target.AttachedComponents = _editingComponents.ToList();
        target.CustomAttributes = attrs;

        if (isNew)
        {
            _devices.Add(target);
        }

        await PersistChangesAsync(isNew ? "AddDevicePage" : "EditDevicePage");
        RefreshDuplicateHostnameCounts();
        _devicesView.Refresh();
        UpdateListCount();
        lstMasterDevices.SelectedItem = target;
        LoadDeviceIntoEditor(target);

        ToastHost.Show(
            isNew ? "Đã thêm thiết bị mới" : "Đã cập nhật thiết bị",
            $"{target.Hostname} ({target.DeviceType}) — {target.AllAssignedIps.Count()} IP đã gắn.",
            ToastKind.Success);

        if (target.HasDuplicateHostname && string.IsNullOrWhiteSpace(target.AssetTag) && string.IsNullOrWhiteSpace(target.Location))
        {
            ToastHost.Show(
                "Lưu ý: Thiết bị trùng tên",
                $"Có {target.DuplicateHostnameCount} thiết bị cùng tên \"{target.Hostname}\". Nên nhập thêm Mã tài sản hoặc Vị trí để dễ phân biệt.",
                ToastKind.Warning);
        }
    }

    private async void BtnDeleteDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null)
        {
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            Window.GetWindow(this),
            $"Bạn có chắc muốn xóa thiết bị \"{_editingDevice.Hostname}\" (IP: {_editingDevice.IpAddress}) khỏi danh mục?",
            "Xác nhận xóa thiết bị",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        string removedName = _editingDevice.Hostname;
        _devices.Remove(_editingDevice);
        await PersistChangesAsync("DeleteDevicePage");
        RefreshDuplicateHostnameCounts();
        _devicesView.Refresh();
        UpdateListCount();
        EnterCreateMode();

        ToastHost.Show("Đã xóa thiết bị", $"Đã xóa \"{removedName}\" khỏi danh mục và ghi vào AuditLog.", ToastKind.Warning);
    }

    private void RefreshDuplicateHostnameCounts()
    {
        var counts = _devices
            .Where(d => !string.IsNullOrWhiteSpace(d.Hostname) && d.Hostname.Trim() != "—")
            .GroupBy(d => d.Hostname.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (InventoryDevice device in _devices)
        {
            string name = device.Hostname?.Trim() ?? string.Empty;
            device.DuplicateHostnameCount = !string.IsNullOrWhiteSpace(name) && name != "—" && counts.TryGetValue(name, out int count)
                ? count
                : 1;
        }
    }

    private async Task PersistChangesAsync(string source)
    {
        List<InventoryDevice> snapshot = _devices.Select(CloneDevice).ToList();
        List<DeviceAuditLogEntry> auditEntries = DeviceAuditLogService.DiffDevices(_baselineSnapshot, snapshot, source);

        _loadedStorageStamp = await Task.Run(() =>
        {
            _service.Save(snapshot);
            if (auditEntries.Count > 0)
            {
                _auditLogService.AppendEntries(auditEntries);
            }

            return _service.GetStorageStamp();
        });

        _baselineSnapshot = snapshot.Select(CloneDevice).ToList();
    }

    private static bool IsValidIpv4Cidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0], out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        return int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int prefix) && prefix is >= 0 and <= 32;
    }

    private static string NormalizeCidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        int prefix = int.Parse(parts[1], CultureInfo.InvariantCulture);
        SubnetInfo info = new NetworkCalculator().CalculateSubnet(parts[0], prefix);
        return $"{info.NetworkAddress}/{prefix}";
    }

    private static InventoryDevice CloneDevice(InventoryDevice d) => new()
    {
        DeviceId = d.DeviceId == Guid.Empty ? Guid.NewGuid() : d.DeviceId,
        AssetTag = d.AssetTag,
        Owner = d.Owner,
        AllocationState = string.IsNullOrWhiteSpace(d.AllocationState) ? "Đang sử dụng" : d.AllocationState,
        AttachedComponents = d.AttachedComponents is not null ? new List<string>(d.AttachedComponents) : new List<string>(),
        CustomAttributes = d.CustomAttributes is not null
            ? new Dictionary<string, string>(d.CustomAttributes, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        AdditionalIps = d.AdditionalIps is not null ? new List<string>(d.AdditionalIps) : new List<string>(),
        IpAddress = d.IpAddress,
        Hostname = d.Hostname,
        MacAddress = d.MacAddress,
        Manufacturer = d.Manufacturer,
        DeviceType = d.DeviceType,
        OpenTcpPorts = d.OpenTcpPorts,
        TcpRefusedPortCount = d.TcpRefusedPortCount,
        Status = d.Status,
        PingMs = d.PingMs,
        LastSeen = d.LastSeen,
        FirstSeen = d.FirstSeen,
        Notes = d.Notes,
        NetworkCidr = d.NetworkCidr,
        Location = d.Location,
        LastProbeAt = d.LastProbeAt,
        LastProbeMethod = d.LastProbeMethod,
        LastProbeSummary = d.LastProbeSummary,
        LastStatusReason = d.LastStatusReason
    };

    public sealed record CustomAttrRow(string Key, string Value);
}
