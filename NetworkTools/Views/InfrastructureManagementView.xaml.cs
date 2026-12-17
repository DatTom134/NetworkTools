using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace NetworkTools;

/// <summary>
/// Trang tổng quan và quản lý danh mục hạ tầng. Trạng thái hiển thị dựa trên bằng chứng kiểm tra gần nhất.
/// </summary>
public partial class InfrastructureManagementView : UserControl
{
    private const int TOPOLOGY_DEVICE_LIMIT_PER_NETWORK = 256;
    private const int TOPOLOGY_TOTAL_DEVICE_LIMIT = 300;
    private const string ALL_NETWORKS_OPTION = "Tất cả dải mạng";
    private readonly DeviceInventoryService _service = new();
    private readonly NetworkCalculator _networkCalculator = new();
    private readonly BatchObservableCollection<InventoryDevice> _devices = new();
    private readonly SelectedIpPingService _selectedIpPingService = new();
    private readonly BatchObservableCollection<InfrastructureNetworkSummary> _networkSummaries = new();
    private readonly ObservableCollection<InfrastructureNetworkSummary> _networkPopupChoices = new();
    private readonly BatchObservableCollection<object> _topologyRows = new();
    private readonly BatchObservableCollection<InfrastructureDeviceTypeSummary> _deviceTypeSummaries = new();
    private readonly string[] _deviceTypeOptions =
    {
        "Máy tính", "Máy tính công nghiệp", "Máy in", "Switch", "Router Wi-Fi",
        "Access Point", "Firewall", "Switch core", "Laptop", "Điện thoại",
        "Camera", "Server", "NAS", "Khác", "Chưa phân loại"
    };
    private readonly ICollectionView _deviceView;
    private readonly ICollectionView _networkSummaryView;
    private readonly ICollectionView _deviceTypeSummaryView;
    private CancellationTokenSource? _selectedPingCancellationTokenSource;
    private DispatcherTimer? _statusRefreshTimer;
    private bool _isRefreshing;
    private string? _loadedStorageStamp;
    private string _selectedNetworkCidr = string.Empty;
    private string _currentViewMode = "table";
    private int _lastCardsPerRow;
    private long _lastNetworkPopupClosedTick;

    private void InfrastructureManagementView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (kpiInfrastructureGrid is not null)
        {
            kpiInfrastructureGrid.Columns = e.NewSize.Width >= 980 ? 6 : (e.NewSize.Width >= 640 ? 3 : 2);
        }

        if (reportsRow is not null)
        {
            reportsRow.Height = new GridLength(e.NewSize.Height < 680 ? 116 : 156);
        }

        if (lstTopologyVirtualized is not null && lstTopologyVirtualized.Visibility == Visibility.Visible)
        {
            int cardsPerRow = GetCardsPerRow();
            if (cardsPerRow != _lastCardsPerRow)
            {
                RefreshFilteredTopology();
            }
        }
    }

    public IReadOnlyList<string> DeviceTypeOptions => _deviceTypeOptions;
    public ICollectionView DeviceView => _deviceView;

    public InfrastructureManagementView()
    {
        InitializeComponent();
        PopupTransitionAnimation.Configure(NetworkSelectorPopup);
        ConfigureInfrastructureIpColumnContextMenu();
        DataContext = this;

        _deviceView = CollectionViewSource.GetDefaultView(_devices);
        _deviceView.Filter = FilterDevice;
        _deviceView.SortDescriptions.Add(
            new SortDescription(nameof(InventoryDevice.Ipv4SortKey), ListSortDirection.Ascending));
        _networkSummaryView = CollectionViewSource.GetDefaultView(_networkSummaries);
        _networkSummaryView.Filter = FilterNetworkSummary;
        _deviceTypeSummaryView = CollectionViewSource.GetDefaultView(_deviceTypeSummaries);
        _deviceTypeSummaryView.Filter = FilterDeviceTypeSummary;
        dgInfrastructureDevices.ItemsSource = _deviceView;
        dgNetworkSummary.ItemsSource = _networkSummaryView;
        lstNetworkChoices.ItemsSource = _networkPopupChoices;
        dgDeviceTypeSummary.ItemsSource = _deviceTypeSummaryView;
        lstTopologyVirtualized.ItemsSource = _topologyRows;

        cmbTypeFilter.ItemsSource = new[] { "Tất cả loại thiết bị" }.Concat(_deviceTypeOptions).ToList();
        cmbTypeFilter.SelectedIndex = 0;
        cmbStatusFilter.ItemsSource = new[]
        {
            "Tất cả trạng thái", "Đang phản hồi", "ICMP phản hồi", "TCP có dịch vụ mở",
            "TCP chủ động từ chối", "Không phản hồi", "Dữ liệu cũ", "Chưa xác minh"
        };
        cmbStatusFilter.SelectedIndex = 0;
        cmbNewDeviceType.ItemsSource = _deviceTypeOptions;
        cmbNewDeviceType.SelectedItem = "Chưa phân loại";

        RefreshReports();
        UpdateSelectedPingControls();
        SetViewMode("table");
    }

    private void ConfigureInfrastructureIpColumnContextMenu()
    {
        DataGridTextColumn ipColumn = dgInfrastructureDevices.Columns
            .OfType<DataGridTextColumn>()
            .First(column => string.Equals(
                column.Header?.ToString(), "ĐỊA CHỈ IP", StringComparison.Ordinal));

        var ascendingItem = new MenuItem { Header = "Sắp xếp IP tăng dần" };
        ascendingItem.Click += SortInfrastructureIpAscending_Click;
        var descendingItem = new MenuItem { Header = "Sắp xếp IP giảm dần" };
        descendingItem.Click += SortInfrastructureIpDescending_Click;

        var contextMenu = new ContextMenu();
        contextMenu.Items.Add(ascendingItem);
        contextMenu.Items.Add(descendingItem);

        Style? baseCellStyle = ipColumn.CellStyle ?? TryFindResource(typeof(DataGridCell)) as Style;
        var cellStyle = new Style(typeof(DataGridCell), baseCellStyle);
        cellStyle.Setters.Add(new Setter(
            FrameworkElement.ToolTipProperty, "Nhấp chuột phải để sắp xếp theo host IP"));
        cellStyle.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, contextMenu));
        ipColumn.CellStyle = cellStyle;
    }

    /// <summary>Nạp danh mục từ file theo tác vụ nền rồi cập nhật collection trên UI thread.</summary>
    public async Task RefreshFromStorageAsync(bool forceReload = false)
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        try
        {
            // Chỉ đọc/deserialize inventory khi file thay đổi; chuyển trang không dựng lại toàn bộ danh sách vô ích.
            string currentStamp = await Task.Run(() => _service.GetStorageStamp());
            if (!forceReload && string.Equals(currentStamp, _loadedStorageStamp, StringComparison.Ordinal))
            {
                return;
            }

            List<InventoryDevice> loaded = await Task.Run(() => _service.Load());
            _devices.ReplaceAll(loaded);
            _loadedStorageStamp = await Task.Run(() => _service.GetStorageStamp());
            SafeRefreshDeviceView();
            RefreshReports();
            if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private bool FilterDevice(object item)
    {
        if (item is not InventoryDevice device) return false;
        string query = txtSearch?.Text?.Trim() ?? string.Empty;
        string selectedType = cmbTypeFilter?.SelectedItem as string ?? "Tất cả loại thiết bị";
        string selectedStatus = cmbStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";
        string deviceCidr = string.IsNullOrWhiteSpace(device.NetworkCidr) ? "Chưa gán dải mạng" : device.NetworkCidr.Trim();
        bool networkMatches = string.IsNullOrEmpty(_selectedNetworkCidr) ||
                              string.Equals(_selectedNetworkCidr, ALL_NETWORKS_OPTION, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(deviceCidr, _selectedNetworkCidr, StringComparison.OrdinalIgnoreCase);
        bool typeMatches = selectedType == "Tất cả loại thiết bị" ||
                           string.Equals(device.DeviceType, selectedType, StringComparison.OrdinalIgnoreCase);
        bool statusMatches = selectedStatus == "Tất cả trạng thái" || device.CurrentStatus == selectedStatus;
        if (!networkMatches || !typeMatches || !statusMatches) return false;
        if (query.Length == 0) return true;

        return Contains(device.IpAddress, query) || Contains(device.NetworkCidr, query) ||
               Contains(device.Hostname, query) || Contains(device.MacAddress, query) ||
               Contains(device.Manufacturer, query) || Contains(device.DeviceType, query) ||
               Contains(device.CurrentStatus, query) || Contains(device.LastStatusReason, query) ||
               Contains(device.LastProbeMethod, query) || Contains(device.Location, query) || Contains(device.Notes, query);
    }

    // Chỉ tính là thiết bị có xác nhận phản hồi khi ICMP Echo Reply hoặc TCP handshake mở thành công.
    // TCP Connection refused/RST được thống kê riêng vì có thể do firewall/proxy trung gian trả lời.
    private static bool IsResponding(InventoryDevice device) => device.CurrentStatus is
        "Đang phản hồi" or "ICMP phản hồi" or "TCP có dịch vụ mở";

    private static bool HasRecentTcpRefusal(InventoryDevice device)
    {
        return device.TcpRefusedPortCount.GetValueOrDefault() > 0 &&
               device.LastProbeAt.HasValue &&
               DateTime.Now - device.LastProbeAt.Value <= TimeSpan.FromMinutes(15) &&
               !string.IsNullOrWhiteSpace(device.LastProbeMethod) &&
               device.LastProbeMethod.Contains("TCP", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private bool FilterNetworkSummary(object item)
    {
        if (item is not InfrastructureNetworkSummary summary) return false;
        string query = txtNetworkSummaryFilter?.Text?.Trim() ?? string.Empty;
        return query.Length == 0 || Contains(summary.NetworkCidr, query);
    }

    private bool FilterDeviceTypeSummary(object item)
    {
        if (item is not InfrastructureDeviceTypeSummary summary) return false;
        string query = txtDeviceTypeSummaryFilter?.Text?.Trim() ?? string.Empty;
        return query.Length == 0 || Contains(summary.NetworkCidr, query) || Contains(summary.DeviceType, query);
    }

    private void SummaryFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        _networkSummaryView?.Refresh();
        _deviceTypeSummaryView?.Refresh();
    }

    private void RefreshReports()
    {
        if (!IsInitialized) return;

        int responding = _devices.Count(IsResponding);
        int tcpRefused = _devices.Count(HasRecentTcpRefusal);
        int noResponse = _devices.Count(device => device.CurrentStatus == "Không phản hồi");
        int unverified = _devices.Count(device => device.CurrentStatus is "Chưa xác minh" or "Dữ liệu cũ");
        int networkCount = _devices.Select(device => device.NetworkCidr?.Trim())
            .Where(cidr => !string.IsNullOrWhiteSpace(cidr))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        txtTotalDevices.Text = _devices.Count.ToString("N0", CultureInfo.CurrentCulture);
        txtRespondingDevices.Text = responding.ToString("N0", CultureInfo.CurrentCulture);
        txtTcpRefusedDevices.Text = tcpRefused.ToString("N0", CultureInfo.CurrentCulture);
        txtNoResponseDevices.Text = noResponse.ToString("N0", CultureInfo.CurrentCulture);
        txtUnverifiedDevices.Text = unverified.ToString("N0", CultureInfo.CurrentCulture);
        txtNetworkCount.Text = networkCount.ToString("N0", CultureInfo.CurrentCulture);

        var networkSummaryList = new List<InfrastructureNetworkSummary>();
        var deviceTypeSummaryList = new List<InfrastructureDeviceTypeSummary>();

        foreach (IGrouping<string, InventoryDevice> networkGroup in _devices
                     .GroupBy(device => string.IsNullOrWhiteSpace(device.NetworkCidr)
                         ? "Chưa gán dải mạng"
                         : device.NetworkCidr.Trim(), StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            List<InventoryDevice> devices = networkGroup.OrderBy(device => device.Ipv4SortKey).ToList();
            List<InventoryDevice> topologyDevices = devices.Take(TOPOLOGY_DEVICE_LIMIT_PER_NETWORK).ToList();
            int omitted = Math.Max(0, devices.Count - topologyDevices.Count);
            networkSummaryList.Add(new InfrastructureNetworkSummary
            {
                NetworkCidr = networkGroup.Key,
                DeviceCount = devices.Count,
                RespondingCount = devices.Count(IsResponding),
                TcpRefusedCount = devices.Count(HasRecentTcpRefusal),
                NoResponseCount = devices.Count(device => device.CurrentStatus == "Không phản hồi"),
                UnverifiedCount = devices.Count(device => device.CurrentStatus is "Chưa xác minh" or "Dữ liệu cũ"),
                OmittedFromTopologyCount = omitted,
                OmittedText = omitted > 0 ? $"+ {omitted:N0} thiết bị khác được hiển thị đầy đủ trong chế độ Bảng." : string.Empty,
                Devices = topologyDevices
            });

            foreach (IGrouping<string, InventoryDevice> typeGroup in devices
                         .GroupBy(device => string.IsNullOrWhiteSpace(device.DeviceType) ? "Chưa phân loại" : device.DeviceType)
                         .OrderByDescending(group => group.Count())
                         .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            {
                deviceTypeSummaryList.Add(new InfrastructureDeviceTypeSummary
                {
                    NetworkCidr = networkGroup.Key,
                    DeviceType = typeGroup.Key,
                    Count = typeGroup.Count()
                });
            }
        }

        _networkSummaries.ReplaceAll(networkSummaryList);
        _deviceTypeSummaries.ReplaceAll(deviceTypeSummaryList);

        _networkSummaryView?.Refresh();
        _deviceTypeSummaryView?.Refresh();
        SyncNetworkPopupChoices();
        SafeRefreshDeviceView();
        txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
        if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
        UpdateSelectedPingControls();
    }

    private void SafeRefreshDeviceView()
    {
        if (_deviceView is null)
        {
            return;
        }

        if (_deviceView is IEditableCollectionView editable && (editable.IsEditingItem || editable.IsAddingNew))
        {
            return;
        }

        _deviceView.Refresh();
    }

    private void SyncNetworkPopupChoices()
    {
        _networkPopupChoices.Clear();
        foreach (InfrastructureNetworkSummary summary in _networkSummaries)
        {
            _networkPopupChoices.Add(summary);
        }

        if (_networkSummaries.Count > 1)
        {
            _networkPopupChoices.Add(new InfrastructureNetworkSummary
            {
                NetworkCidr = ALL_NETWORKS_OPTION,
                DeviceCount = _devices.Count
            });
        }

        bool validSelection = !string.IsNullOrEmpty(_selectedNetworkCidr) &&
                              (string.Equals(_selectedNetworkCidr, ALL_NETWORKS_OPTION, StringComparison.OrdinalIgnoreCase) ||
                               _networkSummaries.Any(s => string.Equals(s.NetworkCidr, _selectedNetworkCidr, StringComparison.OrdinalIgnoreCase)));

        if (!validSelection)
        {
            _selectedNetworkCidr = _networkSummaries.Count > 0 ? _networkSummaries[0].NetworkCidr : ALL_NETWORKS_OPTION;
        }

        if (txtSelectedNetworkButton is not null)
        {
            txtSelectedNetworkButton.Text = $"Dải mạng: {_selectedNetworkCidr}  ▾";
        }
    }

    private void NetworkSelectorPopup_Closed(object? sender, EventArgs e)
    {
        _lastNetworkPopupClosedTick = Environment.TickCount64;
    }

    private void BtnNetworkPopup_Click(object sender, RoutedEventArgs e)
    {
        if (NetworkSelectorPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(NetworkSelectorPopup);
            return;
        }

        // StaysOpen="False" tự đóng Popup ngay ở MouseDown trước khi Click chạy;
        // bỏ qua Click vừa xảy ra để tránh mở lại ngay lập tức khi bấm nút để đóng.
        if (Environment.TickCount64 - _lastNetworkPopupClosedTick < 250)
        {
            return;
        }

        PopupTransitionAnimation.Open(NetworkSelectorPopup);
    }

    private void BtnSelectNetworkCidr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cidr })
        {
            _selectedNetworkCidr = cidr;
            txtSelectedNetworkButton.Text = $"Dải mạng: {_selectedNetworkCidr}  ▾";
            PopupTransitionAnimation.Close(NetworkSelectorPopup);
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
            SafeRefreshDeviceView();
            txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
            if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
            UpdateSelectedPingControls();
        }
    }

    private int GetCardsPerRow()
    {
        double hostWidth = lstTopologyVirtualized?.ActualWidth ?? 0;
        if (hostWidth <= 0)
        {
            hostWidth = Math.Max(320, ActualWidth - 48);
        }

        double cardSlotWidth = _currentViewMode == "iso" ? 162 : 208;
        return Math.Max(1, (int)Math.Floor((hostWidth - 20) / cardSlotWidth));
    }

    private void RefreshFilteredTopology()
    {
        bool isIsometric = _currentViewMode == "iso";
        int cardsPerRow = GetCardsPerRow();
        _lastCardsPerRow = cardsPerRow;

        List<InventoryDevice> filtered = _devices.Where(device => FilterDevice(device)).ToList();
        var groups = filtered
            .GroupBy(device => string.IsNullOrWhiteSpace(device.NetworkCidr) ? "Chưa gán dải mạng" : device.NetworkCidr.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        var rows = new List<object>
        {
            new TopologyBannerRow("Sơ đồ nhóm thiết bị theo CIDR đã chọn và chỉ render các thẻ đang nằm trong vùng nhìn thấy (Virtualization). Đây không phải sơ đồ kết nối vật lý giữa switch; trạng thái quá 15 phút sẽ chuyển thành Dữ liệu cũ.")
        };

        int remainingTopologySlots = TOPOLOGY_TOTAL_DEVICE_LIMIT;
        foreach (var group in groups)
        {
            List<InventoryDevice> devices = group.OrderBy(device => device.Ipv4SortKey).ToList();
            int takeCount = Math.Min(TOPOLOGY_DEVICE_LIMIT_PER_NETWORK, remainingTopologySlots);
            List<InventoryDevice> topologyDevices = devices.Take(takeCount).ToList();
            remainingTopologySlots -= topologyDevices.Count;
            int omitted = Math.Max(0, devices.Count - topologyDevices.Count);

            rows.Add(new TopologyHeaderRow(group.Key, devices.Count));
            for (int index = 0; index < topologyDevices.Count; index += cardsPerRow)
            {
                int count = Math.Min(cardsPerRow, topologyDevices.Count - index);
                rows.Add(new TopologyDeviceRow(topologyDevices.GetRange(index, count), isIsometric));
            }

            if (omitted > 0)
            {
                rows.Add(new TopologyFooterRow($"+ {omitted:N0} thiết bị khác được hiển thị đầy đủ trong chế độ Bảng."));
            }
        }

        _topologyRows.ReplaceAll(rows);
    }

    private void SetViewMode(string mode)
    {
        _currentViewMode = mode;
        bool table = mode == "table";
        dgInfrastructureDevices.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        lstTopologyVirtualized.Visibility = table ? Visibility.Collapsed : Visibility.Visible;

        var activeBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(221, 234, 255));
        var activeFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235));
        var inactiveBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(217, 255, 255, 255));
        var inactiveFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));

        btnViewTable.Background = table ? activeBg : inactiveBg;
        btnViewTable.Foreground = table ? activeFg : inactiveFg;
        btnView2D.Background = mode == "2d" ? activeBg : inactiveBg;
        btnView2D.Foreground = mode == "2d" ? activeFg : inactiveFg;
        btnViewIso.Background = mode == "iso" ? activeBg : inactiveBg;
        btnViewIso.Foreground = mode == "iso" ? activeFg : inactiveFg;

        if (!table)
        {
            RefreshFilteredTopology();
        }
    }

    private async Task SaveAsync(bool showMessage)
    {
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        List<InventoryDevice> snapshot = _devices.Select(CloneDevice).ToList();
        try
        {
            _loadedStorageStamp = await Task.Run(() =>
            {
                _service.Save(snapshot);
                return _service.GetStorageStamp();
            });
            RefreshReports();
            if (showMessage)
            {
                MessageBox.Show(Window.GetWindow(this), "Đã lưu danh mục thiết bị và thông tin quản lý hạ tầng.",
                    "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), $"Không thể lưu danh mục thiết bị.\n{ex.Message}",
                "Lỗi lưu dữ liệu", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static InventoryDevice CloneDevice(InventoryDevice device) => new()
    {
        IpAddress = device.IpAddress,
        Hostname = device.Hostname,
        MacAddress = device.MacAddress,
        Manufacturer = device.Manufacturer,
        DeviceType = device.DeviceType,
        OpenTcpPorts = device.OpenTcpPorts,
        TcpRefusedPortCount = device.TcpRefusedPortCount,
        Status = device.Status,
        PingMs = device.PingMs,
        LastSeen = device.LastSeen,
        FirstSeen = device.FirstSeen,
        Notes = device.Notes,
        NetworkCidr = device.NetworkCidr,
        Location = device.Location,
        LastProbeAt = device.LastProbeAt,
        LastProbeMethod = device.LastProbeMethod,
        LastProbeSummary = device.LastProbeSummary,
        LastStatusReason = device.LastStatusReason
    };

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) => await RefreshFromStorageAsync(forceReload: true);
    private void BtnViewTable_Click(object sender, RoutedEventArgs e) => SetViewMode("table");
    private void BtnView2D_Click(object sender, RoutedEventArgs e) => SetViewMode("2d");
    private void BtnViewIso_Click(object sender, RoutedEventArgs e) => SetViewMode("iso");
    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        SafeRefreshDeviceView();
        txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
        if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }
    private void CmbStatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_deviceView is null) return;
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        SafeRefreshDeviceView();
        txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
        if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }

    private void DgInfrastructureDevices_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateSelectedPingControls();

    private void UpdateSelectedPingControls()
    {
        if (txtSelectedDeviceCount is null || btnPingSelectedDevices is null) return;
        int selectedCount = dgInfrastructureDevices?.SelectedItems.Count ?? 0;
        bool busy = _selectedPingCancellationTokenSource is not null;
        txtSelectedDeviceCount.Text = $"Đã chọn {selectedCount:N0} IP";
        btnPingSelectedDevices.IsEnabled = selectedCount > 0 && !busy;
        btnStopSelectedDevicePing.IsEnabled = busy;
    }

    private async void BtnPingSelectedDevices_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is not null) return;
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        InventoryDevice[] selectedDevices = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        string[] selectedIps = selectedDevices.Select(device => device.IpAddress)
            .Where(ip => !string.IsNullOrWhiteSpace(ip)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selectedIps.Length == 0) return;
        if (selectedIps.Length > SelectedIpPingService.MAX_SELECTED_IPS)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"Một nhóm Ping tối đa {SelectedIpPingService.MAX_SELECTED_IPS:N0} địa chỉ IP.",
                "Nhóm IP quá lớn", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (selectedIps.Length > 128 && MessageBox.Show(Window.GetWindow(this),
                $"Bạn đang chọn {selectedIps.Length:N0} IP. Chỉ các IP được chọn sẽ được Ping lại, không quét cả dải mạng. Tiếp tục?",
                "Xác nhận Ping theo nhóm", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var cancellation = new CancellationTokenSource();
        _selectedPingCancellationTokenSource = cancellation;
        UpdateSelectedPingControls();
        try
        {
            var progress = new Progress<ScanProgressInfo>(update =>
            {
                if (ReferenceEquals(_selectedPingCancellationTokenSource, cancellation))
                    txtSelectedDeviceCount.Text = $"Đang Ping {update.CompletedCount:N0}/{update.TotalCount:N0} IP";
            });

            IReadOnlyList<HostScanResult> results = await _selectedIpPingService.PingSelectedAsync(
                selectedIps, 1200, 32, cancellation.Token, progress);
            ApplyPingResults(results, "ICMP (Ping lại nhóm)");
            await SaveAsync(showMessage: false);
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
            UpdateSelectedPingControls();
        }
    }

    private void BtnStopSelectedDevicePing_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is { IsCancellationRequested: false } cancellation)
            cancellation.Cancel();
    }

    private void ApplyPingResults(IEnumerable<HostScanResult> results, string method)
    {
        DateTime checkedAt = DateTime.Now;
        var resultMap = results.ToDictionary(result => result.IpAddress, StringComparer.OrdinalIgnoreCase);
        foreach (InventoryDevice device in _devices)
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
                    : "Không nhận được ICMP Echo Reply trong timeout. Không thể chỉ từ kết quả này kết luận thiết bị đã tắt; có thể ICMP bị lọc.";
            if (result.IsAlive) device.LastSeen = checkedAt;
        }

        SafeRefreshDeviceView();
        RefreshReports();
        if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }

    private void CmbTypeFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_deviceView is null) return;
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        SafeRefreshDeviceView();
        if (txtVisibleCount is not null) txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
        if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }

    private void SortInfrastructureIpAscending_Click(object sender, RoutedEventArgs e) =>
        SortInfrastructureDevicesByIp(ListSortDirection.Ascending);

    private void SortInfrastructureIpDescending_Click(object sender, RoutedEventArgs e) =>
        SortInfrastructureDevicesByIp(ListSortDirection.Descending);

    private void SortInfrastructureDevicesByIp(ListSortDirection direction)
    {
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        _deviceView.SortDescriptions.Clear();
        _deviceView.SortDescriptions.Add(new SortDescription(
            nameof(InventoryDevice.Ipv4SortKey), direction));
        SafeRefreshDeviceView();
        RefreshReports();
    }

    private void DgInfrastructureDevices_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (string.Equals(e.Column.Header?.ToString(), "DẢI MẠNG", StringComparison.OrdinalIgnoreCase) &&
            e.EditingElement is TextBox editor)
        {
            string cidr = editor.Text.Trim();
            if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
            {
                e.Cancel = true;
                MessageBox.Show(Window.GetWindow(this), "Dải mạng phải có dạng IPv4/CIDR hợp lệ, ví dụ 192.168.110.0/24.",
                    "CIDR không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (e.Row.Item is InventoryDevice editedDevice && cidr.Length > 0)
            {
                string normalizedCidr = NormalizeIpv4Cidr(cidr);
                Dispatcher.BeginInvoke(new Action(() => editedDevice.NetworkCidr = normalizedCidr), DispatcherPriority.Background);
            }
        }

        Dispatcher.BeginInvoke(new Action(RefreshReports), DispatcherPriority.Background);
    }

    private void BtnToggleAdd_Click(object sender, RoutedEventArgs e)
    {
        pnlAddDevice.Visibility = pnlAddDevice.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (pnlAddDevice.Visibility == Visibility.Visible) txtNewIp.Focus();
    }

    private async void BtnAddDeviceConfirm_Click(object sender, RoutedEventArgs e)
    {
        string ip = txtNewIp.Text.Trim();
        if (!IPAddress.TryParse(ip, out IPAddress? parsedIp) || parsedIp.AddressFamily != AddressFamily.InterNetwork)
        {
            MessageBox.Show(Window.GetWindow(this), "Địa chỉ IPv4 không hợp lệ.", "Dữ liệu không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            txtNewIp.Focus();
            return;
        }

        if (_devices.Any(device => string.Equals(device.IpAddress, ip, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(Window.GetWindow(this), "IP này đã tồn tại trong danh mục. Hãy chọn bản ghi hiện có để cập nhật.", "IP đã tồn tại", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string cidr = txtNewNetworkCidr.Text.Trim();
        if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
        {
            MessageBox.Show(Window.GetWindow(this), "Dải mạng phải có dạng IPv4/CIDR hợp lệ, ví dụ 192.168.110.0/24.", "CIDR không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            txtNewNetworkCidr.Focus();
            return;
        }
        if (cidr.Length > 0) cidr = NormalizeIpv4Cidr(cidr);

        _devices.Add(new InventoryDevice
        {
            IpAddress = parsedIp.ToString(),
            Hostname = string.IsNullOrWhiteSpace(txtNewHostname.Text) ? "—" : txtNewHostname.Text.Trim(),
            DeviceType = cmbNewDeviceType.SelectedItem as string ?? "Chưa phân loại",
            NetworkCidr = cidr,
            Location = txtNewLocation.Text.Trim(),
            Status = "Chưa xác minh",
            LastProbeMethod = "Chưa kiểm tra",
            LastStatusReason = "Thiết bị được khai báo thủ công; chưa có phép kiểm tra chủ động.",
            LastProbeSummary = "Chưa kiểm tra",
            MacAddress = "—",
            Manufacturer = "—",
            OpenTcpPorts = "Not scanned",
            FirstSeen = DateTime.Now,
            LastSeen = DateTime.MinValue
        });

        SafeRefreshDeviceView();
        RefreshReports();
        txtNewIp.Clear(); txtNewHostname.Clear(); txtNewNetworkCidr.Clear(); txtNewLocation.Clear();
        cmbNewDeviceType.SelectedItem = "Chưa phân loại";
        await SaveAsync(showMessage: false);
    }

    private static bool IsValidIpv4Cidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        return parts.Length == 2 &&
               IPAddress.TryParse(parts[0], out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetwork &&
               int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix) && prefix is >= 0 and <= 32;
    }

    private string NormalizeIpv4Cidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        int prefix = int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture);
        SubnetInfo subnet = _networkCalculator.CalculateSubnet(parts[0], prefix);
        return $"{subnet.NetworkAddress}/{prefix}";
    }

    private async void BtnSave_Click(object sender, RoutedEventArgs e) => await SaveAsync(showMessage: true);

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Xuất báo cáo quản lý hạ tầng",
            Filter = "CSV UTF-8 (*.csv)|*.csv",
            FileName = $"NetworkTools_Infrastructure_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            static string Csv(string? value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
            var rows = new List<string>
            {
                "IP,NetworkCidr,Hostname,DeviceType,Manufacturer,MAC,CurrentStatus,StatusReason,ProbeMethod,LastProbeAt,Location,OpenTcpPorts,TcpRefusedPortCount,Notes"
            };
            rows.AddRange(_devices.Select(device => string.Join(",", new[]
            {
                device.IpAddress, device.NetworkCidr, device.Hostname, device.DeviceType, device.Manufacturer,
                device.MacAddress, device.CurrentStatus, device.StatusReasonDisplay, device.LastProbeMethod,
                device.LastProbeAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                device.Location, device.OpenTcpPorts,
                device.TcpRefusedPortCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                device.Notes
            }.Select(Csv))));
            File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, rows), new UTF8Encoding(true));
            MessageBox.Show(Window.GetWindow(this), "Đã xuất báo cáo quản lý hạ tầng.", "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), $"Không thể xuất báo cáo.\n{ex.Message}", "Lỗi xuất báo cáo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Chỉ chạy bộ làm mới độ mới trạng thái khi trang hạ tầng đang hiển thị.</summary>
    public void SetPageActive(bool isActive)
    {
        if (!isActive)
        {
            _statusRefreshTimer?.Stop();
            return;
        }

        _statusRefreshTimer ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _statusRefreshTimer.Tick -= StatusRefreshTimer_Tick;
        _statusRefreshTimer.Tick += StatusRefreshTimer_Tick;
        _statusRefreshTimer.Start();
    }

    private void InfrastructureManagementView_Loaded(object sender, RoutedEventArgs e) => SetPageActive(IsVisible);
    private void InfrastructureManagementView_Unloaded(object sender, RoutedEventArgs e) => SetPageActive(false);
    private void InfrastructureManagementView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => SetPageActive(IsVisible);
    private void StatusRefreshTimer_Tick(object? sender, EventArgs e) => RefreshReports();
    /// <summary>Thay toàn bộ dữ liệu bằng một Reset duy nhất để tránh hàng nghìn CollectionChanged khi nạp danh mục.</summary>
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
}

public sealed record TopologyBannerRow(string Message);
public sealed record TopologyHeaderRow(string NetworkCidr, int DeviceCount);
public sealed record TopologyDeviceRow(IReadOnlyList<InventoryDevice> Devices, bool IsIsometric);
public sealed record TopologyFooterRow(string Text);
