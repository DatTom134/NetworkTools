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
    private readonly Topology3DSpaceService _spaceConfigService = new();
    private readonly NetworkCalculator _networkCalculator = new();
    private DiagramLayoutState _diagramState = new();
    private Topology3DSpaceConfig _spaceConfig = new();
    private readonly BatchObservableCollection<InventoryDevice> _devices = new();
    private readonly SelectedIpPingService _selectedIpPingService = new();
    private readonly BatchObservableCollection<InfrastructureNetworkSummary> _networkSummaries = new();
    private readonly ObservableCollection<InfrastructureNetworkSummary> _networkPopupChoices = new();
    private readonly BatchObservableCollection<object> _topologyRows = new();
    private readonly BatchObservableCollection<InfrastructureDeviceTypeSummary> _deviceTypeSummaries = new();
    private readonly DeviceTypeService _deviceTypeService = new();
    private List<string> _deviceTypeOptions = new();
    private readonly IReadOnlyList<string> _allocationStateOptions = DeviceDeletionHelper.StandardAllocationStates;
    private readonly ICollectionView _deviceView;
    private readonly ICollectionView _networkSummaryView;
    private readonly ICollectionView _deviceTypeSummaryView;
    private CancellationTokenSource? _selectedPingCancellationTokenSource;
    private DispatcherTimer? _statusRefreshTimer;
    private DispatcherTimer? _searchDebounceTimer;
    private DispatcherTimer? _summaryFilterDebounceTimer;
    private string _activeSearchQuery = string.Empty;
    private const string AllDepartmentsOption = "Tất cả bộ phận";
    private const string UnassignedDepartmentOption = "Chưa gán bộ phận";
    private readonly DepartmentService _departmentService = new();
    private string _activeSelectedType = "Tất cả loại thiết bị";
    private string _activeSelectedDepartment = AllDepartmentsOption;
    private string _activeSelectedStatus = "Tất cả trạng thái";
    private string _activeFilterCidr = string.Empty;
    private bool _isRefreshing;
    private string? _loadedStorageStamp;
    private List<InventoryDevice> _baselineSnapshot = new();
    private string _selectedNetworkCidr = string.Empty;
    private string _currentViewMode = "table";
    private Topology3DWindow? _topology3DWindow;
    private bool _topology3dInitialized;
    private bool _topology3dPageReady;
    private int _lastCardsPerRow;
    private long _lastNetworkPopupClosedTick;
    private long _lastFreeIpPopupClosedTick;
    private long _lastMoreActionsPopupClosedTick;
    private long _lastColumnPopupClosedTick;
    private bool _isReportsExpanded;
    private readonly HashSet<Guid> _expandedMultiIpDeviceIds = new();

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

    public event Action<InventoryDevice>? OpenInDeviceProfileRequested;
    public event Action? WatchlistUpdated;
    public IReadOnlyList<string> DeviceTypeOptions => _deviceTypeOptions;

    private void OnDeviceTypesChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            string? prevFilter = cmbTypeFilter.SelectedItem as string;
            string? prevNew = cmbNewDeviceType.SelectedItem as string;
            _deviceTypeOptions = _deviceTypeService.Load();
            List<string> filterItems = new[] { "Tất cả loại thiết bị" }.Concat(_deviceTypeOptions).ToList();
            cmbTypeFilter.ItemsSource = filterItems;
            cmbTypeFilter.SelectedItem = prevFilter is not null && filterItems.Contains(prevFilter)
                ? prevFilter
                : "Tất cả loại thiết bị";
            cmbNewDeviceType.ItemsSource = _deviceTypeOptions;
            cmbNewDeviceType.SelectedItem = prevNew is not null && _deviceTypeOptions.Contains(prevNew)
                ? prevNew
                : DeviceTypeService.UnclassifiedType;
        }));
    }
    public IReadOnlyList<string> AllocationStateOptions => _allocationStateOptions;
    public ICollectionView DeviceView => _deviceView;

    public InfrastructureManagementView()
    {
        InitializeComponent();
        PopupTransitionAnimation.Configure(NetworkSelectorPopup);
        PopupTransitionAnimation.Configure(FreeIpPopup);
        PopupTransitionAnimation.Configure(InfrastructureContextPopup);
        PopupTransitionAnimation.Configure(MoreActionsPopup);
        PopupTransitionAnimation.Configure(ColumnVisibilityPopup);
        MoreActionsPopup.Closed += (_, _) => _lastMoreActionsPopupClosedTick = Environment.TickCount64;
        ColumnVisibilityPopup.Closed += (_, _) => _lastColumnPopupClosedTick = Environment.TickCount64;
        ConfigureInfrastructureIpColumnContextMenu();
        DataContext = this;

        _searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(180)
        };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            ApplySearchFilterNow();
        };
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

        _deviceTypeOptions = _deviceTypeService.Load();
        cmbTypeFilter.ItemsSource = new[] { "Tất cả loại thiết bị" }.Concat(_deviceTypeOptions).ToList();
        cmbTypeFilter.SelectedIndex = 0;
        RefreshDepartmentFilterOptions();
        cmbStatusFilter.ItemsSource = new[]
        {
            "Tất cả trạng thái", "Đang phản hồi", "ICMP phản hồi", "TCP có dịch vụ mở",
            "TCP chủ động từ chối", "Không phản hồi", "Dữ liệu cũ", "Chưa xác minh"
        };
        cmbStatusFilter.SelectedIndex = 0;
        cmbNewDeviceType.ItemsSource = _deviceTypeOptions;
        cmbNewDeviceType.SelectedItem = DeviceTypeService.ActiveUnclassifiedLabel;
        DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        Loaded += (_, _) =>
        {
            DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
            DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        };
        Unloaded += (_, _) => DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;

        SafeRefreshDeviceView();
        RefreshReports();
        UpdateSelectedPingControls();
        SetViewMode("table");

        DataGridColumnManager.ApplySavedVisibility(dgInfrastructureDevices, InfrastructureGridKey, LockedInfrastructureColumns);
        DataGridColumnManager.AttachHeaderContextMenu(
            dgInfrastructureDevices,
            InfrastructureGridKey,
            OpenColumnVisibilityPopup,
            LockedInfrastructureColumns);
    }

    private void OpenColumnVisibilityPopup()
    {
        DataGridColumnManager.PopulatePopupList(
            dgInfrastructureDevices,
            InfrastructureGridKey,
            pnlColumnCheckBoxes,
            txtColumnSummary,
            LockedInfrastructureColumns);
        PopupTransitionAnimation.Open(ColumnVisibilityPopup);
    }

    private void BtnToggleColumns_Click(object sender, RoutedEventArgs e)
    {
        if (ColumnVisibilityPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(ColumnVisibilityPopup);
            return;
        }

        if (Environment.TickCount64 - _lastColumnPopupClosedTick < 220)
        {
            return;
        }

        OpenColumnVisibilityPopup();
    }

    private void BtnShowAllColumns_Click(object sender, RoutedEventArgs e)
    {
        DataGridColumnManager.ShowAllColumns(
            dgInfrastructureDevices,
            InfrastructureGridKey,
            pnlColumnCheckBoxes,
            txtColumnSummary,
            LockedInfrastructureColumns);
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

        Visibility singleVisibility = count > 1 ? Visibility.Collapsed : Visibility.Visible;
        btnCtxInfraPingSelected.IsEnabled = count > 0 && !busy;
        btnCtxInfraWol.Visibility = singleVisibility;
        btnCtxInfraWol.IsEnabled = count == 1;
        btnCtxInfraTcpTester.Visibility = singleVisibility;
        btnCtxInfraTcpTester.IsEnabled = count == 1 && IsValidIpv4(selected[0].IpAddress);
        btnCtxInfraDiagnostics.Visibility = singleVisibility;
        btnCtxInfraDiagnostics.IsEnabled = count == 1;
        btnCtxInfraViewDetails.Visibility = singleVisibility;
        btnCtxInfraViewDetails.IsEnabled = count == 1;
        btnCtxInfraHistory.Visibility = singleVisibility;
        btnCtxInfraHistory.IsEnabled = count == 1;
        btnCtxInfraOpenProfile.Visibility = singleVisibility;
        btnCtxInfraOpenProfile.IsEnabled = count == 1;
        btnCtxInfraToggleWatchlist.IsEnabled = count > 0;
        btnCtxInfraCopyIp.IsEnabled = count > 0;
        btnCtxInfraCopyMac.IsEnabled = selected.Any(d => !string.IsNullOrWhiteSpace(d.MacAddress) && d.MacAddress != "—");
        btnCtxInfraCopySummary.IsEnabled = count > 0;
        btnCtxInfraFilterCidr.Visibility = singleVisibility;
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
        if (selected is null || !IsValidIpv4(selected.IpAddress))
        {
            ToastHost.Show("Chưa có IP hợp lệ", "Thiết bị này chưa có địa chỉ IPv4 để kiểm tra cổng TCP.", ToastKind.Warning);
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

    private async void CtxInfraToggleWatchlist_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        bool enableWatchlist = selected.Any(d => !d.IsWatchlisted);
        foreach (InventoryDevice dev in selected)
        {
            dev.IsWatchlisted = enableWatchlist;
        }

        SafeRefreshDeviceView();
        await SaveAsync(showMessage: false);
        WatchlistUpdated?.Invoke();
        ToastHost.Show(
            enableWatchlist ? "Đã bật giám sát trọng yếu" : "Đã tắt giám sát trọng yếu",
            $"{selected.Length:N0} thiết bị đã được {(enableWatchlist ? "đưa vào" : "gỡ khỏi")} Watchlist Auto-Ping.",
            ToastKind.Success);
    }

    private void CtxInfraOpenProfile_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice? selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        OpenInDeviceProfileRequested?.Invoke(selected);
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

    private async void CtxInfraQuickAssignType_Click(object sender, RoutedEventArgs e)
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
        await SaveAsync(showMessage: false);
        ToastHost.Show(
            "Đã cập nhật loại thiết bị",
            $"Đã gán '{deviceType}' cho {selected.Length:N0} thiết bị.",
            ToastKind.Success);
    }

    private async void CtxInfraQuickAssignAllocation_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        if (sender is not Button { Tag: string allocationState })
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
            device.AllocationState = allocationState;
        }

        SafeRefreshDeviceView();
        RefreshReports();
        await SaveAsync(showMessage: false);
        ToastHost.Show(
            "Đã cập nhật trạng thái IP",
            $"Đã chuyển {selected.Length:N0} dòng sang trạng thái '{allocationState}'.",
            ToastKind.Success);
    }

    private void CtxInfraBulkEdit_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(InfrastructureContextPopup);
        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        if (cmbBulkDeviceType.Items.Count == 0)
        {
            cmbBulkDeviceType.Items.Add("(Giữ nguyên)");
            foreach (string type in _deviceTypeOptions)
            {
                cmbBulkDeviceType.Items.Add(type);
            }
        }

        cmbBulkAllocationState.SelectedIndex = 0;
        cmbBulkDeviceType.SelectedIndex = 0;
        txtBulkCidr.Clear();
        txtBulkLocation.Clear();
        txtBulkNotes.Clear();
        lblBulkEditTitle.Text = $"Áp dụng cho {selected.Length:N0} dòng đang chọn";
        MotionHelper.OpenModal(pnlBulkEditOverlay, pnlBulkEditCard);
    }

    private void BtnCancelBulkEdit_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.CloseModal(pnlBulkEditOverlay, pnlBulkEditCard);
    }

    private async void BtnApplyBulkEdit_Click(object sender, RoutedEventArgs e)
    {
        InventoryDevice[] selected = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
        if (selected.Length == 0)
        {
            MotionHelper.CloseModal(pnlBulkEditOverlay, pnlBulkEditCard);
            return;
        }

        string cidr = txtBulkCidr.Text.Trim();
        if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
        {
            await AppDialog.WarningAsync(this, "CIDR không hợp lệ", "Dải mạng phải có dạng IPv4/CIDR hợp lệ, ví dụ 192.168.110.0/24.");
            txtBulkCidr.Focus();
            return;
        }

        if (cidr.Length > 0)
        {
            cidr = NormalizeIpv4Cidr(cidr);
        }

        string? selectedState = (cmbBulkAllocationState.SelectedItem as ComboBoxItem)?.Content?.ToString();
        bool applyState = !string.IsNullOrWhiteSpace(selectedState) && selectedState != "(Giữ nguyên)";

        string? selectedType = cmbBulkDeviceType.SelectedItem as string;
        bool applyType = !string.IsNullOrWhiteSpace(selectedType) && selectedType != "(Giữ nguyên)";

        string location = txtBulkLocation.Text.Trim();
        string notes = txtBulkNotes.Text.Trim();

        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);

        foreach (InventoryDevice device in selected)
        {
            if (applyState) device.AllocationState = selectedState!;
            if (applyType) device.DeviceType = selectedType!;
            if (cidr.Length > 0) device.NetworkCidr = cidr;
            if (location.Length > 0) device.Location = location;
            if (notes.Length > 0) device.Notes = notes;
        }

        MotionHelper.CloseModal(pnlBulkEditOverlay, pnlBulkEditCard);
        SafeRefreshDeviceView();
        RefreshReports();
        await SaveAsync(showMessage: false);
        ToastHost.Show(
            "Đã cập nhật hàng loạt",
            $"Đã áp dụng thay đổi cho {selected.Length:N0} dòng đang chọn.",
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
        txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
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

        bool confirm = await AppDialog.ConfirmAsync(
            this,
            "Xác nhận xóa thiết bị",
            $"Bạn có chắc muốn xóa {selected.Length:N0} thiết bị khỏi danh mục?\n\nIP: {previewIps}",
            confirmText: "Xóa thiết bị",
            cancelText: "Hủy",
            tone: AppDialogTone.Danger);
        if (!confirm)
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
        bool showSkeleton = _devices.Count == 0 && _currentViewMode == "table";
        if (showSkeleton)
        {
            skeletonInfraTable?.ScheduleShow(delayMs: 150);
        }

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
            RefreshDepartmentFilterOptions();
            _baselineSnapshot = loaded.Select(CloneDevice).ToList();
            _loadedStorageStamp = await Task.Run(() => _service.GetStorageStamp());
            SafeRefreshDeviceView();
            SafeRefreshDeviceView();
            RefreshReports();
            if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
        }
        finally
        {
            if (showSkeleton)
            {
                skeletonInfraTable?.HideAndReveal(dgInfrastructureDevices);
            }
            _isRefreshing = false;
        }
    }

    private bool FilterDevice(object item)
    {
        if (item is not InventoryDevice device) return false;
        string deviceCidr = string.IsNullOrWhiteSpace(device.NetworkCidr) ? "Chưa gán dải mạng" : device.NetworkCidr.Trim();
        bool networkMatches = string.IsNullOrEmpty(_activeFilterCidr) ||
                              string.Equals(_activeFilterCidr, ALL_NETWORKS_OPTION, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(deviceCidr, _activeFilterCidr, StringComparison.OrdinalIgnoreCase);
        if (!networkMatches) return false;

        bool typeMatches = _activeSelectedType == "Tất cả loại thiết bị" ||
                           string.Equals(device.DeviceType, _activeSelectedType, StringComparison.OrdinalIgnoreCase);
        if (!typeMatches) return false;

        bool departmentMatches = _activeSelectedDepartment == AllDepartmentsOption ||
                                 (_activeSelectedDepartment == UnassignedDepartmentOption
                                     ? string.IsNullOrWhiteSpace(device.Department)
                                     : string.Equals(device.Department?.Trim(), _activeSelectedDepartment, StringComparison.OrdinalIgnoreCase));
        if (!departmentMatches) return false;

        bool statusMatches = _activeSelectedStatus == "Tất cả trạng thái" ||
                             string.Equals(device.CurrentStatus, _activeSelectedStatus, StringComparison.Ordinal);
        if (!statusMatches) return false;

        string query = _activeSearchQuery;
        if (query.Length == 0) return true;

        return Contains(device.IpAddress, query) || Contains(device.NetworkCidr, query) ||
               Contains(device.Hostname, query) || SearchMatchHelper.MatchesMac(device.MacAddress, query) ||
               Contains(device.Manufacturer, query) || Contains(device.DeviceType, query) ||
               Contains(device.CurrentStatus, query) || Contains(device.LastStatusReason, query) ||
               Contains(device.LastProbeMethod, query) || Contains(device.Location, query) ||
               Contains(device.Notes, query) ||
               device.AdditionalIps.Any(extra => Contains(extra, query));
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
        if (_summaryFilterDebounceTimer is null)
        {
            _summaryFilterDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _summaryFilterDebounceTimer.Tick += (_, _) =>
            {
                _summaryFilterDebounceTimer.Stop();
                _networkSummaryView?.Refresh();
                _deviceTypeSummaryView?.Refresh();
            };
        }

        _summaryFilterDebounceTimer.Stop();
        _summaryFilterDebounceTimer.Start();
    }

    private static readonly HashSet<string> LockedInfrastructureColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "ĐỊA CHỈ IP"
    };
    private const string InfrastructureGridKey = "Infrastructure";

    private void RefreshReports()
    {
        if (!IsInitialized) return;

        RefreshDuplicateHostnameCounts();

        int responding = _devices.Count(IsResponding);
        int tcpRefused = _devices.Count(HasRecentTcpRefusal);
        int noResponse = _devices.Count(device => device.CurrentStatus == "Không phản hồi");
        int unverified = _devices.Count(device => device.CurrentStatus is "Chưa xác minh" or "Dữ liệu cũ");
        int networkCount = _devices.Select(device => device.NetworkCidr?.Trim())
            .Where(cidr => !string.IsNullOrWhiteSpace(cidr))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        MotionHelper.TweenIntText(txtTotalDevices, _devices.Count);
        MotionHelper.TweenIntText(txtRespondingDevices, responding);
        MotionHelper.TweenIntText(txtTcpRefusedDevices, tcpRefused);
        MotionHelper.TweenIntText(txtNoResponseDevices, noResponse);
        MotionHelper.TweenIntText(txtUnverifiedDevices, unverified);
        MotionHelper.TweenIntText(txtNetworkCount, networkCount);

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
        txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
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
                lblCheckIpAllocationResult.Text = $"✓ RẢNH (AVAILABLE) (trước đó: {hostInfo} · {existing.DeviceType}) — có thể cấp phát lại cho thiết bị khác.";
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

            pnlAddDevice.BringIntoView();
            txtNewHostname.Focus();
            ToastHost.Show("Cấp phát IP " + ip, "Nhập tên thiết bị / vị trí rồi nhấn Thêm để chuyển trạng thái sang Đang sử dụng.", ToastKind.Info);
        }
    }

    private async void BtnReserveSelectedFreeIps_Click(object sender, RoutedEventArgs e)
    {
        List<string> selectedIps = lstFreeIps.SelectedItems.OfType<string>().ToList();
        if (selectedIps.Count == 0)
        {
            ToastHost.Show("Chưa chọn IP nào", "Giữ Ctrl hoặc Shift để chọn nhiều IP trống trong danh sách rồi bấm Cấp phát.", ToastKind.Warning);
            return;
        }

        if (selectedIps.Count == 1 && string.IsNullOrWhiteSpace(txtFreeIpBatchPrefix.Text))
        {
            PopupTransitionAnimation.Close(FreeIpPopup);
            pnlAddDevice.Visibility = Visibility.Visible;
            txtNewIp.Text = selectedIps[0];
            if (IsValidIpv4Cidr(txtFreeIpCidr.Text))
            {
                txtNewNetworkCidr.Text = NormalizeIpv4Cidr(txtFreeIpCidr.Text.Trim());
            }

            pnlAddDevice.BringIntoView();
            txtNewHostname.Focus();
            return;
        }

        string cidr = IsValidIpv4Cidr(txtFreeIpCidr.Text) ? NormalizeIpv4Cidr(txtFreeIpCidr.Text.Trim()) : string.Empty;
        string prefix = txtFreeIpBatchPrefix.Text?.Trim() ?? string.Empty;
        string targetState = (cmbFreeIpBatchState.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Đang sử dụng";

        int allocatedCount = 0;
        for (int i = 0; i < selectedIps.Count; i++)
        {
            string ip = selectedIps[i];
            if (_devices.Any(d => d.IsIpAllocated && d.AllAssignedIps.Any(a => string.Equals(a, ip, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }

            string assignedHostname = prefix.Length > 0 ? $"{prefix}{i + 1:00}" : "—";
            InventoryDevice? reclaimedPrimary = _devices.FirstOrDefault(d =>
                !d.IsIpAllocated &&
                string.Equals(d.IpAddress, ip, StringComparison.OrdinalIgnoreCase));

            foreach (InventoryDevice reclaimedExtra in _devices.Where(d => !d.IsIpAllocated).ToList())
            {
                reclaimedExtra.AdditionalIps.RemoveAll(extra => string.Equals(extra, ip, StringComparison.OrdinalIgnoreCase));
            }

            if (reclaimedPrimary is not null)
            {
                if (assignedHostname != "—")
                {
                    reclaimedPrimary.Hostname = assignedHostname;
                }

                if (cidr.Length > 0)
                {
                    reclaimedPrimary.NetworkCidr = cidr;
                }

                reclaimedPrimary.AllocationState = targetState;
                reclaimedPrimary.LastStatusReason = $"IP được cấp phát hàng loạt ({targetState}).";
            }
            else
            {
                _devices.Add(new InventoryDevice
                {
                    IpAddress = ip,
                    Hostname = assignedHostname,
                    DeviceType = DeviceTypeService.ActiveUnclassifiedLabel,
                    DeviceTypeId = DeviceTypeService.UnclassifiedId,
                    NetworkCidr = cidr,
                    AllocationState = targetState,
                    Status = "Chưa xác minh",
                    LastProbeMethod = "Chưa kiểm tra",
                    LastStatusReason = $"IP được cấp phát hàng loạt ({targetState}).",
                    LastProbeSummary = "Chưa kiểm tra",
                    MacAddress = "—",
                    Manufacturer = "—",
                    OpenTcpPorts = "Not scanned",
                    FirstSeen = DateTime.Now,
                    LastSeen = DateTime.MinValue
                });
            }

            allocatedCount++;
        }

        SafeRefreshDeviceView();
        RefreshReports();
        if (cidr.Length > 0)
        {
            AnalyzeFreeIpsForCidr(cidr);
        }

        await SaveAsync(showMessage: false);
        ToastHost.Show(
            "Đã cấp phát IP hàng loạt",
            $"Đã cấp phát {allocatedCount:N0} IP ở trạng thái '{targetState}'.",
            ToastKind.Success);
    }

    private static uint IpToUint(string ip)
    {
        byte[] bytes = IPAddress.Parse(ip).GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static string UintToIp(uint value) =>
        $"{(value >> 24) & 0xFF}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";

    private void UpdateFilterSnapshot()
    {
        _activeSearchQuery = txtSearch?.Text?.Trim() ?? string.Empty;
        _activeSelectedType = cmbTypeFilter?.SelectedItem as string ?? "Tất cả loại thiết bị";
        _activeSelectedDepartment = cmbDepartmentFilter?.SelectedItem as string ?? AllDepartmentsOption;
        _activeSelectedStatus = cmbStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";
        _activeFilterCidr = _selectedNetworkCidr;
    }

    private void RefreshDepartmentFilterOptions()
    {
        if (cmbDepartmentFilter is null) return;
        string current = cmbDepartmentFilter.SelectedItem as string ?? AllDepartmentsOption;
        var departments = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dept in _departmentService.Load())
        {
            if (!string.IsNullOrWhiteSpace(dept)) departments.Add(dept.Trim());
        }
        foreach (InventoryDevice dev in _devices)
        {
            if (!string.IsNullOrWhiteSpace(dev.Department)) departments.Add(dev.Department.Trim());
        }

        var options = new List<string> { AllDepartmentsOption, UnassignedDepartmentOption };
        options.AddRange(departments);

        cmbDepartmentFilter.ItemsSource = options;
        cmbDepartmentFilter.SelectedItem = options.FirstOrDefault(o => string.Equals(o, current, StringComparison.OrdinalIgnoreCase))
                                           ?? AllDepartmentsOption;
    }

    private int GetVisibleDeviceCount() =>
        _deviceView is ListCollectionView lcv
            ? lcv.Count
            : _deviceView.Cast<object>().Count();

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

        UpdateFilterSnapshot();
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
            txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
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
        if (mode is "2d" or "iso") mode = "table";
        _currentViewMode = mode;
        bool table = mode == "table";
        bool diagram = mode == "diagram";
        bool mode3d = mode == "3d";
        dgInfrastructureDevices.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        if (btnToggleColumns is not null)
            btnToggleColumns.Visibility = table ? Visibility.Visible : Visibility.Collapsed;
        lstTopologyVirtualized.Visibility = Visibility.Collapsed;
        diagramEditorPanel.Visibility = diagram ? Visibility.Visible : Visibility.Collapsed;
        topology3dPanel.Visibility = mode3d ? Visibility.Visible : Visibility.Collapsed;

        static void ApplySegmentedState(Button btn, bool active)
        {
            if (active)
            {
                btn.SetResourceReference(Control.BackgroundProperty, "ThemeAccentSoftBrush");
                btn.SetResourceReference(Control.ForegroundProperty, "ThemeAccentBrush");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.SetResourceReference(Control.ForegroundProperty, "ThemeTextSecondaryBrush");
            }
        }

        ApplySegmentedState(btnViewTable, table);
        ApplySegmentedState(btnView2D, mode == "2d");
        ApplySegmentedState(btnViewIso, mode == "iso");
        ApplySegmentedState(btnViewDiagram, diagram);
        btnView3D.SetResourceReference(Control.BackgroundProperty, mode3d ? "ThemeAccentSoftBrush" : "ThemeSecondaryBtnBgBrush");
        btnView3D.SetResourceReference(Control.ForegroundProperty, mode3d ? "ThemeAccentBrush" : "ThemeTextPrimaryBrush");

        if (mode is "2d" or "iso")
        {
            RefreshFilteredTopology();
        }
        else if (diagram)
        {
            RenderInteractiveDiagram();
        }
        else if (mode3d)
        {
            _ = EnsureAndPushTopology3DAsync();
        }
    }

    private async Task EnsureAndPushTopology3DAsync()
    {
        try
        {
            if (!_topology3dInitialized)
            {
                string userDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NetworkTools",
                    "WebView2");
                Directory.CreateDirectory(userDataFolder);
                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, userDataFolder);
                await topology3dWebView.EnsureCoreWebView2Async(env);

                string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Topology3D");
                topology3dWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "topology3d.local",
                    assetsDir,
                    Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);

                topology3dWebView.CoreWebView2.WebMessageReceived += Topology3dWebView_WebMessageReceived;
                _spaceConfig = await Task.Run(() => _spaceConfigService.Load());
                topology3dWebView.Source = new Uri("https://topology3d.local/topology3d.html");
                _topology3dInitialized = true;
                return;
            }

            if (_topology3dPageReady)
            {
                await PushTopology3DDataAsync();
            }
        }
        catch (Exception ex)
        {
            topology3dWebView.Visibility = Visibility.Collapsed;
            lblTopology3dFallback.Visibility = Visibility.Visible;
            lblTopology3dFallback.Text =
                "Không thể khởi tạo chế độ Sơ đồ 3D (WebView2 Runtime chưa sẵn sàng trên máy này).\n" +
                $"Chi tiết: {ex.Message}";
        }
    }

    private async void Topology3dWebView_WebMessageReceived(
        object? sender,
        Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Topology3DWindow.IsTrustedTopologySource(e.Source))
        {
            return;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
            string? msgType = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (msgType == "ready")
            {
                _topology3dPageReady = true;
                await PushTopology3DDataAsync();
            }
            else if (msgType == "saveSpaceConfig" && doc.RootElement.TryGetProperty("spaceConfig", out var cfgProp))
            {
                Topology3DSpaceConfig? updated = System.Text.Json.JsonSerializer.Deserialize<Topology3DSpaceConfig>(
                    cfgProp.GetRawText(),
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (updated is not null && updated.Buildings.Count > 0)
                {
                    updated.Elements ??= new List<Topology3DElement>();
                    updated.DevicePositions ??= new List<Topology3DDevicePosition>();
                    _spaceConfig = updated;
                    await Task.Run(() => _spaceConfigService.Save(_spaceConfig));
                    ToastHost.Show("Đã lưu cấu trúc 3D", $"{_spaceConfig.Buildings.Count} khu vực đã được lưu.", ToastKind.Success);
                }
            }
            else if (msgType == "save3DLayout")
            {
                var jsonOpts = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                if (doc.RootElement.TryGetProperty("elements", out var elProp))
                {
                    _spaceConfig.Elements = System.Text.Json.JsonSerializer.Deserialize<List<Topology3DElement>>(elProp.GetRawText(), jsonOpts) ?? new();
                }

                if (doc.RootElement.TryGetProperty("devicePositions", out var posProp))
                {
                    _spaceConfig.DevicePositions = System.Text.Json.JsonSerializer.Deserialize<List<Topology3DDevicePosition>>(posProp.GetRawText(), jsonOpts) ?? new();
                }

                await Task.Run(() => _spaceConfigService.Save(_spaceConfig));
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

    private async Task PushTopology3DDataAsync()
    {
        if (!_topology3dPageReady || topology3dWebView.CoreWebView2 is null)
        {
            return;
        }

        var devices = _devices
            .Where(d => d.IsManagedDevice || !string.IsNullOrWhiteSpace(d.Location))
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

        var links = _diagramState.Links.Select(l => new
        {
            fromDeviceId = l.FromDeviceId.ToString(),
            toDeviceId = l.ToDeviceId.ToString(),
            fromPort = l.FromPort,
            toPort = l.ToPort,
            linkType = l.LinkType
        }).ToList();

        var spaceConfig = new
        {
            buildings = _spaceConfig.Buildings.Select(b => new { name = b.Name, floorCount = b.FloorCount }).ToList(),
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
                z2 = e.Z2
            }).ToList(),
            devicePositions = (_spaceConfig.DevicePositions ?? new List<Topology3DDevicePosition>()).Select(p => new
            {
                deviceId = p.DeviceId.ToString(),
                buildingName = p.BuildingName,
                floorNumber = p.FloorNumber,
                x = p.X,
                z = p.Z
            }).ToList()
        };

        string json = System.Text.Json.JsonSerializer.Serialize(new { devices, links, spaceConfig });
        await topology3dWebView.ExecuteScriptAsync($"window.updateTopology3D({json});");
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
        List<InventoryDevice> visibleDevices = _deviceView.OfType<InventoryDevice>().Take(120).ToList();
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

        Guid? directLinkSourceId = null;
        var defaultBorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
        var activeLinkBorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));

        foreach (InventoryDevice dev in visibleDevices)
        {
            Point pos = nodePosMap[dev.DeviceId];
            var card = new Border
            {
                Width = cardW,
                Height = cardH,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)),
                BorderBrush = defaultBorderBrush,
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10, 7, 10, 7),
                Cursor = Cursors.SizeAll,
                Tag = dev.DeviceId
            };
            nodeElements[dev.DeviceId] = card;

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
                bool directLink = chkDirectLinkMode?.IsChecked == true ||
                                  (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                if (directLink)
                {
                    if (directLinkSourceId is null)
                    {
                        directLinkSourceId = dev.DeviceId;
                        card.BorderBrush = activeLinkBorderBrush;
                        card.BorderThickness = new Thickness(2);
                        ToastHost.Show("Chọn thiết bị đích", $"Nguồn: {dev.IpAddress}. Bấm tiếp vào thiết bị đích để nối dây.", ToastKind.Info);
                    }
                    else if (directLinkSourceId.Value == dev.DeviceId)
                    {
                        card.BorderBrush = defaultBorderBrush;
                        card.BorderThickness = new Thickness(1.2);
                        directLinkSourceId = null;
                    }
                    else
                    {
                        Guid srcId = directLinkSourceId.Value;
                        if (nodeElements.TryGetValue(srcId, out Border? srcCard))
                        {
                            srcCard.BorderBrush = defaultBorderBrush;
                            srcCard.BorderThickness = new Thickness(1.2);
                        }

                        directLinkSourceId = null;
                        string linkType = (cmbLinkType.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Ethernet";
                        bool exists = _diagramState.Links.Any(l =>
                            (l.FromDeviceId == srcId && l.ToDeviceId == dev.DeviceId) ||
                            (l.FromDeviceId == dev.DeviceId && l.ToDeviceId == srcId));
                        if (!exists)
                        {
                            _diagramState.Links.Add(new DiagramLink
                            {
                                FromDeviceId = srcId,
                                ToDeviceId = dev.DeviceId,
                                FromPort = txtLinkFromPort.Text.Trim(),
                                ToPort = txtLinkToPort.Text.Trim(),
                                LinkType = linkType
                            });
                            RedrawLinks();
                            _diagramLayoutService.Save(_diagramState);
                            ToastHost.Show("Đã nối dây", $"Đã tạo liên kết {linkType} tới {dev.IpAddress}.", ToastKind.Success);
                        }
                    }

                    args.Handled = true;
                    return;
                }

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

    private void BtnDiagramZoomOut_Click(object sender, RoutedEventArgs e) => SetDiagramZoom(diagramZoomTransform.ScaleX - 0.15);
    private void BtnDiagramZoomReset_Click(object sender, RoutedEventArgs e) => SetDiagramZoom(1.0);
    private void BtnDiagramZoomIn_Click(object sender, RoutedEventArgs e) => SetDiagramZoom(diagramZoomTransform.ScaleX + 0.15);

    private void BtnDiagramZoomFit_Click(object sender, RoutedEventArgs e)
    {
        if (diagramScrollViewer is null || diagramCanvas is null) return;
        double viewW = diagramScrollViewer.ActualWidth;
        double viewH = diagramScrollViewer.ActualHeight;
        if (viewW <= 40 || viewH <= 40) return;

        double maxX = 0;
        double maxY = 0;
        foreach (UIElement child in diagramCanvas.Children)
        {
            if (child is FrameworkElement fe)
            {
                double x = Canvas.GetLeft(fe);
                double y = Canvas.GetTop(fe);
                if (!double.IsNaN(x) && !double.IsNaN(y))
                {
                    maxX = Math.Max(maxX, x + Math.Max(fe.ActualWidth, 160));
                    maxY = Math.Max(maxY, y + Math.Max(fe.ActualHeight, 80));
                }
            }
        }

        double contentW = maxX > 100 ? maxX + 40 : diagramCanvas.Width;
        double contentH = maxY > 100 ? maxY + 40 : diagramCanvas.Height;
        double fitScale = Math.Min(viewW / contentW, viewH / contentH);
        SetDiagramZoom(Math.Clamp(fitScale, 0.35, 1.25));
        diagramScrollViewer.ScrollToHome();
    }

    private void SetDiagramZoom(double scale)
    {
        double clamped = Math.Clamp(scale, 0.45, 2.0);
        diagramZoomTransform.ScaleX = clamped;
        diagramZoomTransform.ScaleY = clamped;
        if (btnDiagramZoomReset is not null)
        {
            btnDiagramZoomReset.Content = $"{Math.Round(clamped * 100):0}%";
        }
    }

    private void BtnExportDiagramPng_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Xuất sơ đồ kết nối ra ảnh PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"NetworkTools_Diagram_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            int width = Math.Max(800, (int)Math.Ceiling(diagramCanvas.ActualWidth > 0 ? diagramCanvas.ActualWidth : diagramCanvas.Width));
            int height = Math.Max(600, (int)Math.Ceiling(diagramCanvas.ActualHeight > 0 ? diagramCanvas.ActualHeight : diagramCanvas.Height));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(new VisualBrush(diagramCanvas), null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);

            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using FileStream fs = File.Create(dialog.FileName);
            encoder.Save(fs);
            ToastHost.Show("Đã xuất sơ đồ PNG", Path.GetFileName(dialog.FileName), ToastKind.Success);
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi xuất PNG", "Không thể xuất ảnh PNG.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void BtnAutoArrangeDiagram_Click(object sender, RoutedEventArgs e)
    {
        List<InventoryDevice> visible = _deviceView.OfType<InventoryDevice>().Take(120).ToList();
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
        List<InventoryDevice> baseline = _baselineSnapshot.Select(CloneDevice).ToList();
        List<DeviceAuditLogEntry> auditEntries = DeviceAuditLogService.DiffDevices(baseline, snapshot, "ManualEdit");
        try
        {
            (string stamp, List<InventoryDevice> merged) = await Task.Run(() =>
            {
                List<InventoryDevice> saved = _service.SaveMerged(baseline, snapshot);
                if (auditEntries.Count > 0)
                {
                    _auditLogService.AppendEntries(auditEntries);
                }

                return (_service.GetStorageStamp(), saved);
            });
            _loadedStorageStamp = stamp;
            _baselineSnapshot = merged.Select(CloneDevice).ToList();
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
            AppDialog.ShowBlocking(this, "Lỗi lưu dữ liệu", "Không thể lưu danh mục thiết bị.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private static InventoryDevice CloneDevice(InventoryDevice device) => device.Clone();

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.Fade(dgInfrastructureDevices, 0.55, TimeSpan.FromMilliseconds(100));
        await RefreshFromStorageAsync(forceReload: true);
        MotionHelper.Fade(dgInfrastructureDevices, 1.0, TimeSpan.FromMilliseconds(200));
    }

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

    private async void BtnView3D_Click(object sender, RoutedEventArgs e)
    {
        if (_devices.Count == 0)
        {
            await RefreshFromStorageAsync(forceReload: true);
        }

        _spaceConfig = await Task.Run(() => _spaceConfigService.Load());
        if (_topology3DWindow is { IsVisible: true })
        {
            if (_topology3DWindow.WindowState == WindowState.Minimized)
            {
                _topology3DWindow.WindowState = WindowState.Normal;
            }

            _topology3DWindow.UpdateData(_devices, _diagramState.Links, _spaceConfig);
            _topology3DWindow.Activate();
            return;
        }

        var win = new Topology3DWindow
        {
            Owner = Window.GetWindow(this)
        };
        win.UpdateData(_devices, _diagramState.Links, _spaceConfig);
        win.OpenInDeviceProfileRequested += dev =>
        {
            Dispatcher.BeginInvoke(new Action(() => OpenInDeviceProfileRequested?.Invoke(dev)));
        };
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_topology3DWindow, win))
            {
                _topology3DWindow = null;
            }
        };
        _topology3DWindow = win;
        win.Show();
    }
    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDebounceTimer is null)
        {
            ApplySearchFilterNow();
            return;
        }

        _searchDebounceTimer.Stop();
        if (string.IsNullOrEmpty(txtSearch?.Text))
        {
            ApplySearchFilterNow();
            return;
        }

        _searchDebounceTimer.Start();
    }

    private void TxtSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _searchDebounceTimer?.Stop();
            ApplySearchFilterNow();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && !string.IsNullOrEmpty(txtSearch.Text))
        {
            _searchDebounceTimer?.Stop();
            txtSearch.Clear();
            ApplySearchFilterNow();
            e.Handled = true;
        }
    }

    private void ApplySearchFilterNow()
    {
        if (_deviceView is IEditableCollectionView editable && (editable.IsEditingItem || editable.IsAddingNew))
        {
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        }

        SafeRefreshDeviceView();
        SyncExpandedRowDetails();
        txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
        if (lstTopologyVirtualized.Visibility == Visibility.Visible) RefreshFilteredTopology();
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

    private bool ShouldAutoExpandForSearch(InventoryDevice device)
    {
        string query = _activeSearchQuery;
        if (query.Length == 0 || !device.HasAdditionalIps)
        {
            return false;
        }

        return Contains(device.Hostname, query) ||
               Contains(device.AssetTag, query) ||
               Contains(device.Owner, query) ||
               device.SecondaryIps.Any(extra => Contains(extra, query));
    }

    private Visibility GetRowDetailsVisibility(InventoryDevice device) =>
        device.HasAdditionalIps && (ShouldAutoExpandForSearch(device) || _expandedMultiIpDeviceIds.Contains(device.DeviceId))
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void SyncExpandedRowDetails()
    {
        if (dgInfrastructureDevices is null)
        {
            return;
        }

        foreach (object item in dgInfrastructureDevices.Items)
        {
            if (item is InventoryDevice device &&
                dgInfrastructureDevices.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row)
            {
                row.DetailsVisibility = GetRowDetailsVisibility(device);
            }
        }
    }

    private void DgInfrastructureDevices_LoadingRow(object sender, DataGridRowEventArgs e)
    {
        e.Row.DetailsVisibility = e.Row.Item is InventoryDevice device
            ? GetRowDetailsVisibility(device)
            : Visibility.Collapsed;
    }

    private void BtnToggleAdditionalIps_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement element || element.DataContext is not InventoryDevice device || !device.HasAdditionalIps)
        {
            return;
        }

        if (!_expandedMultiIpDeviceIds.Add(device.DeviceId))
        {
            _expandedMultiIpDeviceIds.Remove(device.DeviceId);
        }

        if (dgInfrastructureDevices.ItemContainerGenerator.ContainerFromItem(device) is DataGridRow row)
        {
            row.DetailsVisibility = _expandedMultiIpDeviceIds.Contains(device.DeviceId)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void BtnCopySecondaryIp_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { Tag: string ip } || string.IsNullOrWhiteSpace(ip))
        {
            return;
        }

        try
        {
            Clipboard.SetText(ip.Trim());
            ToastHost.Show("Đã sao chép IP phụ", ip.Trim(), ToastKind.Info);
        }
        catch (Exception ex)
        {
            ToastHost.Show("Không thể sao chép IP", ex.Message, ToastKind.Error);
        }
    }

    private async void BtnPingSecondaryIp_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button button || button.Tag is not string ip || string.IsNullOrWhiteSpace(ip))
        {
            return;
        }

        string targetIp = ip.Trim();
        button.IsEnabled = false;
        try
        {
            IReadOnlyList<HostScanResult> results = await _selectedIpPingService.PingSelectedAsync(
                new[] { targetIp },
                timeoutMs: 1000,
                maxConcurrency: 1,
                CancellationToken.None);

            HostScanResult? result = results.FirstOrDefault();
            if (result is null)
            {
                ToastHost.Show($"Ping {targetIp}", "Không nhận được kết quả kiểm tra.", ToastKind.Warning);
                return;
            }

            if (result.IsAlive)
            {
                string rtt = result.RoundtripTimeMs.HasValue ? $"{result.RoundtripTimeMs.Value} ms" : "OK";
                ToastHost.Show($"Ping {targetIp}: Phản hồi", $"Trạng thái: {result.Status} ({rtt})", ToastKind.Success);
            }
            else
            {
                string detail = string.IsNullOrWhiteSpace(result.Details) ? result.Status : $"{result.Status} · {result.Details}";
                ToastHost.Show($"Ping {targetIp}: Không phản hồi", detail, ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            ToastHost.Show($"Lỗi Ping {targetIp}", ex.Message, ToastKind.Error);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void BtnInfraKpi_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        if (tag == "NETWORK_PICKER")
        {
            BtnNetworkPopup_Click(btnNetworkPopup, e);
            return;
        }
        cmbStatusFilter.SelectedItem = tag;
    }

    private void CmbStatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_deviceView is null) return;
        if (_deviceView is IEditableCollectionView editable && (editable.IsEditingItem || editable.IsAddingNew))
        {
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
            dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        }

        SafeRefreshDeviceView();
        txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
        if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }

    private void DgInfrastructureDevices_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateSelectedPingControls();

    private void BtnMoreActions_Click(object sender, RoutedEventArgs e)
    {
        if (MoreActionsPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(MoreActionsPopup);
            return;
        }

        if (Environment.TickCount64 - _lastMoreActionsPopupClosedTick < 220)
        {
            return;
        }

        PopupTransitionAnimation.Open(MoreActionsPopup);
    }

    private void MoreActionImportCsv_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(MoreActionsPopup);
        BtnImportCsv_Click(sender, e);
    }

    private void MoreActionExport_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(MoreActionsPopup);
        BtnExport_Click(sender, e);
    }

    private void MoreActionAuditLog_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(MoreActionsPopup);
        BtnOpenGlobalAuditLog_Click(sender, e);
    }

    private void BtnClearSelection_Click(object sender, RoutedEventArgs e)
    {
        dgInfrastructureDevices?.UnselectAll();
    }

    private void UpdateSelectedPingControls()
    {
        if (txtSelectedDeviceCount is null || btnPingSelectedDevices is null) return;
        int selectedCount = dgInfrastructureDevices?.SelectedItems.Count ?? 0;
        bool busy = _selectedPingCancellationTokenSource is not null;
        txtSelectedDeviceCount.Text = $"Đã chọn {selectedCount:N0} IP";
        btnPingSelectedDevices.IsEnabled = selectedCount > 0 && !busy;
        btnStopSelectedDevicePing.IsEnabled = busy;

        if (pnlBatchSelectionBar is not null)
        {
            bool shouldShow = selectedCount > 0 || busy;
            if (shouldShow && pnlBatchSelectionBar.Visibility != Visibility.Visible)
            {
                pnlBatchSelectionBar.Visibility = Visibility.Visible;
                MotionHelper.SlideFadeIn(pnlBatchSelectionBar, offsetX: 0, offsetY: -6, fromOpacity: 0, duration: TimeSpan.FromMilliseconds(160));
            }
            else if (!shouldShow && pnlBatchSelectionBar.Visibility == Visibility.Visible)
            {
                pnlBatchSelectionBar.Visibility = Visibility.Collapsed;
            }
        }
    }

    private static bool IsValidIpv4(string? ip) =>
        !string.IsNullOrWhiteSpace(ip) &&
        IPAddress.TryParse(ip.Trim(), out IPAddress? parsed) &&
        parsed.AddressFamily == AddressFamily.InterNetwork;

    private async void BtnPingSelectedDevices_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is not null) return;
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices.CommitEdit(DataGridEditingUnit.Row, true);
        InventoryDevice[] selectedDevices = dgInfrastructureDevices.SelectedItems.OfType<InventoryDevice>().ToArray();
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
            await AppDialog.WarningAsync(this,
                "Nhóm IP quá lớn",
                $"Một nhóm Ping tối đa {SelectedIpPingService.MAX_SELECTED_IPS:N0} địa chỉ IP.");
            return;
        }

        if (selectedIps.Length > 128 && !await AppDialog.ConfirmAsync(this,
                "Xác nhận Ping theo nhóm",
                $"Bạn đang chọn {selectedIps.Length:N0} IP. Chỉ các IP được chọn sẽ được Ping lại, không quét cả dải mạng. Tiếp tục?",
                confirmText: "Ping nhóm",
                cancelText: "Hủy",
                tone: AppDialogTone.Question))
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
            await AppDialog.InfoAsync(this,
                wasCanceled ? "Đã dừng Ping nhóm" : "Ping theo nhóm hoàn tất",
                $"{(wasCanceled ? "Đã dừng Ping nhóm" : "Đã kiểm tra lại nhóm IP")}: " +
                $"{results.Count:N0}/{selectedIps.Length:N0} IP.\n" +
                $"Có phản hồi ICMP: {results.Count(result => result.IsAlive):N0}.\n" +
                "IP không phản hồi chưa đủ căn cứ kết luận thiết bị đã tắt.");
        }
        catch (Exception ex)
        {
            await AppDialog.ErrorAsync(this, "Không thể Ping nhóm IP", ex.Message, ex.ToString());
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
        if (txtVisibleCount is not null) txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
        if (lstTopologyVirtualized?.Visibility == Visibility.Visible) RefreshFilteredTopology();
    }

    private void CmbDepartmentFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_deviceView is null) return;
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Cell, true);
        dgInfrastructureDevices?.CommitEdit(DataGridEditingUnit.Row, true);
        SafeRefreshDeviceView();
        if (txtVisibleCount is not null) txtVisibleCount.Text = $"{GetVisibleDeviceCount():N0} thiết bị";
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
                AppDialog.ShowBlocking(this, "CIDR không hợp lệ", "Dải mạng phải có dạng IPv4/CIDR hợp lệ, ví dụ 192.168.110.0/24.", AppDialogTone.Warning, "Đã hiểu");
                return;
            }

            if (e.Row.Item is InventoryDevice editedDevice && cidr.Length > 0)
            {
                string normalizedCidr = NormalizeIpv4Cidr(cidr);
                Dispatcher.BeginInvoke(new Action(() => editedDevice.NetworkCidr = normalizedCidr), DispatcherPriority.Background);
            }
        }

        Dispatcher.BeginInvoke(new Action(async () =>
        {
            RefreshReports();
            await SaveAsync(showMessage: false);
        }), DispatcherPriority.Background);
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
            await AppDialog.WarningAsync(this, "Dữ liệu không hợp lệ", "Địa chỉ IPv4 không hợp lệ.");
            txtNewIp.Focus();
            return;
        }

        string normalizedIp = parsedIp.ToString();
        InventoryDevice? allocatedOwner = _devices.FirstOrDefault(device =>
            device.IsIpAllocated &&
            device.AllAssignedIps.Any(assigned => string.Equals(assigned, normalizedIp, StringComparison.OrdinalIgnoreCase)));
        if (allocatedOwner is not null)
        {
            await AppDialog.InfoAsync(
                this,
                "IP đã được cấp phát",
                $"IP {normalizedIp} hiện đang được cấp phát cho \"{allocatedOwner.Hostname}\" ({allocatedOwner.AllocationState}). Hãy chuyển sang Rảnh (Available) hoặc chọn bản ghi hiện có để cập nhật.");
            return;
        }

        string cidr = txtNewNetworkCidr.Text.Trim();
        if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
        {
            await AppDialog.WarningAsync(this, "CIDR không hợp lệ", "Dải mạng phải có dạng IPv4/CIDR hợp lệ, ví dụ 192.168.110.0/24.");
            txtNewNetworkCidr.Focus();
            return;
        }
        if (cidr.Length > 0) cidr = NormalizeIpv4Cidr(cidr);

        string newHostname = string.IsNullOrWhiteSpace(txtNewHostname.Text) ? "—" : txtNewHostname.Text.Trim();
        string newType = cmbNewDeviceType.SelectedItem as string ?? DeviceTypeService.ActiveUnclassifiedLabel;
        string? newTypeId = DeviceTypeService.ResolveTypeId(_deviceTypeService.LoadDefinitions(), newType);
        string newLocation = txtNewLocation.Text.Trim();

        // Nếu IP này trước đó nằm trên bản ghi "Rảnh (Available)", cấp phát lại thay vì báo trùng.
        InventoryDevice? reclaimedPrimary = _devices.FirstOrDefault(device =>
            !device.IsIpAllocated &&
            string.Equals(device.IpAddress, normalizedIp, StringComparison.OrdinalIgnoreCase));

        foreach (InventoryDevice reclaimedExtra in _devices.Where(d => !d.IsIpAllocated).ToList())
        {
            reclaimedExtra.AdditionalIps.RemoveAll(extra => string.Equals(extra, normalizedIp, StringComparison.OrdinalIgnoreCase));
        }

        if (reclaimedPrimary is not null)
        {
            reclaimedPrimary.Hostname = newHostname;
            reclaimedPrimary.DeviceType = newType;
            reclaimedPrimary.DeviceTypeId = newTypeId;
            reclaimedPrimary.NetworkCidr = cidr;
            reclaimedPrimary.Location = newLocation;
            reclaimedPrimary.AllocationState = "Đang sử dụng";
            reclaimedPrimary.Status = "Chưa xác minh";
            reclaimedPrimary.LastProbeMethod = "Chưa kiểm tra";
            reclaimedPrimary.LastStatusReason = "IP Rảnh (Available) được cấp phát lại thủ công.";
            reclaimedPrimary.LastProbeSummary = "Chưa kiểm tra";
            reclaimedPrimary.FirstSeen = DateTime.Now;
        }
        else
        {
            _devices.Add(new InventoryDevice
            {
                IpAddress = normalizedIp,
                Hostname = newHostname,
                DeviceType = newType,
                DeviceTypeId = newTypeId,
                NetworkCidr = cidr,
                Location = newLocation,
                AllocationState = "Đang sử dụng",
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
        }

        SafeRefreshDeviceView();
        RefreshReports();
        txtNewIp.Clear(); txtNewHostname.Clear(); txtNewNetworkCidr.Clear(); txtNewLocation.Clear();
        cmbNewDeviceType.SelectedItem = DeviceTypeService.ActiveUnclassifiedLabel;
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
        HashSet<string> visibleHeaders = DataGridColumnManager.GetVisibleHeaders(dgInfrastructureDevices);
        var columns = new (string Key, string Label, string? GridHeader, bool IsExtra, Func<InventoryDevice, string?> Getter)[]
        {
            ("IP", "IP (Chính)", "ĐỊA CHỈ IP", false, d => d.IpAddress),
            ("AdditionalIps", "IP phụ (AdditionalIps)", null, true, d => string.Join("; ", d.SecondaryIps)),
            ("NetworkCidr", "Dải mạng", "DẢI MẠNG", false, d => d.NetworkCidr),
            ("Hostname", "Hostname", "HOSTNAME", false, d => d.Hostname),
            ("AssetTag", "Mã tài sản", null, true, d => d.AssetTag),
            ("Owner", "Người phụ trách", null, true, d => d.Owner),
            ("Department", "Bộ phận / Phòng ban", null, true, d => d.Department),
            ("AllocationState", "Trạng thái IP", "TRẠNG THÁI IP", false, d => d.AllocationState),
            ("DeviceType", "Loại thiết bị", "LOẠI THIẾT BỊ", false, d => d.DeviceType),
            ("Manufacturer", "Hãng", "HÃNG", false, d => d.Manufacturer),
            ("MAC", "MAC Address", "MAC ADDRESS", false, d => d.MacAddress),
            ("CurrentStatus", "Trạng thái phản hồi", "TRẠNG THÁI", false, d => d.CurrentStatus),
            ("BindingAlert", "Cảnh báo IP-MAC", "CẢNH BÁO IP-MAC", false, d => d.BindingAlert),
            ("StatusReason", "Lý do / Bằng chứng", "LÝ DO / BẰNG CHỨNG", false, d => d.StatusReasonDisplay),
            ("ProbeMethod", "Phương pháp kiểm tra", "PHƯƠNG PHÁP", false, d => d.LastProbeMethod),
            ("LastProbeAt", "Kiểm tra gần nhất", "KIỂM TRA GẦN NHẤT", false, d => d.LastProbeAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty),
            ("Location", "Vị trí", "VỊ TRÍ", false, d => d.Location),
            ("OpenTcpPorts", "TCP Port mở", "TCP PORT MỞ", false, d => d.OpenTcpPorts),
            ("TcpRefusedPortCount", "Port RST", "PORT RST", false, d => d.TcpRefusedPortCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            ("Notes", "Ghi chú", "GHI CHÚ", false, d => d.Notes)
        };

        var options = columns
            .Select(c => new CsvExportColumnOption(
                c.Key,
                c.Label,
                c.GridHeader,
                c.GridHeader is null || visibleHeaders.Contains(c.GridHeader),
                c.IsExtra))
            .ToList();

        var presets = new List<CsvExportPreset>
        {
            new("Danh sách IP cơ bản", new[] { "IP", "AdditionalIps", "Hostname", "MAC", "AllocationState" }),
            new("Kiểm kê tài sản", new[] { "IP", "AdditionalIps", "Hostname", "AssetTag", "Owner", "Department", "DeviceType", "Location", "Notes" }),
            new("Kỹ thuật / Giám sát", new[] { "IP", "NetworkCidr", "Hostname", "MAC", "CurrentStatus", "BindingAlert", "OpenTcpPorts", "TcpRefusedPortCount", "LastProbeAt", "StatusReason" }),
            new("Tất cả cột", columns.Select(c => c.Key).ToList())
        };

        int filteredCount = GetVisibleDeviceCount();
        var picker = new CsvExportColumnWindow(
            "Xuất báo cáo quản lý hạ tầng (CSV)",
            InfrastructureGridKey,
            options,
            _devices.Count,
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
            ? _deviceView.Cast<InventoryDevice>()
            : _devices;

        var dialog = new SaveFileDialog
        {
            Title = "Xuất báo cáo quản lý hạ tầng",
            Filter = "CSV UTF-8 (*.csv)|*.csv",
            FileName = $"NetworkTools_Infrastructure_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            var rows = new List<string>
            {
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Key)))
            };
            rows.AddRange(sourceDevices.Select(device =>
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Getter(device))))));
            File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, rows), new UTF8Encoding(true));
            string exportedPath = dialog.FileName;
            ToastHost.Show(
                "Xuất báo cáo thành công",
                $"Đã xuất {rows.Count - 1:N0} thiết bị × {activeColumns.Count} cột ra tệp CSV.",
                ToastKind.Success,
                details: $"Đường dẫn tệp:\n{exportedPath}",
                actionText: "Mở thư mục",
                onAction: () => ToastHost.OpenContainingFolder(exportedPath));
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi xuất báo cáo", "Không thể xuất báo cáo.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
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
    public void FocusSearchBox()
    {
        txtSearch?.Focus();
        txtSearch?.SelectAll();
    }

    public void TriggerQuickSave() => BtnSave_Click(this, new RoutedEventArgs());

    public void TriggerOpenDiagram3D() => BtnView3D_Click(this, new RoutedEventArgs());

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
