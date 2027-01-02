using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace NetworkTools;

/// <summary>
/// Trang danh mục thiết bị hiển thị bên trong vùng nội dung chính của MainWindow.
/// </summary>
public partial class DeviceInventoryView : UserControl
{
    // Các loại thiết bị lấy tập trung từ DeviceTypeService để đồng bộ giữa mọi công ty và mọi trang.
    private readonly DeviceTypeService _deviceTypeService = new();
    private List<string> _deviceTypeOptions = new();
    private readonly DeviceInventoryService _service = new();
    private List<InventoryDevice> _baselineSnapshot = new();
    private readonly BatchObservableCollection<InventoryDevice> _inventory = new();
    private readonly SelectedIpPingService _selectedIpPingService = new();
    private ICollectionView _inventoryView = null!;
    private CancellationTokenSource? _selectedPingCancellationTokenSource;
    private bool _isInitializing;
    private string? _loadedStorageStamp;
    private System.Windows.Threading.DispatcherTimer? _searchDebounceTimer;

    private void OnDeviceTypesChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            string? selected = cboInventoryTypeFilter.SelectedItem as string;
            _deviceTypeOptions = _deviceTypeService.Load();
            List<string> items = new[] { "Tất cả loại thiết bị" }.Concat(_deviceTypeOptions).ToList();
            cboInventoryTypeFilter.ItemsSource = items;
            cboInventoryTypeFilter.SelectedItem = selected is not null && items.Contains(selected)
                ? selected
                : "Tất cả loại thiết bị";
        }));
    }

    public DeviceInventoryView()
    {
        InitializeComponent();
        _isInitializing = true;
        _inventoryView = CollectionViewSource.GetDefaultView(_inventory);
        _inventoryView.Filter = FilterInventory;
        _inventoryView.SortDescriptions.Add(
            new SortDescription(nameof(InventoryDevice.Ipv4SortKey), ListSortDirection.Ascending));
        itemsDeviceCards.ItemsSource = _inventoryView;
        _deviceTypeOptions = _deviceTypeService.Load();
        cboInventoryTypeFilter.ItemsSource = new[] { "Tất cả loại thiết bị" }.Concat(_deviceTypeOptions).ToList();
        DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        Loaded += (_, _) =>
        {
            DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
            DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        };
        Unloaded += (_, _) => DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
        cboInventoryTypeFilter.SelectedIndex = 0;
        cboInventoryStatusFilter.ItemsSource = new[]
        {
            "Tất cả trạng thái", "Đang phản hồi", "ICMP phản hồi", "TCP có dịch vụ mở",
            "TCP chủ động từ chối", "Không phản hồi", "Dữ liệu cũ", "Chưa xác minh"
        };
        cboInventoryStatusFilter.SelectedIndex = 0;
        cboInventoryIpSort.SelectedIndex = 0;
        _isInitializing = false;
        RefreshCounters();
        UpdateInventorySelectionState();
    }

    private void DeviceInventoryView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (kpiInventoryGrid is null)
        {
            return;
        }

        kpiInventoryGrid.Columns = e.NewSize.Width < 760 ? 2 : 4;
    }

    /// <summary>
    /// Hợp nhất kết quả quét gần nhất vào danh mục lưu trữ mà không mở cửa sổ riêng.
    /// </summary>
    public async Task RefreshFromScanAsync(
        IEnumerable<HostScanResult> scanResults,
        string? scanCidr = null,
        DateTime? scanTimestampUtc = null,
        bool isCompleteSnapshot = true,
        bool processBindingObservations = true)
    {
        List<HostScanResult> latestScan = scanResults.ToList();
        if (processBindingObservations && !string.IsNullOrWhiteSpace(scanCidr))
        {
            DateTime observedAt = scanTimestampUtc?.ToUniversalTime() ?? DateTime.UtcNow;
            List<ScanObservation> observations = latestScan.Select(result => new ScanObservation
            {
                IpAddress = result.IpAddress,
                MacAddress = result.MacAddress,
                VlanOrSubnet = scanCidr.Trim(),
                ObservedAt = observedAt,
                EvidenceSource = "ARP_Cache"
            }).ToList();

            try
            {
                await Task.Run(() => _service.ProcessScanResults(
                    observations,
                    scanCidr.Trim(),
                    observedAt,
                    isCompleteSnapshot));
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is SecurityException ||
                ex is JsonException ||
                ex is ArgumentException ||
                ex is InvalidDataException)
            {
                MessageBox.Show(
                    Window.GetWindow(this),
                    $"Không thể đối chiếu và lưu trạng thái IP–MAC.\n{ex.Message}",
                    "NetworkTools — lỗi lưu trạng thái IP–MAC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        if (latestScan.Count > 0)
        {
            // Nạp snapshot mới nhất trước khi merge để không ghi đè chỉnh sửa vừa lưu từ trang quản lý hạ tầng.
            List<InventoryDevice> latestInventory = await Task.Run(() => _service.Load());
            List<InventoryDevice> baseline = latestInventory.Select(CloneDevice).ToList();
            _inventory.ReplaceAll(latestInventory);
            DeviceInventoryService.MergeScanResults(_inventory, latestScan, scanCidr);
            RefreshCounters();
            ApplySearchFilter();

            // Snapshot độc lập: dùng SaveMerged theo delta để không ghi đè chỉnh sửa hồ sơ diễn ra song song.
            List<InventoryDevice> snapshot = _inventory.Select(CloneDevice).ToList();
            try
            {
                (List<InventoryDevice> merged, string stamp) = await Task.Run(() =>
                {
                    List<InventoryDevice> saved = _service.SaveMerged(baseline, snapshot);
                    return (saved, _service.GetStorageStamp());
                });
                _baselineSnapshot = merged.Select(CloneDevice).ToList();
                _loadedStorageStamp = stamp;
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
        else
        {
            RefreshCounters();
        }
    }


    /// <summary>Nạp danh mục trên worker thread rồi cập nhật collection bằng một notification Reset.</summary>
    public async Task ReloadFromStorageAsync(bool forceReload = false)
    {
        // Kiểm tra metadata file trước; khi dữ liệu không đổi, điều hướng không cần deserialize JSON hoặc dựng lại danh sách.
        string currentStamp = await Task.Run(() => _service.GetStorageStamp());
        if (!forceReload && string.Equals(currentStamp, _loadedStorageStamp, StringComparison.Ordinal))
        {
            return;
        }

        List<InventoryDevice> loaded = await Task.Run(() => _service.Load());
        _inventory.ReplaceAll(loaded);
        _baselineSnapshot = loaded.Select(CloneDevice).ToList();
        _loadedStorageStamp = await Task.Run(() => _service.GetStorageStamp());
        ApplySearchFilter();
        RefreshCounters();
    }

    /// <summary>
    /// Cập nhật riêng kết quả ICMP của nhóm IP được chọn; giữ nguyên thông tin discovery TCP/DNS/MAC đã lưu.
    /// </summary>
    public async Task RefreshAfterSelectedPingAsync(IEnumerable<HostScanResult> pingResults, string? scanCidr = null)
    {
        List<HostScanResult> latestResults = pingResults.ToList();
        if (latestResults.Count == 0) return;

        List<InventoryDevice> latestInventory = await Task.Run(() => _service.Load());
        _inventory.ReplaceAll(latestInventory);

        var byIp = _inventory
            .Where(device => !string.IsNullOrWhiteSpace(device.IpAddress))
            .ToDictionary(device => device.IpAddress, StringComparer.OrdinalIgnoreCase);
        DateTime checkedAt = DateTime.Now;

        foreach (HostScanResult result in latestResults)
        {
            if (!byIp.TryGetValue(result.IpAddress, out InventoryDevice? device))
            {
                device = new InventoryDevice
                {
                    IpAddress = result.IpAddress,
                    NetworkCidr = scanCidr?.Trim() ?? string.Empty,
                    FirstSeen = checkedAt
                };
                _inventory.Add(device);
                byIp[result.IpAddress] = device;
            }

            // Ping nhóm chỉ kiểm tra ICMP. Không xóa hoặc giả lập kết quả TCP/DNS/MAC/OUI từ lần discovery trước.
            device.Status = result.IsAlive ? "IcmpOnline" :
                string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase) ? "Error" : "Timed out";
            device.PingMs = result.RoundtripTimeMs;
            device.LastProbeAt = checkedAt;
            device.LastProbeMethod = "ICMP (Ping lại nhóm)";
            device.LastProbeSummary = $"{result.Status}: {result.Details}";
            device.LastStatusReason = result.IsAlive
                ? $"Nhận ICMP Echo Reply từ {device.IpAddress}; RTT {result.RoundtripTimeMs} ms."
                : string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase)
                    ? $"Không thể hoàn tất phép kiểm tra ICMP: {result.Details}. Chưa đủ căn cứ kết luận thiết bị offline."
                    : "Không nhận được ICMP Echo Reply trong timeout. Điều này không chứng minh thiết bị đã tắt; có thể ICMP bị lọc. Các thông tin TCP/DNS/MAC trước đó được giữ nguyên.";

            if (result.IsAlive) device.LastSeen = checkedAt;
        }

        ApplySearchFilter();
        await SaveInventoryAsync(showMessage: false);
    }

    private static InventoryDevice CloneDevice(InventoryDevice device) => device.Clone();

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDebounceTimer is null)
        {
            _searchDebounceTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                ApplySearchFilter();
            };
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void InventoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplySearchFilter();

    private void InventoryIpSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _inventoryView is null || cboInventoryIpSort is null) return;

        _inventoryView.SortDescriptions.Clear();
        _inventoryView.SortDescriptions.Add(new SortDescription(
            nameof(InventoryDevice.Ipv4SortKey),
            cboInventoryIpSort.SelectedIndex == 1
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending));
        _inventoryView.Refresh();
        UpdateInventorySelectionState();
    }

    private bool FilterInventory(object item)
    {
        if (item is not InventoryDevice device) return false;
        string query = txtDeviceSearch?.Text?.Trim() ?? string.Empty;
        string selectedType = cboInventoryTypeFilter?.SelectedItem as string ?? "Tất cả loại thiết bị";
        string selectedStatus = cboInventoryStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";

        if (selectedType != "Tất cả loại thiết bị" && !string.Equals(device.DeviceType, selectedType, StringComparison.OrdinalIgnoreCase))
            return false;
        if (selectedStatus != "Tất cả trạng thái" && !string.Equals(device.CurrentStatus, selectedStatus, StringComparison.OrdinalIgnoreCase))
            return false;

        return query.Length == 0 ||
               Contains(device.IpAddress, query) || Contains(device.NetworkCidr, query) ||
               Contains(device.Hostname, query) || SearchMatchHelper.MatchesMac(device.MacAddress, query) ||
               Contains(device.Manufacturer, query) || Contains(device.DeviceType, query) ||
               Contains(device.CurrentStatus, query) || Contains(device.LastStatusReason, query) ||
               Contains(device.Location, query) || Contains(device.Notes, query);
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void ApplySearchFilter()
    {
        _inventoryView?.Refresh();
        RefreshCounters();
        UpdateInventorySelectionState();
    }

    private void ItemsDeviceCards_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateInventorySelectionState();

    private void UpdateInventorySelectionState()
    {
        if (txtInventorySelectionCount is null || btnPingSelectedInventory is null) return;
        int selectedCount = itemsDeviceCards?.SelectedItems.Count ?? 0;
        bool busy = _selectedPingCancellationTokenSource is not null;
        txtInventorySelectionCount.Text = $"Đã chọn {selectedCount:N0} IP";
        btnPingSelectedInventory.IsEnabled = selectedCount > 0 && !busy;
        btnStopSelectedInventoryPing.IsEnabled = busy;
    }

    private static bool IsValidIpv4(string? ip) =>
        !string.IsNullOrWhiteSpace(ip) &&
        System.Net.IPAddress.TryParse(ip.Trim(), out System.Net.IPAddress? parsed) &&
        parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    private async void BtnPingSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is not null) return;
        InventoryDevice[] selectedDevices = itemsDeviceCards.SelectedItems.OfType<InventoryDevice>().ToArray();
        string[] selectedIps = selectedDevices.Select(device => device.IpAddress?.Trim() ?? string.Empty)
            .Where(IsValidIpv4).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        int skippedCount = selectedDevices.Count(d => !IsValidIpv4(d.IpAddress));
        if (selectedIps.Length == 0)
        {
            ToastHost.Show("Không có IP hợp lệ", "Các thiết bị đang chọn đều chưa có địa chỉ IPv4 để Ping.", ToastKind.Warning);
            return;
        }
        if (skippedCount > 0)
        {
            ToastHost.Show("Đã bỏ qua thiết bị không có IP", $"Bỏ qua {skippedCount:N0} thiết bị chưa có IPv4 hợp lệ; đang Ping {selectedIps.Length:N0} IP.", ToastKind.Info);
        }
        if (selectedIps.Length > SelectedIpPingService.MAX_SELECTED_IPS)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"Một nhóm Ping tối đa {SelectedIpPingService.MAX_SELECTED_IPS:N0} địa chỉ IP.",
                "Nhóm IP quá lớn", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (selectedIps.Length > 128 && MessageBox.Show(Window.GetWindow(this),
                $"Bạn đang chọn {selectedIps.Length:N0} IP. Chỉ nhóm IP được chọn sẽ được Ping lại. Tiếp tục?",
                "Xác nhận Ping theo nhóm", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var cancellation = new CancellationTokenSource();
        _selectedPingCancellationTokenSource = cancellation;
        UpdateInventorySelectionState();
        try
        {
            var progress = new Progress<ScanProgressInfo>(update =>
            {
                if (ReferenceEquals(_selectedPingCancellationTokenSource, cancellation))
                    txtInventorySelectionCount.Text = $"Đang Ping {update.CompletedCount:N0}/{update.TotalCount:N0} IP";
            });

            IReadOnlyList<HostScanResult> results = await _selectedIpPingService.PingSelectedAsync(
                selectedIps, 1200, 32, cancellation.Token, progress);
            ApplyPingResultsToInventory(results, "ICMP (Ping lại nhóm)");
            await SaveInventoryAsync(showMessage: false);
            bool wasCanceled = cancellation.IsCancellationRequested;
            MessageBox.Show(Window.GetWindow(this),
                $"{(wasCanceled ? "Đã dừng Ping nhóm" : "Đã kiểm tra lại nhóm IP")}: " +
                $"{results.Count:N0}/{selectedIps.Length:N0} IP. " +
                $"Có phản hồi ICMP: {results.Count(result => result.IsAlive):N0}. " +
                "IP không phản hồi chưa đủ căn cứ kết luận thiết bị đã tắt.",
                wasCanceled ? "Đã dừng Ping nhóm" : "Ping theo nhóm hoàn tất",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Không thể Ping nhóm IP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _selectedPingCancellationTokenSource = null;
            cancellation.Dispose();
            ApplySearchFilter();
        }
    }

    private void BtnStopSelectedPing_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is { IsCancellationRequested: false } cancellation)
            cancellation.Cancel();
    }

    private void ApplyPingResultsToInventory(IEnumerable<HostScanResult> results, string method)
    {
        DateTime checkedAt = DateTime.Now;
        var resultMap = results.ToDictionary(result => result.IpAddress, StringComparer.OrdinalIgnoreCase);
        foreach (InventoryDevice device in _inventory)
        {
            if (!resultMap.TryGetValue(device.IpAddress, out HostScanResult? result)) continue;
            device.Status = result.IsAlive ? "IcmpOnline" :
                string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase) ? "Error" : "Timed out";
            device.PingMs = result.RoundtripTimeMs;
            device.LastProbeAt = checkedAt;
            device.LastProbeMethod = method;
            device.LastProbeSummary = $"{result.Status}: {result.Details}";
            device.LastStatusReason = result.IsAlive
                ? $"Nhận ICMP Echo Reply từ {device.IpAddress}; RTT {result.RoundtripTimeMs} ms."
                : string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase)
                    ? $"Lỗi khi kiểm tra ICMP: {result.Details}"
                    : "Không nhận được ICMP Echo Reply trong timeout. Điều này không đủ để kết luận thiết bị đã tắt; có thể ICMP bị lọc.";
            if (result.IsAlive) device.LastSeen = checkedAt;
        }

        // ICollectionView.Refresh() đã cập nhật ItemsControl; không Refresh thêm lần hai.
        _inventoryView.Refresh();
        RefreshCounters();
    }

    private void DeviceType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || !IsLoaded)
        {
            return;
        }

        RefreshCounters();
    }

    private async void BtnSave_Click(object sender, RoutedEventArgs e) => await SaveInventoryAsync(showMessage: true);

    private async Task SaveInventoryAsync(bool showMessage)
    {
        List<InventoryDevice> snapshot = _inventory.Select(CloneDevice).ToList();
        List<InventoryDevice> baseline = _baselineSnapshot.Select(CloneDevice).ToList();
        try
        {
            (List<InventoryDevice> merged, string stamp) = await Task.Run(() =>
            {
                List<InventoryDevice> saved = _service.SaveMerged(baseline, snapshot);
                return (saved, _service.GetStorageStamp());
            });
            _baselineSnapshot = merged.Select(CloneDevice).ToList();
            _loadedStorageStamp = stamp;
            RefreshCounters();
            if (showMessage)
                ToastHost.Show(
                    "Đã lưu danh mục",
                    "Danh mục thiết bị đã được lưu cục bộ.",
                    ToastKind.Success,
                    details: $"Tổng số bản ghi đã lưu: {snapshot.Count:N0} thiết bị.\nLưu cục bộ tại: %LOCALAPPDATA%\\NetworkTools");
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), $"Không thể lưu danh mục thiết bị.\n{ex.Message}",
                "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshCounters()
    {
        MotionHelper.TweenIntText(txtTotalCount, _inventory.Count);
        MotionHelper.TweenIntText(txtOnlineCount, _inventory.Count(x => x.CurrentStatus is
            "Đang phản hồi" or "ICMP phản hồi" or "TCP có dịch vụ mở"));
        MotionHelper.TweenIntText(txtMacCount, _inventory.Count(x => !string.IsNullOrWhiteSpace(x.MacAddress) && x.MacAddress != "—"));
        MotionHelper.TweenIntText(txtUnclassifiedCount, _inventory.Count(x => x.DeviceType == "Chưa phân loại"));
    }

    /// <summary>Thay collection trong một lần thông báo để tránh refresh giao diện theo từng thiết bị.</summary>
    private sealed class BatchObservableCollection<T> : ObservableCollection<T>
    {
        public void ReplaceAll(IEnumerable<T> items)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (T item in items) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    private const string DeviceInventoryGridKey = "DeviceInventory";

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var columns = new (string Key, string Label, Func<InventoryDevice, string?> Getter)[]
        {
            ("IP", "IP (Chính)", d => d.IpAddress),
            ("AdditionalIps", "IP phụ (AdditionalIps)", d => string.Join("; ", d.SecondaryIps)),
            ("NetworkCidr", "Dải mạng", d => d.NetworkCidr),
            ("Hostname", "Hostname", d => d.Hostname),
            ("AssetTag", "Mã tài sản", d => d.AssetTag),
            ("Owner", "Người phụ trách", d => d.Owner),
            ("Department", "Bộ phận / Phòng ban", d => d.Department),
            ("AllocationState", "Trạng thái IP", d => d.AllocationState),
            ("MAC", "MAC Address", d => d.MacAddress),
            ("Manufacturer", "Hãng", d => d.Manufacturer),
            ("DeviceType", "Loại thiết bị", d => d.DeviceType),
            ("Status", "Trạng thái phản hồi", d => d.CurrentStatus),
            ("LastProbeAt", "Kiểm tra gần nhất", d => d.LastProbeAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            ("LastProbeMethod", "Phương pháp kiểm tra", d => d.LastProbeMethod),
            ("StatusReason", "Lý do / Bằng chứng", d => d.StatusReasonDisplay),
            ("PingMs", "Ping (ms)", d => d.PingMs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            ("OpenTcpPorts", "TCP Ports mở", d => d.OpenTcpPorts),
            ("TcpRefusedPortCount", "Port RST", d => d.TcpRefusedPortCount?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            ("FirstSeen", "Phát hiện lần đầu", d => d.FirstSeen.ToString("O")),
            ("LastSeen", "Phản hồi gần nhất", d => d.LastSeen == DateTime.MinValue ? string.Empty : d.LastSeen.ToString("O")),
            ("Location", "Vị trí", d => d.Location),
            ("Notes", "Ghi chú", d => d.Notes)
        };

        var options = columns
            .Select(c => new CsvExportColumnOption(c.Key, c.Label))
            .ToList();

        var presets = new List<CsvExportPreset>
        {
            new("Danh sách IP cơ bản", new[] { "IP", "AdditionalIps", "Hostname", "MAC", "AllocationState" }),
            new("Kiểm kê tài sản", new[] { "IP", "AdditionalIps", "Hostname", "AssetTag", "Owner", "Department", "DeviceType", "Location", "Notes" }),
            new("Kỹ thuật / Giám sát", new[] { "IP", "NetworkCidr", "Hostname", "MAC", "Status", "PingMs", "OpenTcpPorts", "TcpRefusedPortCount", "LastProbeAt", "StatusReason" }),
            new("Tất cả cột", columns.Select(c => c.Key).ToList())
        };

        int filteredCount = _inventoryView.Cast<object>().Count();
        var picker = new CsvExportColumnWindow(
            "Xuất danh mục thiết bị (CSV)",
            DeviceInventoryGridKey,
            options,
            _inventory.Count,
            filteredCount,
            presets)
        {
            Owner = Window.GetWindow(this)
        };

        if (picker.ShowDialog() != true)
        {
            return;
        }

        var selectedSet = new HashSet<string>(picker.SelectedColumnKeys, StringComparer.OrdinalIgnoreCase);
        var activeColumns = columns.Where(c => selectedSet.Contains(c.Key)).ToList();
        IEnumerable<InventoryDevice> sourceDevices = picker.ExportFilteredOnly
            ? _inventoryView.Cast<InventoryDevice>()
            : _inventory;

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
            var lines = new List<string>
            {
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Key)))
            };
            lines.AddRange(sourceDevices.Select(device =>
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Getter(device))))));

            File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, lines), new UTF8Encoding(true));
            string exportedPath = dialog.FileName;
            ToastHost.Show(
                "Xuất CSV thành công",
                $"Đã xuất {lines.Count - 1:N0} thiết bị × {activeColumns.Count} cột ra tệp CSV.",
                ToastKind.Success,
                details: $"Đường dẫn tệp:\n{exportedPath}",
                actionText: "Mở thư mục",
                onAction: () => ToastHost.OpenContainingFolder(exportedPath));
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Không thể xuất CSV", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
