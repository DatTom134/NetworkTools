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
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    private readonly DeviceAuditLogService _auditLogService = new();
    private readonly NetworkDiagnosticsService _diagnosticsService = new();
    private readonly DiagramLayoutService _diagramLayoutService = new();
    private readonly NetworkCalculator _networkCalculator = new();
    private DiagramLayoutState _diagramState = new();
    private readonly BatchObservableCollection<InventoryDevice> _devices = new();
    private readonly SelectedIpPingService _selectedIpPingService = new();
    private readonly BatchObservableCollection<InfrastructureNetworkSummary> _networkSummaries = new();
    private readonly ObservableCollection<InfrastructureNetworkSummary> _networkPopupChoices = new();
    private readonly BatchObservableCollection<object> _topologyRows = new();
    private readonly BatchObservableCollection<InfrastructureDeviceTypeSummary> _deviceTypeSummaries = new();
    private readonly string[] _deviceTypeOptions =
    {
        "Máy tính", "Máy tính nhỏ (Mini PC)", "Máy tính công nghiệp", "Máy in", "Switch", "Router Wi-Fi",
        "Access Point", "Firewall", "Switch core", "Laptop", "Điện thoại",
        "Camera", "Server", "NAS", "Khác", "Chưa phân loại"
    };
    private readonly string[] _allocationStateOptions =
    {
        "Đang sử dụng", "Giữ chỗ / Tạm vắng", "Đã thu hồi"
    };
    private readonly ICollectionView _deviceView;
    private readonly ICollectionView _networkSummaryView;
    private readonly ICollectionView _deviceTypeSummaryView;
    private CancellationTokenSource? _selectedPingCancellationTokenSource;
    private DispatcherTimer? _statusRefreshTimer;
    private bool _isRefreshing;
    private string? _loadedStorageStamp;
    private List<InventoryDevice> _baselineSnapshot = new();
    private string _selectedNetworkCidr = string.Empty;
    private string _currentViewMode = "table";
    private int _lastCardsPerRow;
    private long _lastNetworkPopupClosedTick;
    private long _lastFreeIpPopupClosedTick;
    private bool _isReportsExpanded;

    private double GetReportsTargetHeight()
    {
        double h = ActualHeight;
        if (h <= 0) return 176;
        return h < 680 ? 132 : (h >= 880 ? 220 : 176);
    }

    private void InfrastructureManagementView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (kpiInfrastructureGrid is not null)
        {
            kpiInfrastructureGrid.Columns = e.NewSize.Width >= 980 ? 6 : (e.NewSize.Width >= 640 ? 3 : 2);
        }

        if (_isReportsExpanded && reportsDrawer is not null)
        {
            reportsDrawer.BeginAnimation(HeightProperty, null);
            reportsDrawer.Height = GetReportsTargetHeight();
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

    private void BtnToggleReports_Click(object sender, RoutedEventArgs e)
    {
        _isReportsExpanded = !_isReportsExpanded;
        if (_isReportsExpanded)
        {
            reportsDrawer.Visibility = Visibility.Visible;
            reportsDrawer.Margin = new Thickness(0, 0, 0, 10);
            double targetHeight = GetReportsTargetHeight();

            var heightAnim = new DoubleAnimation(reportsDrawer.ActualHeight, targetHeight, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var opacityAnim = new DoubleAnimation(reportsDrawer.Opacity, 1.0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var chevronAnim = new DoubleAnimation(180, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };

            reportsDrawer.BeginAnimation(HeightProperty, heightAnim);
            reportsDrawer.BeginAnimation(OpacityProperty, opacityAnim);
            ReportsChevronTransform.BeginAnimation(RotateTransform.AngleProperty, chevronAnim);
        }
        else
        {
            var heightAnim = new DoubleAnimation(reportsDrawer.ActualHeight, 0, TimeSpan.FromMilliseconds(210))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            heightAnim.Completed += (_, _) =>
            {
                if (!_isReportsExpanded)
                {
                    reportsDrawer.Visibility = Visibility.Collapsed;
                    reportsDrawer.Margin = new Thickness(0);
                }
            };
            var opacityAnim = new DoubleAnimation(reportsDrawer.Opacity, 0.0, TimeSpan.FromMilliseconds(180));
            var chevronAnim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };

            reportsDrawer.BeginAnimation(HeightProperty, heightAnim);
            reportsDrawer.BeginAnimation(OpacityProperty, opacityAnim);
            ReportsChevronTransform.BeginAnimation(RotateTransform.AngleProperty, chevronAnim);
        }
    }

    public IReadOnlyList<string> DeviceTypeOptions => _deviceTypeOptions;
    public IReadOnlyList<string> AllocationStateOptions => _allocationStateOptions;
    public ICollectionView DeviceView => _deviceView;

    public InfrastructureManagementView()
    {
        InitializeComponent();
        PopupTransitionAnimation.Configure(NetworkSelectorPopup);
        PopupTransitionAnimation.Configure(FreeIpPopup);
        PopupTransitionAnimation.Configure(InfrastructureContextPopup);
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

        SafeRefreshDeviceView();
        RefreshReports();
        UpdateSelectedPingControls();
        SetViewMode("table");
    }

    private void ConfigureInfrastructureIpColumnContextMenu()
    {
        // Đã thay thế ContextMenu 2 mục bằng Liquid Glass Popup Menu dùng chung cho toàn bảng.
    }

    private void DgInfrastructureDevices_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        // Giữ nguyên menu Cut/Copy/Paste mặc định khi người dùng đang sửa chữ trong ô.
        if (IsWithinTextEditor(source))
        {
            return;
        }

        DataGridRow? row = FindVisualAncestor<DataGridRow>(source);
        if (row?.Item is InventoryDevice clickedDevice && !dgInfrastructureDevices.SelectedItems.Contains(clickedDevice))
        {
            dgInfrastructureDevices.SelectedItem = clickedDevice;
        }

        UpdateInfrastructureContextPopupState();
        e.Handled = true;
        PopupTransitionAnimation.Open(InfrastructureContextPopup);
    }

    private void UpdateInfrastructureContextPopupState()
    {
        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        int count = selected.Length;
        bool busy = _selectedPingCancellationTokenSource is not null;

        lblCtxInfraHeaderSub.Text = count > 1 ? $"ĐÃ CHỌN {count:N0} THIẾT BỊ" : "QUẢN LÝ HẠ TẦNG";
        lblCtxInfraHeaderTitle.Text = count == 1
            ? $"{selected[0].IpAddress} ({selected[0].DeviceType})"
            : count > 1 ? "Thao tác hàng loạt" : "Chưa chọn dòng";

        btnCtxInfraPingSelected.IsEnabled = count > 0 && !busy;
        btnCtxInfraWol.IsEnabled = count == 1;
        btnCtxInfraTcpTester.IsEnabled = count == 1 && !string.IsNullOrWhiteSpace(selected[0].IpAddress);
        btnCtxInfraDiagnostics.IsEnabled = count == 1;
        btnCtxInfraViewDetails.IsEnabled = count == 1;
        btnCtxInfraHistory.IsEnabled = count == 1;
        btnCtxInfraCopyIp.IsEnabled = count > 0;
        btnCtxInfraCopyMac.IsEnabled = selected.Any(d => !string.IsNullOrWhiteSpace(d.MacAddress) && d.MacAddress != "—");
        btnCtxInfraCopySummary.IsEnabled = count > 0;
        btnCtxInfraFilterCidr.IsEnabled = count == 1 && !string.IsNullOrWhiteSpace(selected[0].NetworkCidr);
        btnCtxInfraDelete.IsEnabled = count > 0 && !busy;
    }

    private void CtxInfraPingSelected_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        BtnPingSelectedDevices_Click(sender, e);
    }

    private async void CtxInfraWol_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        WolSendResult result = await _diagnosticsService.SendWakeOnLanAsync(selected.MacAddress, selected.NetworkCidr);
        if (!result.Success)
        {
            var errorWindow = new WolErrorWindow(
                $"{selected.Hostname} ({selected.IpAddress})",
                result.ErrorMessage,
                result.Hint)
            {
                Owner = Window.GetWindow(this)
            };
            errorWindow.ShowDialog();
            return;
        }

        ToastHost.Show(
            "Đã gửi Wake-on-LAN",
            $"Đã gửi gói Magic Packet tới {selected.Hostname} ({selected.MacAddress}) qua {result.TargetEndpoint}.",
            ToastKind.Success);
    }

    private void CtxInfraDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        var window = new NetworkDiagnosticsWindow(selected.IpAddress, selected.MacAddress)
        {
            Owner = Window.GetWindow(this)
        };
        window.Show();
    }

    private void CtxInfraTcpTester_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null || string.IsNullOrWhiteSpace(selected.IpAddress))
        {
            return;
        }

        var window = new TcpPortTesterWindow(initialTarget: selected.IpAddress)
        {
            Owner = Window.GetWindow(this)
        };
        window.Show();
    }

    private void CtxInfraViewDetails_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        string details = $"IP: {selected.IpAddress}\n" +
                         $"Dải mạng: {selected.NetworkCidr}\n" +
                         $"Hostname: {selected.Hostname}\n" +
                         $"MAC / Hãng: {selected.MacAddress} ({selected.Manufacturer})\n" +
                         $"Trạng thái: {selected.CurrentStatus}\n" +
                         $"Phương pháp: {selected.LastProbeMethod}\n" +
                         $"Bằng chứng: {selected.LastStatusReason}\n" +
                         $"Cảnh báo IP-MAC: {selected.BindingAlert} ({selected.BindingAlertDetails})";

        ToastHost.Show(
            $"Chi tiết {selected.IpAddress}",
            selected.LastStatusReason,
            selected.BindingAlert == "Xung đột IP" ? ToastKind.Error : ToastKind.Info,
            details: details);
    }

    private async void CtxInfraHistory_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        List<DeviceAuditLogEntry> auditEntries = await Task.Run(() =>
            _auditLogService.LoadForDevice(selected.DeviceId, selected.IpAddress));
        IpMacBindingState bindingState = await Task.Run(() => _service.LoadBindingState());
        List<IpMacChangeLog> ipMacLogs = bindingState.ChangeLogs
            .Where(l => string.Equals(l.IpAddress?.Trim(), selected.IpAddress?.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var historyWindow = new DeviceHistoryWindow(selected, auditEntries, ipMacLogs)
        {
            Owner = Window.GetWindow(this)
        };
        if (historyWindow.ShowDialog() == true && historyWindow.SavedChanges)
        {
            await SaveAsync(showMessage: false);
            ToastHost.Show(
                "Đã lưu thuộc tính mở rộng",
                $"Đã cập nhật thông tin & ghi nhật ký thay đổi cho {selected.IpAddress}.",
                ToastKind.Success);
        }
    }

    private void CtxInfraCopyIp_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        string[] ips = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>()
            .Select(d => d.IpAddress)
            .Where(ip => !string.IsNullOrWhiteSpace(ip))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (ips.Length > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, ips));
            ToastHost.Show("Đã sao chép IP", $"Đã sao chép {ips.Length:N0} địa chỉ IP vào clipboard.", ToastKind.Info);
        }
    }

    private void CtxInfraCopyMac_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        string[] macs = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>()
            .Select(d => d.MacAddress)
            .Where(m => !string.IsNullOrWhiteSpace(m) && m != "—")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (macs.Length > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, macs));
            ToastHost.Show("Đã sao chép MAC", $"Đã sao chép {macs.Length:N0} địa chỉ MAC vào clipboard.", ToastKind.Info);
        }
    }

    private void CtxInfraCopySummary_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        string[] lines = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>()
            .Select(d => $"{d.IpAddress} | {d.Hostname} | {d.MacAddress} | {d.DeviceType} | {d.Location}")
            .ToArray();
        if (lines.Length > 0)
        {
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            ToastHost.Show("Đã sao chép thông tin", $"Đã sao chép tóm tắt {lines.Length:N0} thiết bị.", ToastKind.Info);
        }
    }

    private void CtxInfraQuickAssignType_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        if (sender is not Button { Tag: string deviceType })
        {
            return;
        }

        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (InventoryDevice device in selected)
        {
            device.DeviceType = deviceType;
        }

        SafeRefreshDeviceView();
        RefreshReports();
        ToastHost.Show(
            "Đã cập nhật loại thiết bị",
            $"Đã gán '{deviceType}' cho {selected.Length:N0} thiết bị (bấm Lưu thay đổi để ghi xuống đĩa).",
            ToastKind.Success);
    }

    private void CtxInfraFilterCidr_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null || string.IsNullOrWhiteSpace(selected.NetworkCidr))
        {
            return;
        }

        _selectedNetworkCidr = selected.NetworkCidr.Trim();
        txtSelectedNetworkButton.Text = $"Dải mạng: {_selectedNetworkCidr}  ▾";
        SafeRefreshDeviceView();
        txtVisibleCount.Text = $"{_devices.Count(FilterDevice):N0} thiết bị";
        if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
        UpdateSelectedPingControls();
    }

    private async void CtxInfraDelete_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        string previewIps = string.Join(", ", selected.Take(5).Select(d => d.IpAddress));
        if (selected.Length > 5)
        {
            previewIps += $" (+{selected.Length - 5} IP khác)";
        }

        MessageBoxResult confirm = MessageBox.Show(
            Window.GetWindow(this),
            $"Bạn có chắc muốn xóa {selected.Length:N0} thiết bị khỏi danh mục?\n\nIP: {previewIps}",
            "Xác nhận xóa thiết bị",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (InventoryDevice device in selected)
        {
            _devices.Remove(device);
        }

        SafeRefreshDeviceView();
        await SaveAsync(showMessage: false);
        ToastHost.Show("Đã xóa thiết bị", $"Đã xóa {selected.Length:N0} bản ghi khỏi danh mục hạ tầng.", ToastKind.Warning);
    }

    private static bool IsWithinTextEditor(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextBoxBase or PasswordBox)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private static T? FindVisualAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T match)
            {
                return match;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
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
            IpMacBindingState bindingState = await Task.Run(() => _service.LoadBindingState());
            _diagramState = await Task.Run(() => _diagramLayoutService.Load());
            ApplyBindingAlerts(loaded, bindingState);
            _devices.ReplaceAll(loaded);
            _baselineSnapshot = loaded.Select(CloneDevice).ToList();
            _loadedStorageStamp = await Task.Run(() => _service.GetStorageStamp());
            SafeRefreshDeviceView();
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

    private static void ApplyBindingAlerts(IList<InventoryDevice> devices, IpMacBindingState state)
    {
        var conflictMacsByIp = state.CurrentBindings
            .Where(b => b.Status == Models.BindingStatus.Conflict && !string.IsNullOrWhiteSpace(b.IpAddress))
            .GroupBy(b => b.IpAddress.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Select(b => b.MacAddress).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var latestLogByIp = state.ChangeLogs
            .Where(l => !string.IsNullOrWhiteSpace(l.IpAddress))
            .GroupBy(l => l.IpAddress.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(l => l.DetectedAt).First(),
                StringComparer.OrdinalIgnoreCase);

        foreach (InventoryDevice device in devices)
        {
            string ip = device.IpAddress?.Trim() ?? string.Empty;
            if (conflictMacsByIp.TryGetValue(ip, out List<string>? conflictMacs) && conflictMacs is { Count: > 0 })
            {
                device.BindingAlert = "Xung đột IP";
                device.BindingAlertDetails = $"Phát hiện nhiều MAC cùng dùng IP {ip}: {string.Join(", ", conflictMacs)}.";
            }
            else if (latestLogByIp.TryGetValue(ip, out IpMacChangeLog? log))
            {
                if (log.EventType == ChangeEventType.MAC_CHANGED)
                {
                    device.BindingAlert = "Đổi MAC";
                    device.BindingAlertDetails = $"MAC đổi từ {log.PreviousMacAddress} → {log.MacAddress} lúc {log.DetectedAt:dd/MM/yyyy HH:mm}. {log.Details}";
                }
                else if (log.EventType == ChangeEventType.IP_CHANGED)
                {
                    device.BindingAlert = "Đổi IP";
                    device.BindingAlertDetails = $"MAC {log.MacAddress} đổi IP từ {log.PreviousIpAddress} → {log.IpAddress} lúc {log.DetectedAt:dd/MM/yyyy HH:mm}.";
                }
                else
                {
                    device.BindingAlert = "—";
                    device.BindingAlertDetails = "Chưa ghi nhận xung đột IP hoặc đổi MAC.";
                }
            }
            else
            {
                device.BindingAlert = "—";
                device.BindingAlertDetails = "Chưa ghi nhận xung đột IP hoặc đổi MAC.";
            }
        }
    }

    private void FreeIpPopup_Closed(object? sender, EventArgs e)
    {
        _lastFreeIpPopupClosedTick = Environment.TickCount64;
    }

    private void BtnFreeIpChecker_Click(object sender, RoutedEventArgs e)
    {
        if (FreeIpPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(FreeIpPopup);
            return;
        }

        if (Environment.TickCount64 - _lastFreeIpPopupClosedTick < 250)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(txtFreeIpCidr.Text))
        {
            string defaultCidr = !string.IsNullOrEmpty(_selectedNetworkCidr) &&
                                 !string.Equals(_selectedNetworkCidr, ALL_NETWORKS_OPTION, StringComparison.OrdinalIgnoreCase) &&
                                 IsValidIpv4Cidr(_selectedNetworkCidr)
                ? _selectedNetworkCidr
                : "192.168.1.0/24";
            txtFreeIpCidr.Text = defaultCidr;
        }

        AnalyzeFreeIpsForCidr(txtFreeIpCidr.Text);
        PopupTransitionAnimation.Open(FreeIpPopup);
    }

    private void BtnAnalyzeFreeIps_Click(object sender, RoutedEventArgs e)
    {
        AnalyzeFreeIpsForCidr(txtFreeIpCidr.Text);
    }

    private void AnalyzeFreeIpsForCidr(string rawCidr)
    {
        string cidrText = rawCidr?.Trim() ?? string.Empty;
        if (!IsValidIpv4Cidr(cidrText))
        {
            lblFreeIpSummary.Text = "CIDR không hợp lệ (ví dụ: 192.168.1.0/24).";
            lstFreeIps.ItemsSource = Array.Empty<string>();
            return;
        }

        string[] parts = cidrText.Split('/');
        int prefix = int.Parse(parts[1], CultureInfo.InvariantCulture);
        if (prefix < 22)
        {
            lblFreeIpSummary.Text = "Chỉ hỗ trợ tìm IP trống cho dải từ /22 đến /32 (tối đa 1.022 IP).";
            lstFreeIps.ItemsSource = Array.Empty<string>();
            return;
        }

        SubnetInfo info = _networkCalculator.CalculateSubnet(parts[0], prefix);
        uint startIp = IpToUint(info.FirstHost);
        uint endIp = IpToUint(info.LastHost);

        var allocatedSet = new HashSet<string>(
            _devices.Where(d => d.IsIpAllocated).SelectMany(d => d.AllAssignedIps),
            StringComparer.OrdinalIgnoreCase);

        var freeIps = new List<string>();
        int allocatedInCidr = 0;
        for (uint addr = startIp; addr <= endIp; addr++)
        {
            string ip = UintToIp(addr);
            if (allocatedSet.Contains(ip))
            {
                allocatedInCidr++;
            }
            else
            {
                freeIps.Add(ip);
            }
        }

        lblFreeIpSummary.Text = $"{info.NetworkAddress}/{prefix}: {freeIps.Count:N0} IP chưa ghi nhận · {allocatedInCidr:N0} IP đã cấp phát (gồm máy đang tắt).";
        lstFreeIps.ItemsSource = freeIps;
    }

    private void TxtCheckIpAllocation_TextChanged(object sender, TextChangedEventArgs e)
    {
        string ip = txtCheckIpAllocation.Text?.Trim() ?? string.Empty;
        if (ip.Length == 0)
        {
            lblCheckIpAllocationResult.Text = "Nhập IP để kiểm tra trạng thái cấp phát.";
            lblCheckIpAllocationResult.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(71, 85, 105));
            return;
        }

        if (!IPAddress.TryParse(ip, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            lblCheckIpAllocationResult.Text = "Địa chỉ IPv4 chưa đúng định dạng.";
            lblCheckIpAllocationResult.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(217, 119, 6));
            return;
        }

        InventoryDevice? existing = _devices.FirstOrDefault(d =>
            d.AllAssignedIps.Any(assigned => string.Equals(assigned, ip, StringComparison.OrdinalIgnoreCase)));
        if (existing is not null)
        {
            string hostInfo = string.IsNullOrWhiteSpace(existing.Hostname) || existing.Hostname == "—" ? "Chưa rõ hostname" : existing.Hostname;
            string locInfo = string.IsNullOrWhiteSpace(existing.Location) ? "Chưa rõ vị trí" : existing.Location;
            if (!existing.IsIpAllocated)
            {
                lblCheckIpAllocationResult.Text = $"✓ ĐÃ THU HỒI từ {hostInfo} ({existing.DeviceType}) — có thể cấp phát lại cho thiết bị khác.";
                lblCheckIpAllocationResult.Foreground = new SolidColorBrush(Color.FromRgb(5, 150, 105));
            }
            else
            {
                string stateLabel = string.Equals(existing.AllocationState, "Giữ chỗ / Tạm vắng", StringComparison.OrdinalIgnoreCase)
                    ? "ĐÃ GIỮ CHỖ (TẠM VẮNG)"
                    : "ĐÃ CẤP PHÁT";
                lblCheckIpAllocationResult.Text = $"⚠ {stateLabel} cho {hostInfo} ({existing.DeviceType}) · MAC: {existing.MacAddress} · Trạng thái mạng: {existing.CurrentStatus} · Vị trí: {locInfo}. Không nên cấp trùng!";
                lblCheckIpAllocationResult.Foreground = new SolidColorBrush(Color.FromRgb(225, 29, 72));
            }
        }
        else
        {
            lblCheckIpAllocationResult.Text = "✓ Chưa từng ghi nhận trong danh mục (có thể cấp phát nếu nằm ngoài dải DHCP động).";
            lblCheckIpAllocationResult.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(5, 150, 105));
        }
    }

    private void BtnReserveFreeIp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string ip })
        {
            PopupTransitionAnimation.Close(FreeIpPopup);
            pnlAddDevice.Visibility = Visibility.Visible;
            txtNewIp.Text = ip;
            if (IsValidIpv4Cidr(txtFreeIpCidr.Text))
            {
                txtNewNetworkCidr.Text = NormalizeIpv4Cidr(txtFreeIpCidr.Text.Trim());
            }

            txtNewHostname.Focus();
        }
    }

    private static uint IpToUint(string ip)
    {
        byte[] bytes = IPAddress.Parse(ip).GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static string UintToIp(uint value) =>
        $"{(value >> 24) & 0xFF}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";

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
        bool diagram = mode == "diagram";
        dgInfrastructureDevices.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        lstTopologyVirtualized.Visibility = (mode is "2d" or "iso") ? Visibility.Visible : Visibility.Collapsed;
        diagramEditorPanel.Visibility = diagram ? Visibility.Visible : Visibility.Collapsed;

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
        btnViewDiagram.Background = diagram ? activeBg : inactiveBg;
        btnViewDiagram.Foreground = diagram ? activeFg : inactiveFg;

        if (mode is "2d" or "iso")
        {
            RefreshFilteredTopology();
        }
        else if (diagram)
        {
            RenderInteractiveDiagram();
        }
    }

    private sealed record DiagramComboItem(Guid DeviceId, string Display)
    {
        public override string ToString() => Display;
    }

    private void RenderInteractiveDiagram()
    {
        if (diagramCanvas is null)
        {
            return;
        }

        diagramCanvas.Children.Clear();
        List<InventoryDevice> visibleDevices = _devices.Where(FilterDevice).Take(120).ToList();
        var visibleById = visibleDevices.ToDictionary(d => d.DeviceId);

        List<DiagramComboItem> comboItems = visibleDevices
            .Select(d => new DiagramComboItem(d.DeviceId, $"{d.IpAddress} ({d.Hostname})"))
            .ToList();
        cmbLinkFrom.ItemsSource = comboItems;
        cmbLinkTo.ItemsSource = comboItems;
        if (comboItems.Count >= 2)
        {
            if (cmbLinkFrom.SelectedIndex < 0) cmbLinkFrom.SelectedIndex = 0;
            if (cmbLinkTo.SelectedIndex < 0) cmbLinkTo.SelectedIndex = 1;
        }

        const double cardW = 166;
        const double cardH = 66;
        var nodePosMap = new Dictionary<Guid, Point>();
        var nodeElements = new Dictionary<Guid, Border>();

        for (int i = 0; i < visibleDevices.Count; i++)
        {
            InventoryDevice dev = visibleDevices[i];
            DiagramNodePosition? saved = _diagramState.Nodes.FirstOrDefault(n => n.DeviceId == dev.DeviceId);
            double x = saved?.X ?? (24 + (i % 5) * 210);
            double y = saved?.Y ?? (24 + (i / 5) * 110);
            nodePosMap[dev.DeviceId] = new Point(x, y);
        }

        void RedrawLinks()
        {
            var toRemove = diagramCanvas.Children.OfType<FrameworkElement>()
                .Where(el => Equals(el.Tag, "DiagramLinkVisual"))
                .ToList();
            foreach (FrameworkElement el in toRemove)
            {
                diagramCanvas.Children.Remove(el);
            }

            foreach (DiagramLink link in _diagramState.Links)
            {
                if (!nodePosMap.TryGetValue(link.FromDeviceId, out Point p1) ||
                    !nodePosMap.TryGetValue(link.ToDeviceId, out Point p2))
                {
                    continue;
                }

                double x1 = p1.X + cardW / 2;
                double y1 = p1.Y + cardH / 2;
                double x2 = p2.X + cardW / 2;
                double y2 = p2.Y + cardH / 2;

                Brush stroke = link.LinkType switch
                {
                    "Fiber" => new SolidColorBrush(Color.FromRgb(5, 150, 105)),
                    "Wi-Fi" => new SolidColorBrush(Color.FromRgb(14, 165, 233)),
                    _ => new SolidColorBrush(Color.FromRgb(37, 99, 235))
                };

                var line = new System.Windows.Shapes.Line
                {
                    X1 = x1,
                    Y1 = y1,
                    X2 = x2,
                    Y2 = y2,
                    Stroke = stroke,
                    StrokeThickness = 2,
                    Tag = "DiagramLinkVisual",
                    IsHitTestVisible = false
                };
                if (link.LinkType == "Wi-Fi")
                {
                    line.StrokeDashArray = new DoubleCollection { 4, 3 };
                }

                Canvas.SetZIndex(line, 0);
                diagramCanvas.Children.Add(line);

                string labelText = $"{link.FromPort} ↔ {link.ToPort}".Trim(' ', '↔');
                if (!string.IsNullOrWhiteSpace(labelText))
                {
                    var badge = new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                        BorderBrush = stroke,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(6, 2, 6, 2),
                        Tag = "DiagramLinkVisual",
                        IsHitTestVisible = false,
                        Child = new TextBlock
                        {
                            Text = $"{link.FromPort} ↔ {link.ToPort}",
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = stroke
                        }
                    };
                    Canvas.SetLeft(badge, (x1 + x2) / 2 - 36);
                    Canvas.SetTop(badge, (y1 + y2) / 2 - 11);
                    Canvas.SetZIndex(badge, 1);
                    diagramCanvas.Children.Add(badge);
                }
            }
        }

        foreach (InventoryDevice dev in visibleDevices)
        {
            Point pos = nodePosMap[dev.DeviceId];
            var card = new Border
            {
                Width = cardW,
                Height = cardH,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253)),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10, 7, 10, 7),
                Cursor = Cursors.SizeAll,
                Tag = dev.DeviceId
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = dev.IpAddress,
                FontWeight = FontWeights.Bold,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42))
            });
            stack.Children.Add(new TextBlock
            {
                Text = dev.Hostname,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock
            {
                Text = dev.DeviceType,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            card.Child = stack;

            bool isDragging = false;
            Point dragStart = default;
            Point origPos = default;

            card.MouseLeftButtonDown += (_, args) =>
            {
                isDragging = true;
                dragStart = args.GetPosition(diagramCanvas);
                origPos = nodePosMap[dev.DeviceId];
                card.CaptureMouse();
                args.Handled = true;
            };
            card.MouseMove += (_, args) =>
            {
                if (!isDragging) return;
                Point cur = args.GetPosition(diagramCanvas);
                double nx = Math.Max(8, origPos.X + (cur.X - dragStart.X));
                double ny = Math.Max(8, origPos.Y + (cur.Y - dragStart.Y));
                nodePosMap[dev.DeviceId] = new Point(nx, ny);
                Canvas.SetLeft(card, nx);
                Canvas.SetTop(card, ny);
                RedrawLinks();
            };
            card.MouseLeftButtonUp += (_, args) =>
            {
                if (!isDragging) return;
                isDragging = false;
                card.ReleaseMouseCapture();
                Point finalPt = nodePosMap[dev.DeviceId];
                DiagramNodePosition? existingPos = _diagramState.Nodes.FirstOrDefault(n => n.DeviceId == dev.DeviceId);
                if (existingPos is null)
                {
                    _diagramState.Nodes.Add(new DiagramNodePosition { DeviceId = dev.DeviceId, X = finalPt.X, Y = finalPt.Y });
                }
                else
                {
                    existingPos.X = finalPt.X;
                    existingPos.Y = finalPt.Y;
                }
                args.Handled = true;
            };

            Canvas.SetLeft(card, pos.X);
            Canvas.SetTop(card, pos.Y);
            Canvas.SetZIndex(card, 2);
            nodeElements[dev.DeviceId] = card;
            diagramCanvas.Children.Add(card);
        }

        RedrawLinks();
    }

    private void BtnAddDiagramLink_Click(object sender, RoutedEventArgs e)
    {
        if (cmbLinkFrom.SelectedItem is not DiagramComboItem fromItem ||
            cmbLinkTo.SelectedItem is not DiagramComboItem toItem ||
            fromItem.DeviceId == toItem.DeviceId)
        {
            return;
        }

        string linkType = (cmbLinkType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Ethernet";
        _diagramState.Links.Add(new DiagramLink
        {
            FromDeviceId = fromItem.DeviceId,
            ToDeviceId = toItem.DeviceId,
            FromPort = string.IsNullOrWhiteSpace(txtLinkFromPort.Text) ? "Port A" : txtLinkFromPort.Text.Trim(),
            ToPort = string.IsNullOrWhiteSpace(txtLinkToPort.Text) ? "Port B" : txtLinkToPort.Text.Trim(),
            LinkType = linkType
        });

        RenderInteractiveDiagram();
    }

    private void BtnRemoveDiagramLink_Click(object sender, RoutedEventArgs e)
    {
        if (cmbLinkFrom.SelectedItem is not DiagramComboItem fromItem ||
            cmbLinkTo.SelectedItem is not DiagramComboItem toItem)
        {
            return;
        }

        _diagramState.Links.RemoveAll(l =>
            (l.FromDeviceId == fromItem.DeviceId && l.ToDeviceId == toItem.DeviceId) ||
            (l.FromDeviceId == toItem.DeviceId && l.ToDeviceId == fromItem.DeviceId));
        RenderInteractiveDiagram();
    }

    private void BtnSaveDiagram_Click(object sender, RoutedEventArgs e)
    {
        _diagramLayoutService.Save(_diagramState);
        ToastHost.Show("Đã lưu sơ đồ", $"Đã lưu {_diagramState.Nodes.Count:N0} vị trí và {_diagramState.Links.Count:N0} kết nối.", ToastKind.Success);
    }

    private void BtnAutoArrangeDiagram_Click(object sender, RoutedEventArgs e)
    {
        List<InventoryDevice> visible = _devices.Where(FilterDevice).Take(120).ToList();
        for (int i = 0; i < visible.Count; i++)
        {
            double x = 24 + (i % 5) * 210;
            double y = 24 + (i / 5) * 110;
            DiagramNodePosition? node = _diagramState.Nodes.FirstOrDefault(n => n.DeviceId == visible[i].DeviceId);
            if (node is null)
            {
                _diagramState.Nodes.Add(new DiagramNodePosition { DeviceId = visible[i].DeviceId, X = x, Y = y });
            }
            else
            {
                node.X = x;
                node.Y = y;
            }
        }
        RenderInteractiveDiagram();
    }

    private async Task SaveAsync(bool showMessage)
    {
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        List<InventoryDevice> snapshot = _devices.Select(CloneDevice).ToList();
        List<DeviceAuditLogEntry> auditEntries = DeviceAuditLogService.DiffDevices(_baselineSnapshot, snapshot, "ManualEdit");
        try
        {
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
            SafeRefreshDeviceView();
        RefreshReports();
            if (showMessage)
            {
                ToastHost.Show(
                    "Đã lưu dữ liệu",
                    "Đã lưu danh mục thiết bị và thông tin quản lý hạ tầng.",
                    ToastKind.Success,
                    details: $"Tổng số bản ghi đã lưu: {snapshot.Count:N0} thiết bị.\nLưu cục bộ tại: %LOCALAPPDATA%\\NetworkTools");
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
        DeviceId = device.DeviceId == Guid.Empty ? Guid.NewGuid() : device.DeviceId,
        AssetTag = device.AssetTag,
        Owner = device.Owner,
        AllocationState = string.IsNullOrWhiteSpace(device.AllocationState) ? "Đang sử dụng" : device.AllocationState,
        AttachedComponents = device.AttachedComponents is not null ? new List<string>(device.AttachedComponents) : new List<string>(),
        CustomAttributes = device.CustomAttributes is not null
            ? new Dictionary<string, string>(device.CustomAttributes, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        AdditionalIps = device.AdditionalIps is not null ? new List<string>(device.AdditionalIps) : new List<string>(),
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

    private void BtnOpenGlobalAuditLog_Click(object sender, RoutedEventArgs e)
    {
        var window = new GlobalAuditLogWindow { Owner = Window.GetWindow(this) };
        window.Show();
    }

    private async void BtnImportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CsvImportWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.ImportCompleted)
        {
            await RefreshFromStorageAsync(forceReload: true);
            ToastHost.Show("Nhập CSV thành công", dialog.ImportSummaryMessage, ToastKind.Success);
        }
    }
    private void BtnViewTable_Click(object sender, RoutedEventArgs e) => SetViewMode("table");
    private void BtnView2D_Click(object sender, RoutedEventArgs e) => SetViewMode("2d");
    private void BtnViewIso_Click(object sender, RoutedEventArgs e) => SetViewMode("iso");
    private void BtnViewDiagram_Click(object sender, RoutedEventArgs e) => SetViewMode("diagram");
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

    private void SortInfrastructureIpAscending_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        SortInfrastructureDevicesByIp(ListSortDirection.Ascending);
    }

    private void SortInfrastructureIpDescending_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        SortInfrastructureDevicesByIp(ListSortDirection.Descending);
    }

    private void SortInfrastructureDevicesByIp(ListSortDirection direction)
    {
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        _deviceView.SortDescriptions.Clear();
        _deviceView.SortDescriptions.Add(new SortDescription(
            nameof(InventoryDevice.Ipv4SortKey), direction));
        SafeRefreshDeviceView();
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
            ToastHost.Show(
                "Xuất báo cáo thành công",
                $"Đã xuất {rows.Count - 1:N0} thiết bị ra tệp CSV.",
                ToastKind.Success,
                details: $"Đường dẫn tệp:\n{dialog.FileName}");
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
