using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Điều phối giao diện cửa sổ NetworkTools.
/// </summary>
public partial class MainWindow : Window
{
    private const int MAX_RECENT_SCAN_CIDRS = 20;
    private readonly NetworkCalculator _networkCalculator = new();
    private readonly NetworkScanner _networkScanner = new();
    private readonly ObservableCollection<HostScanResult> _scanResults = new();
    private readonly ObservableCollection<string> _recentScanCidrs = new();
    private readonly SelectedIpPingService _selectedIpPingService = new();
    private ListCollectionView _scanResultsView = null!;
    private readonly OuiVendorLookupService _ouiVendorLookupService;
    private readonly DeviceDiscoveryService _deviceDiscoveryService;
    private AppSettings _appSettings = new();
    private TcpPortTesterWindow? _tcpPortTesterWindow;
    private bool _isOuiUpdateInProgress;

    // Chỉ lưu trạng thái overlay để khôi phục khi popup Liquid Glass đóng.
    private Visibility _contextMenuPreviousBackdropVisibility = Visibility.Collapsed;
    private bool _contextMenuBackdropApplied;

    // Chỉ có một phiên quét được phép hoạt động tại một thời điểm.
    private CancellationTokenSource? _scanCancellationTokenSource;
    private CancellationTokenSource? _selectedPingCancellationTokenSource;
    private CheckBox? _scanSelectAllCheckBox;
    private bool _isBulkUpdatingScanSelection;

    // Lưu cấu hình của lượt quét gần nhất để ghi đầy đủ ngữ cảnh vào CSV.
    private string _lastScanCidr = string.Empty;
    private int _lastTimeoutMs;
    private int _lastMaxConcurrency;

    public MainWindow()
    {
        InitializeComponent();
        PopupTransitionAnimation.Configure(RecentCidrPopup);
        PopupTransitionAnimation.Configure(FunctionsPopup);
        PopupTransitionAnimation.Configure(SubnetCalculatorPopup);
        PopupTransitionAnimation.Configure(LiquidContextPopup);
        _scanSelectAllCheckBox = dgScanResults.Columns
            .OfType<DataGridTemplateColumn>()
            .Select(column => column.Header)
            .OfType<CheckBox>()
            .FirstOrDefault();

        _ouiVendorLookupService = new OuiVendorLookupService();
        _deviceDiscoveryService = new DeviceDiscoveryService(_ouiVendorLookupService);
        _appSettings = AppSettingsService.Load();
        foreach (string cidr in _appSettings.RecentScanCidrs)
        {
            _recentScanCidrs.Add(cidr);
        }
        lstRecentCidrs.ItemsSource = _recentScanCidrs;
        UpdateRecentCidrPopupActions();

        _scanResultsView = (ListCollectionView)CollectionViewSource.GetDefaultView(_scanResults);
        _scanResultsView.Filter = FilterScanResult;
        _scanResultsView.SortDescriptions.Add(
            new SortDescription(nameof(HostScanResult.Ipv4SortKey), ListSortDirection.Ascending));
        dgScanResults.ItemsSource = _scanResultsView;
        cboScanStatusFilter.ItemsSource = new[] { "Tất cả trạng thái", "Online", "Timed out", "No reply", "Error" };
        cboScanStatusFilter.SelectedIndex = 0;
        cboScanIpSort.SelectedIndex = 0;
        txtTimeoutMs.Text = _appSettings.DefaultTimeoutMs.ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = _appSettings.DefaultConcurrency.ToString(CultureInfo.InvariantCulture);
        dgScanResults.RowHeight = _appSettings.CompactDataGrid ? 32 : 38;

        btnStartScan.IsEnabled = true;
        btnStopScan.IsEnabled = false;
        btnExportCsv.IsEnabled = false;
        btnStopSelectedPing.IsEnabled = false;
        UpdateScanSelectionActions();
        DiscoveryOptions_Changed(this, new RoutedEventArgs());
        SetActiveNavigation("scan");
    }

    private bool FilterScanResult(object item)
    {
        if (item is not HostScanResult result) return false;
        string query = txtScanResultsFilter?.Text?.Trim() ?? string.Empty;
        string ouiQuery = txtOuiVendorFilter?.Text?.Trim() ?? string.Empty;
        string selectedStatus = cboScanStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";
        if (selectedStatus != "Tất cả trạng thái" &&
            !string.Equals(result.Status, selectedStatus, StringComparison.OrdinalIgnoreCase))
            return false;
        if (ouiQuery.Length > 0 && !ContainsFilterValue(result.Manufacturer, ouiQuery))
            return false;
        if (query.Length == 0) return true;

        return ContainsFilterValue(result.IpAddress, query) ||
               ContainsFilterValue(result.Status, query) ||
               ContainsFilterValue(result.Hostname, query) ||
               ContainsFilterValue(result.MacAddress, query) ||
               ContainsFilterValue(result.Manufacturer, query) ||
               ContainsFilterValue(result.OpenTcpPorts, query) ||
               ContainsFilterValue(result.RoundtripTimeMs?.ToString(CultureInfo.InvariantCulture), query) ||
               ContainsFilterValue(result.TcpResponseTimeMs?.ToString(CultureInfo.InvariantCulture), query) ||
               ContainsFilterValue(result.Details, query);
    }

    private static bool ContainsFilterValue(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void TxtScanResultsFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        _scanResultsView?.Refresh();
        UpdateScanVisibleCount();
        UpdateScanSelectionActions();
    }

    private void ScanStatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _scanResultsView?.Refresh();
        UpdateScanVisibleCount();
        UpdateScanSelectionActions();
    }

    private void ScanIpSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_scanResultsView is null || cboScanIpSort is null) return;

        _scanResultsView.SortDescriptions.Clear();
        _scanResultsView.SortDescriptions.Add(new SortDescription(
            nameof(HostScanResult.Ipv4SortKey),
            cboScanIpSort.SelectedIndex == 1
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending));
        _scanResultsView.Refresh();
        UpdateScanVisibleCount();
        UpdateScanSelectionActions();
    }

    private void TxtScanCidr_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        OpenRecentCidrPopup();
    }

    private void TxtScanCidr_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            OpenRecentCidrPopup();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && RecentCidrPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(RecentCidrPopup);
            e.Handled = true;
        }
    }

    private void BtnToggleRecentCidrPopup_Click(object sender, RoutedEventArgs e)
    {
        if (RecentCidrPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(RecentCidrPopup);
        }
        else
        {
            OpenRecentCidrPopup();
            txtScanCidr.Focus();
        }
    }

    private void OpenRecentCidrPopup()
    {
        if (_recentScanCidrs.Count == 0) return;

        brdRecentCidrPopup.Width = txtScanCidr.ActualWidth + btnRecentCidrPopup.ActualWidth + 4;
        PopupTransitionAnimation.Open(RecentCidrPopup);
    }

    private void BtnSelectRecentCidr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cidr })
        {
            txtScanCidr.Text = cidr;
            txtScanCidr.CaretIndex = txtScanCidr.Text.Length;
        }

        txtScanCidr.Focus();
        PopupTransitionAnimation.Close(RecentCidrPopup);
    }

    private void BtnDeleteRecentCidr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cidr }) return;

        List<string> updatedCidrs = _recentScanCidrs
            .Where(item => !string.Equals(item, cidr, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (SaveRecentScanCidrs(updatedCidrs) && updatedCidrs.Count == 0)
        {
            PopupTransitionAnimation.Close(RecentCidrPopup);
        }

        e.Handled = true;
    }

    private void UpdateRecentCidrPopupActions()
    {
        if (btnRecentCidrPopup is not null)
            btnRecentCidrPopup.IsEnabled = _recentScanCidrs.Count > 0;
    }

    private bool SaveRecentScanCidrs(IEnumerable<string> cidrs)
    {
        AppSettings updatedSettings = _appSettings.Clone();
        updatedSettings.RecentScanCidrs = cidrs
            .Where(cidr => !string.IsNullOrWhiteSpace(cidr))
            .Select(cidr => cidr.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MAX_RECENT_SCAN_CIDRS)
            .ToList();

        try
        {
            AppSettingsService.Save(updatedSettings);
        }
        catch (Exception ex) when (
            ex is IOException ||
            ex is UnauthorizedAccessException ||
            ex is SecurityException ||
            ex is NotSupportedException)
        {
            MessageBox.Show(
                this,
                $"Không thể lưu lịch sử dải mạng. Hãy kiểm tra quyền ghi của tài khoản Windows.\n\nChi tiết: {ex.Message}",
                "Lưu lịch sử thất bại",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }

        _appSettings = updatedSettings;
        _recentScanCidrs.Clear();
        foreach (string cidr in updatedSettings.RecentScanCidrs)
        {
            _recentScanCidrs.Add(cidr);
        }
        UpdateRecentCidrPopupActions();
        return true;
    }

    private void UpdateScanVisibleCount()
    {
        if (lblScanVisibleCount is not null && _scanResultsView is not null)
            lblScanVisibleCount.Text = $"{_scanResultsView.Cast<object>().Count():N0}/{_scanResults.Count:N0} kết quả";
    }

    private void DgScanResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isBulkUpdatingScanSelection)
        {
            UpdateScanSelectionActions();
        }
    }

    private void UpdateScanSelectionActions()
    {
        if (lblScanSelectionCount is null || btnPingSelected is null || dgScanResults is null) return;

        var selectedRows = dgScanResults.SelectedItems.OfType<HostScanResult>().ToArray();
        int selectedCount = selectedRows.Length;
        bool busy = _scanCancellationTokenSource is not null ||
                    _selectedPingCancellationTokenSource is not null || _isOuiUpdateInProgress;

        lblScanSelectionCount.Text = $"Đã chọn {selectedCount:N0} IP";
        btnPingSelected.IsEnabled = selectedCount > 0 && !busy;
        if (btnClearScanSelection is not null)
            btnClearScanSelection.IsEnabled = selectedCount > 0;
        if (btnStopSelectedPing is not null)
            btnStopSelectedPing.IsEnabled = _selectedPingCancellationTokenSource is not null;

        // Checkbox ở header chỉ phản ánh các dòng hiện đang hiển thị theo bộ lọc.
        if (_scanSelectAllCheckBox is not null && _scanResultsView is not null)
        {
            var selectedSet = new HashSet<HostScanResult>(selectedRows);
            int visibleCount = 0;
            int visibleSelectedCount = 0;
            foreach (HostScanResult row in _scanResultsView.Cast<HostScanResult>())
            {
                visibleCount++;
                if (selectedSet.Contains(row)) visibleSelectedCount++;
            }

            _scanSelectAllCheckBox.IsChecked = visibleCount == 0
                ? false
                : visibleSelectedCount == 0
                    ? false
                    : visibleSelectedCount == visibleCount
                        ? true
                        : null;
            _scanSelectAllCheckBox.IsEnabled = visibleCount > 0;
        }
    }

    private void ScanRowSelectionCheckBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not CheckBox checkBox ||
            FindVisualParent<DataGridRow>(checkBox) is not DataGridRow row ||
            row.Item is not HostScanResult)
        {
            return;
        }

        // Toggle IsSelected trên row để checkbox và DataGrid.SelectedItems luôn đồng bộ.
        row.IsSelected = !row.IsSelected;
        checkBox.Focus();
        e.Handled = true;
    }

    private void ScanSelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox || _scanResultsView is null) return;

        HostScanResult[] visibleRows = _scanResultsView.Cast<HostScanResult>().ToArray();
        var selectedSet = new HashSet<HostScanResult>(dgScanResults.SelectedItems.OfType<HostScanResult>());
        bool allVisibleRowsSelected = visibleRows.Length > 0 && visibleRows.All(selectedSet.Contains);
        bool selectVisibleRows = !allVisibleRowsSelected;
        checkBox.IsChecked = selectVisibleRows;

        _isBulkUpdatingScanSelection = true;
        try
        {
            foreach (HostScanResult row in visibleRows)
            {
                if (selectVisibleRows)
                {
                    if (selectedSet.Add(row)) dgScanResults.SelectedItems.Add(row);
                }
                else if (selectedSet.Remove(row))
                {
                    dgScanResults.SelectedItems.Remove(row);
                }
            }
        }
        finally
        {
            _isBulkUpdatingScanSelection = false;
        }

        UpdateScanSelectionActions();
    }

    private void BtnClearScanSelection_Click(object sender, RoutedEventArgs e)
    {
        dgScanResults.UnselectAll();
        UpdateScanSelectionActions();
    }

    private void DgScanResults_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            dgScanResults.SelectAll();
            e.Handled = true;
        }
    }

    private async void BtnPingSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_scanCancellationTokenSource is not null || _selectedPingCancellationTokenSource is not null)
            return;

        HostScanResult[] selectedRows = dgScanResults.SelectedItems.OfType<HostScanResult>().ToArray();
        string[] selectedIps = selectedRows.Select(row => row.IpAddress)
            .Where(ip => !string.IsNullOrWhiteSpace(ip))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selectedIps.Length == 0) return;

        if (selectedIps.Length > SelectedIpPingService.MAX_SELECTED_IPS)
        {
            MessageBox.Show(this,
                $"Một nhóm Ping tối đa {SelectedIpPingService.MAX_SELECTED_IPS:N0} địa chỉ IP.",
                "Nhóm IP quá lớn", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (selectedIps.Length > 128 && MessageBox.Show(this,
                $"Bạn đang chọn {selectedIps.Length:N0} IP. Chỉ các IP đang chọn được Ping lại; không quét lại toàn bộ CIDR. Tiếp tục?",
                "Xác nhận Ping theo nhóm", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        int timeoutMs = int.TryParse(txtTimeoutMs.Text, out int parsedTimeout)
            ? Math.Clamp(parsedTimeout, 1, NetworkScanner.MAX_TIMEOUT_MS)
            : _appSettings.DefaultTimeoutMs;
        int concurrency = int.TryParse(txtConcurrency.Text, out int parsedConcurrency)
            ? Math.Clamp(parsedConcurrency, 1, SelectedIpPingService.MAX_CONCURRENCY)
            : Math.Clamp(_appSettings.DefaultConcurrency, 1, SelectedIpPingService.MAX_CONCURRENCY);

        var cancellation = new CancellationTokenSource();
        _selectedPingCancellationTokenSource = cancellation;
        btnPingSelected.IsEnabled = false;
        btnStopSelectedPing.IsEnabled = true;
        btnStartScan.IsEnabled = false;
        btnSettings.IsEnabled = false;
        lblScanStatus.Text = $"Đang Ping lại nhóm {selectedIps.Length:N0} IP...";
        try
        {
            var progress = new Progress<ScanProgressInfo>(update =>
            {
                if (!ReferenceEquals(_selectedPingCancellationTokenSource, cancellation)) return;
                lblScanStatus.Text = $"Đang Ping lại nhóm: {update.CompletedCount:N0}/{update.TotalCount:N0} IP";
            });

            IReadOnlyList<HostScanResult> pingResults = await _selectedIpPingService.PingSelectedAsync(
                selectedIps, timeoutMs, concurrency, cancellation.Token, progress);

            var selectedSet = new HashSet<string>(selectedIps, StringComparer.OrdinalIgnoreCase);
            var resultMap = pingResults.ToDictionary(result => result.IpAddress, StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < _scanResults.Count; index++)
            {
                HostScanResult current = _scanResults[index];
                if (selectedSet.Contains(current.IpAddress) && resultMap.TryGetValue(current.IpAddress, out HostScanResult? pingResult))
                    _scanResults[index] = ApplySelectedPingResult(current, pingResult);
            }

            // Refresh filter trước khi khôi phục selection để chỉ chọn lại những hàng còn hiển thị.
            _scanResultsView.Refresh();
            UpdateScanVisibleCount();
            dgScanResults.SelectedItems.Clear();
            foreach (HostScanResult row in _scanResults.Where(row => selectedSet.Contains(row.IpAddress)))
            {
                if (_scanResultsView.Contains(row)) dgScanResults.SelectedItems.Add(row);
            }

            UpdateScanSelectionActions();
            int online = pingResults.Count(result => result.IsAlive);
            bool wasCanceled = cancellation.IsCancellationRequested;
            lblScanStatus.Text = $"{(wasCanceled ? "Đã dừng Ping nhóm" : "Hoàn tất Ping nhóm")}: " +
                                 $"{pingResults.Count:N0}/{selectedIps.Length:N0} IP • ICMP phản hồi: {online:N0} • Không phản hồi/lỗi: {pingResults.Count - online:N0}";

            if (pingResults.Count > 0)
            {
                // Đồng bộ riêng kết quả ICMP; giữ nguyên TCP/DNS/MAC/OUI đã lưu từ lần discovery trước.
                await DeviceInventoryPage.RefreshAfterSelectedPingAsync(
                    pingResults, NormalizeNetworkCidr(_lastScanCidr));
                if (InfrastructureManagementPage.Visibility == Visibility.Visible)
                    await InfrastructureManagementPage.RefreshFromStorageAsync(forceReload: true);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể Ping lại nhóm IP.\n\n{ex.Message}",
                "Lỗi Ping theo nhóm", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _selectedPingCancellationTokenSource = null;
            cancellation.Dispose();
            btnStartScan.IsEnabled = true;
            btnSettings.IsEnabled = true;
            btnStopSelectedPing.IsEnabled = false;
            UpdateScanSelectionActions();
        }
    }

    private void BtnStopSelectedPing_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPingCancellationTokenSource is { IsCancellationRequested: false } cancellation)
        {
            btnStopSelectedPing.IsEnabled = false;
            lblScanStatus.Text = "Đang dừng Ping nhóm...";
            cancellation.Cancel();
        }
    }

    private static HostScanResult ApplySelectedPingResult(HostScanResult current, HostScanResult pingResult) => new()
    {
        IpAddress = current.IpAddress,
        IsAlive = pingResult.IsAlive,
        Status = pingResult.Status,
        RoundtripTimeMs = pingResult.RoundtripTimeMs,
        Details = pingResult.Details,
        Hostname = current.Hostname,
        MacAddress = current.MacAddress,
        Manufacturer = current.Manufacturer,
        OpenTcpPorts = current.OpenTcpPorts,
        PortsScanned = current.PortsScanned,
        OpenPortCount = current.OpenPortCount,
        TcpRespondedCount = current.TcpRespondedCount,
        TcpProbeErrorCount = current.TcpProbeErrorCount,
        TcpTimeoutCount = current.TcpTimeoutCount,
        TcpResponseTimeMs = current.TcpResponseTimeMs
    };

    /// <summary>
    /// Mở menu ngay khi hoàn tất một lần nhấn chuột phải.
    /// Không dùng timer hoặc Dispatcher có độ ưu tiên thấp; giữ menu Cut/Copy/Paste của TextBox.
    /// </summary>
    private void MainContentRoot_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        DependencyObject? originalSource = e.OriginalSource as DependencyObject;
        if (IsTextEditingSurface(originalSource))
        {
            return;
        }

        // Nếu nhấn phải vào một hàng kết quả, chọn hàng đó trước khi mở menu.
        DataGridRow? clickedRow = FindVisualParent<DataGridRow>(originalSource);
        if (clickedRow?.Item is HostScanResult clickedResult &&
            !dgScanResults.SelectedItems.Contains(clickedResult))
        {
            dgScanResults.SelectedItems.Clear();
            dgScanResults.SelectedItem = clickedResult;
        }

        // Đánh dấu sự kiện đã xử lý rồi mở Popup ngay trong cùng lượt input.
        // Tránh DispatcherPriority.Background khiến menu phải chờ UI queue rảnh.
        e.Handled = true;
        UpdateContextPopupState();
        PopupTransitionAnimation.Open(LiquidContextPopup);
    }

    private void LiquidContextPopup_Opened(object? sender, EventArgs e)
    {
        if (_contextMenuBackdropApplied)
        {
            return;
        }

        _contextMenuPreviousBackdropVisibility = SettingsBackdrop.Visibility;

        // Chỉ phủ tint nhẹ. Không BlurEffect toàn vùng nội dung vì có thể gây trễ render khi mở menu.
        SettingsBackdrop.Visibility = Visibility.Visible;
        _contextMenuBackdropApplied = true;
    }

    private void LiquidContextPopup_Closed(object? sender, EventArgs e)
    {
        if (!_contextMenuBackdropApplied)
        {
            return;
        }

        SettingsBackdrop.Visibility = _contextMenuPreviousBackdropVisibility;
        _contextMenuBackdropApplied = false;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        if (LiquidContextPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(LiquidContextPopup);
            e.Handled = true;
            return;
        }

        if (FunctionsPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(FunctionsPopup);
            e.Handled = true;
            return;
        }

        if (SubnetCalculatorPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(SubnetCalculatorPopup);
            e.Handled = true;
        }
    }

    private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;

        ClosePopupIfOutside(RecentCidrPopup, source, btnRecentCidrPopup);
        ClosePopupIfOutside(FunctionsPopup, source, btnFunctionsMenu);
        ClosePopupIfOutside(SubnetCalculatorPopup, source, btnFunctionsMenu);
        ClosePopupIfOutside(LiquidContextPopup, source);
    }

    private void MainWindow_Deactivated(object? sender, EventArgs e)
    {
        PopupTransitionAnimation.Close(RecentCidrPopup);
        PopupTransitionAnimation.Close(FunctionsPopup);
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        PopupTransitionAnimation.Close(LiquidContextPopup);
    }

    private static void ClosePopupIfOutside(Popup popup, DependencyObject source, params DependencyObject[] additionalTargets)
    {
        if (!popup.IsOpen ||
            IsWithinElement(source, popup.Child) ||
            IsWithinElement(source, popup.PlacementTarget) ||
            additionalTargets.Any(target => IsWithinElement(source, target)))
        {
            return;
        }

        PopupTransitionAnimation.Close(popup);
    }

    private static bool IsWithinElement(DependencyObject? element, DependencyObject? ancestor)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, ancestor)) return true;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }

    private bool? _isCompactScanInputLayout;

    /// <summary>
    /// Bố trí lại các trường nhập theo chiều rộng thực tế của vùng form.
    /// Trên màn hình hẹp, CIDR và TCP ports được giữ toàn chiều rộng;
    /// Timeout và concurrency nằm cùng hàng để tránh các ô quá hẹp.
    /// </summary>
    private void ScanInputGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyScanInputLayout(e.NewSize.Width);
    }

    private void ApplyScanInputLayout(double availableWidth)
    {
        if (availableWidth <= 0 || ScanInputGrid is null)
        {
            return;
        }

        const double compactBreakpoint = 960;
        bool compact = availableWidth < compactBreakpoint;
        if (_isCompactScanInputLayout == compact)
        {
            return;
        }

        _isCompactScanInputLayout = compact;
        ScanInputGrid.ColumnDefinitions.Clear();
        ScanInputGrid.RowDefinitions.Clear();

        if (compact)
        {
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int row = 0; row < 3; row++)
            {
                ScanInputGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Grid.SetRow(pnlScanCidr, 0);
            Grid.SetColumn(pnlScanCidr, 0);
            Grid.SetColumnSpan(pnlScanCidr, 2);
            pnlScanCidr.Margin = new Thickness(0, 0, 0, 10);

            Grid.SetRow(pnlScanPorts, 1);
            Grid.SetColumn(pnlScanPorts, 0);
            Grid.SetColumnSpan(pnlScanPorts, 2);
            pnlScanPorts.Margin = new Thickness(0, 0, 0, 10);

            Grid.SetRow(pnlScanTimeout, 2);
            Grid.SetColumn(pnlScanTimeout, 0);
            Grid.SetColumnSpan(pnlScanTimeout, 1);
            pnlScanTimeout.Margin = new Thickness(0, 0, 10, 0);

            Grid.SetRow(pnlScanConcurrency, 2);
            Grid.SetColumn(pnlScanConcurrency, 1);
            Grid.SetColumnSpan(pnlScanConcurrency, 1);
            pnlScanConcurrency.Margin = new Thickness(0);
        }
        else
        {
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.72, GridUnitType.Star) });
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.92, GridUnitType.Star) });
            ScanInputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
            ScanInputGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            StackPanel[] fields = { pnlScanCidr, pnlScanTimeout, pnlScanConcurrency, pnlScanPorts };
            for (int column = 0; column < fields.Length; column++)
            {
                Grid.SetRow(fields[column], 0);
                Grid.SetColumn(fields[column], column);
                Grid.SetColumnSpan(fields[column], 1);
                fields[column].Margin = column < fields.Length - 1
                    ? new Thickness(0, 0, 12, 0)
                    : new Thickness(0);
            }
        }
    }

    /// <summary>
    /// Điều chỉnh sidebar, margin nội dung và popup theo diện tích cửa sổ thực tế.
    /// </summary>
    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = ActualWidth < 1000;
        ApplyScanInputLayout(ScanInputGrid.ActualWidth);
        WindowRoot.ColumnDefinitions[0].Width = new GridLength(compact ? 196 : 220);
        NavigationSidebar.Margin = compact
            ? new Thickness(10, 10, 0, 10)
            : new Thickness(14, 14, 0, 14);
        MainContentRoot.Margin = compact
            ? new Thickness(12)
            : new Thickness(16);

        if (SubnetCalculatorScrollViewer is not null)
        {
            SubnetCalculatorScrollViewer.MaxHeight = Math.Max(280, ActualHeight - 120);
        }

        if (FunctionsPopup.IsOpen)
        {
            FunctionsPopup.HorizontalOffset = btnFunctionsMenu.ActualWidth - 320;
        }

        if (SubnetCalculatorPopup.IsOpen)
        {
            SubnetCalculatorPopup.HorizontalOffset = btnFunctionsMenu.ActualWidth - 420;
        }
    }

    private void BtnFunctionsMenu_Click(object sender, RoutedEventArgs e)
    {
        if (FunctionsPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(FunctionsPopup);
            return;
        }

        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        UpdateFunctionsPopupState();
        FunctionsPopup.HorizontalOffset = btnFunctionsMenu.ActualWidth - 320;
        PopupTransitionAnimation.Open(FunctionsPopup);
    }

    private void UpdateFunctionsPopupState()
    {
        bool hasResults = _scanResults.Count > 0;
        bool scanIsRunning = Volatile.Read(ref _scanCancellationTokenSource) is not null;

        btnMenuSubnetCalculator.IsEnabled = btnCalculate.IsEnabled;
        btnUpdateOuiDatabase.IsEnabled = !scanIsRunning && !_isOuiUpdateInProgress;
        btnMenuTcpTester.IsEnabled = btnTcpPortTester.IsEnabled;
        btnMenuCopySelectedIp.IsEnabled = dgScanResults.SelectedItems.Count > 0;
        btnMenuCopyAllIps.IsEnabled = hasResults;
        btnMenuSelectAll.IsEnabled = hasResults;
        btnMenuClearResults.IsEnabled = hasResults && !scanIsRunning;
        btnMenuSettings.IsEnabled = btnSettings.IsEnabled;
    }

    private void MenuSubnetCalculator_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        OpenSubnetCalculatorPopup();
    }

    private void MenuTcpTester_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        BtnTcpPortTester_Click(sender, e);
    }

    private void MenuCopySelectedIp_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        ContextCopySelectedIp_Click(sender, e);
    }

    private void MenuCopyAllIps_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        ContextCopyAllIps_Click(sender, e);
    }

    private void MenuSelectAll_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        ContextSelectAll_Click(sender, e);
    }

    private void MenuClearResults_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        ContextClearResults_Click(sender, e);
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        BtnSettings_Click(sender, e);
    }

    private void BtnCloseSubnetPopup_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
    }

    private void OpenSubnetCalculatorPopup()
    {
        // Căn mép phải popup theo mép phải nút để popup mở vào trong vùng nội dung,
        // kể cả khi cửa sổ đang ở kích thước hẹp.
        SubnetCalculatorPopup.HorizontalOffset = btnFunctionsMenu.ActualWidth - 420;
        SubnetCalculatorScrollViewer.MaxHeight = Math.Max(280, ActualHeight - 120);
        PopupTransitionAnimation.Open(SubnetCalculatorPopup);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            txtIpAddress.Focus();
            txtIpAddress.SelectAll();
        }));
    }

    private void UpdateContextPopupState()
    {
        bool hasResults = _scanResults.Count > 0;
        bool scanIsRunning = Volatile.Read(ref _scanCancellationTokenSource) is not null;

        btnContextCalculate.IsEnabled = btnCalculate.IsEnabled;
        btnContextStartScan.IsEnabled = btnStartScan.IsEnabled;
        btnContextStopScan.IsEnabled = btnStopScan.IsEnabled;
        btnContextOpenTcpTester.IsEnabled = btnTcpPortTester.IsEnabled;
        btnContextExportCsv.IsEnabled = hasResults && btnExportCsv.IsEnabled;
        btnContextCopySelectedIp.IsEnabled = dgScanResults.SelectedItems.Count > 0;
        btnContextCopyAllIps.IsEnabled = hasResults;
        btnContextSelectAll.IsEnabled = hasResults;
        btnContextClearResults.IsEnabled = hasResults && !scanIsRunning;
        btnContextSettings.IsEnabled = btnSettings.IsEnabled;
    }

    private static bool IsTextEditingSurface(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextBoxBase || source is PasswordBox)
            {
                return true;
            }

            source = GetParentObject(source);
        }

        return false;
    }

    private static T? FindVisualParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T match)
            {
                return match;
            }

            source = GetParentObject(source);
        }

        return null;
    }

    private static DependencyObject? GetParentObject(DependencyObject source)
    {
        if (source is Visual || source is Visual3D)
        {
            return VisualTreeHelper.GetParent(source);
        }

        if (source is FrameworkContentElement frameworkContentElement)
        {
            return frameworkContentElement.Parent;
        }

        if (source is ContentElement contentElement)
        {
            return ContentOperations.GetParent(contentElement);
        }

        return LogicalTreeHelper.GetParent(source);
    }

    private void CloseLiquidContextPopup()
    {
        PopupTransitionAnimation.Close(LiquidContextPopup);
    }

    private void ContextCalculate_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        OpenSubnetCalculatorPopup();
        BtnCalculate_Click(sender, e);
    }

    private void ContextStartScan_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        BtnStartScan_Click(sender, e);
    }

    private void ContextStopScan_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        BtnStopScan_Click(sender, e);
    }

    private void ContextOpenTcpTester_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        BtnTcpPortTester_Click(sender, e);
    }

    private void ContextExportCsv_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        BtnExportCsv_Click(sender, e);
    }

    private void ContextCopySelectedIp_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        string[] selectedAddresses = dgScanResults.SelectedItems
            .OfType<HostScanResult>()
            .Select(result => result.IpAddress)
            .Where(address => !string.IsNullOrWhiteSpace(address))
            .ToArray();

        if (selectedAddresses.Length == 0)
        {
            return;
        }

        CopyAddressesToClipboard(selectedAddresses);
    }

    private void ContextCopyAllIps_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        string[] addresses = _scanResults
            .Select(result => result.IpAddress)
            .Where(address => !string.IsNullOrWhiteSpace(address))
            .ToArray();

        if (addresses.Length > 0)
        {
            CopyAddressesToClipboard(addresses);
        }
    }

    private void CopyAddressesToClipboard(IEnumerable<string> addresses)
    {
        try
        {
            string text = string.Join(Environment.NewLine, addresses);
            Clipboard.SetText(text);
            lblScanStatus.Text = $"Đã sao chép {text.Split(Environment.NewLine).Length:N0} địa chỉ IP.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể sao chép dữ liệu vào clipboard.\n\nChi tiết: {ex.Message}",
                "Không thể sao chép",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ContextSelectAll_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        dgScanResults.SelectAll();
    }

    private void ContextClearResults_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();

        if (Volatile.Read(ref _scanCancellationTokenSource) is not null)
        {
            return;
        }

        _scanResults.Clear();
        UpdateScanVisibleCount();
        btnExportCsv.IsEnabled = false;
        prgScanProgress.Value = 0;
        lblScanStatus.Text = "Kết quả quét đã được xóa.";
    }

    private void ContextSettings_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
        BtnSettings_Click(sender, e);
    }

    /// <summary>
    /// Mở hộp thoại cài đặt; làm mờ và phủ tint 10% lên cửa sổ chính phía sau.
    /// </summary>
    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        var settingsWindow = new SettingsWindow(_appSettings)
        {
            Owner = this
        };

        var previousEffect = MainPageHost.Effect;
        double previousOpacity = MainPageHost.Opacity;
        Visibility previousBackdropVisibility = SettingsBackdrop.Visibility;

        // BlurEffect là hiệu ứng làm mờ nội dung WPF thực tế; lớp nền alpha chỉ tạo tint nhẹ.
        MainPageHost.Effect = new BlurEffect { Radius = 4 };
        MainPageHost.Opacity = 0.90;
        SettingsBackdrop.Visibility = Visibility.Visible;

        try
        {
            if (settingsWindow.ShowDialog() == true)
            {
                _appSettings = settingsWindow.UpdatedSettings.Clone();
                ApplyAppSettings();
            }
        }
        finally
        {
            MainPageHost.Effect = previousEffect;
            MainPageHost.Opacity = previousOpacity;
            SettingsBackdrop.Visibility = previousBackdropVisibility;
        }
    }

    /// <summary>
    /// Mở TCP Port Tester dưới dạng cửa sổ độc lập không chặn thao tác với cửa sổ chính.
    /// </summary>
    private void BtnNavigateScan_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Visible;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        SetActiveNavigation("scan");
    }

    private async void BtnNavigateInventory_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceInventoryPage.Visibility = Visibility.Visible;
        SetActiveNavigation("inventory");

        await DeviceInventoryPage.ReloadFromStorageAsync();
    }

    private async void BtnNavigateInfrastructure_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(FunctionsPopup);
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Visible;
        InfrastructureManagementPage.SetPageActive(true);
        SetActiveNavigation("infrastructure");

        // Đưa I/O đọc JSON ra worker thread, không giữ UI khi mở trang quản lý hạ tầng.
        await InfrastructureManagementPage.RefreshFromStorageAsync();
    }

    private void SetActiveNavigation(string selectedPage)
    {
        btnNavigateScan.Tag = selectedPage == "scan" ? "Active" : "Inactive";
        btnNavigateInventory.Tag = selectedPage == "inventory" ? "Active" : "Inactive";
        btnNavigateInfrastructure.Tag = selectedPage == "infrastructure" ? "Active" : "Inactive";
    }

    private string NormalizeNetworkCidr(string cidrInput)
    {
        string[] parts = cidrInput.Trim().Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix))
        {
            return cidrInput.Trim();
        }

        try
        {
            SubnetInfo subnet = _networkCalculator.CalculateSubnet(parts[0], prefix);
            return $"{subnet.NetworkAddress}/{prefix}";
        }
        catch (ArgumentOutOfRangeException)
        {
            return cidrInput.Trim();
        }
        catch (ArgumentException)
        {
            return cidrInput.Trim();
        }
    }

    private void BtnTcpPortTester_Click(object sender, RoutedEventArgs e)
    {
        if (_tcpPortTesterWindow is { IsVisible: true })
        {
            if (_tcpPortTesterWindow.WindowState == WindowState.Minimized)
            {
                _tcpPortTesterWindow.WindowState = WindowState.Normal;
            }

            _tcpPortTesterWindow.Activate();
            return;
        }

        var testerWindow = new TcpPortTesterWindow(
            _appSettings.DefaultTimeoutMs,
            _appSettings.DefaultConcurrency,
            _appSettings.OpenCsvAfterExport)
        {
            Owner = this
        };

        _tcpPortTesterWindow = testerWindow;
        testerWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_tcpPortTesterWindow, testerWindow))
            {
                _tcpPortTesterWindow = null;
            }
        };
        testerWindow.Show();
    }

    private void ApplyAppSettings()
    {
        txtTimeoutMs.Text = _appSettings.DefaultTimeoutMs.ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = _appSettings.DefaultConcurrency.ToString(CultureInfo.InvariantCulture);
        dgScanResults.RowHeight = _appSettings.CompactDataGrid ? 32 : 38;
    }

    /// <summary>
    /// Tính các thông số subnet IPv4 từ đầu vào IP/CIDR.
    /// </summary>
    private void BtnCalculate_Click(object sender, RoutedEventArgs e)
    {
        string input = txtIpAddress.Text.Trim();
        string[] parts = input.Split('/');

        if (parts.Length != 2 ||
            string.IsNullOrWhiteSpace(parts[0]) ||
            !int.TryParse(parts[1], out int cidr))
        {
            MessageBox.Show(
                "Vui lòng nhập theo định dạng IPv4/CIDR, ví dụ: 192.168.1.10/24.",
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        try
        {
            var result = _networkCalculator.CalculateSubnet(parts[0].Trim(), cidr);

            txtResult.Text =
                $"IP Address:       {result.IpAddress}/{result.Cidr}\n" +
                $"Subnet Mask:      {result.SubnetMask}\n" +
                $"Wildcard:         {result.WildcardMask}\n" +
                $"Network:          {result.NetworkAddress}\n" +
                $"Broadcast:        {result.BroadcastAddress}\n" +
                $"First Host:       {result.FirstHost}\n" +
                $"Last Host:        {result.LastHost}\n" +
                $"Total Addresses:  {result.TotalAddresses:N0}\n" +
                $"Usable Hosts:     {result.UsableHosts:N0}";
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(
                ex.Message,
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Quét ICMP, sau đó tùy chọn bổ sung hostname, MAC/OUI và cổng TCP mở.
    /// Dữ liệu một phần được giữ lại nếu người dùng dừng quá trình giữa chừng.
    /// </summary>
    private async void BtnStartScan_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(txtTimeoutMs.Text.Trim(), out int timeoutMs) ||
            timeoutMs < 1 || timeoutMs > NetworkScanner.MAX_TIMEOUT_MS)
        {
            MessageBox.Show(
                $"Timeout phải là số nguyên từ 1 đến {NetworkScanner.MAX_TIMEOUT_MS} ms.",
                "Timeout không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(txtConcurrency.Text.Trim(), out int maxConcurrency) ||
            maxConcurrency < 1 || maxConcurrency > NetworkScanner.MAX_CONCURRENT_PINGS)
        {
            MessageBox.Show(
                $"Số tác vụ đồng thời phải từ 1 đến {NetworkScanner.MAX_CONCURRENT_PINGS}.",
                "Concurrency không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        string cidrInput = txtScanCidr.Text.Trim();
        if (string.IsNullOrWhiteSpace(cidrInput))
        {
            MessageBox.Show(
                "Vui lòng nhập dải IPv4/CIDR cần quét, ví dụ: 192.168.110.0/24.",
                "Thiếu dải mạng",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        bool enableDiscovery = chkEnableDiscovery.IsChecked == true;
        bool probeNonResponsiveHosts = chkProbeNonPingHosts.IsChecked == true;
        IReadOnlyList<int> discoveryPorts = Array.Empty<int>();
        if (enableDiscovery)
        {
            try
            {
                discoveryPorts = ParseDiscoveryPorts(txtDiscoveryPorts.Text);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "Danh sách TCP port không hợp lệ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
        }

        int targetAddressCount;
        try
        {
            targetAddressCount = _networkScanner.GetTargetAddress(cidrInput).Count;
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(ex.Message, "Dải mạng không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (enableDiscovery && probeNonResponsiveHosts && targetAddressCount > 1024)
        {
            MessageBoxResult confirm = MessageBox.Show(
                $"Bạn đang bật dò TCP trên cả IP không phản hồi Ping với {targetAddressCount:N0} địa chỉ × {discoveryPorts.Count:N0} port. " +
                "Lượt quét có thể mất nhiều thời gian và tạo nhiều kết nối thử.\n\nBạn có muốn tiếp tục?",
                "Xác nhận LAN Device Discovery Pro",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        if (Volatile.Read(ref _scanCancellationTokenSource) is not null ||
            _selectedPingCancellationTokenSource is not null || _isOuiUpdateInProgress)
        {
            return;
        }

        SaveRecentScanCidrs(new[] { cidrInput }.Concat(_recentScanCidrs));

        _scanResults.Clear();
        UpdateScanVisibleCount();
        btnExportCsv.IsEnabled = false;
        prgScanProgress.Value = 0;
        lblScanStatus.Text = enableDiscovery
            ? "Đang khởi tạo quét ICMP và nhận diện thiết bị..."
            : "Đang khởi tạo quá trình quét...";

        _lastScanCidr = cidrInput;
        _lastTimeoutMs = timeoutMs;
        _lastMaxConcurrency = maxConcurrency;
        DateTime scanTimestampUtc = DateTime.UtcNow;

        btnStartScan.IsEnabled = false;
        btnStopScan.IsEnabled = true;
        UpdateScanSelectionActions();
        btnSettings.IsEnabled = false;
        txtScanCidr.IsEnabled = false;
        txtTimeoutMs.IsEnabled = false;
        txtConcurrency.IsEnabled = false;
        chkEnableDiscovery.IsEnabled = false;
        chkProbeNonPingHosts.IsEnabled = false;
        txtDiscoveryPorts.IsEnabled = false;
        btnUpdateOuiDatabase.IsEnabled = false;

        var cancellationTokenSource = new CancellationTokenSource();
        Volatile.Write(ref _scanCancellationTokenSource, cancellationTokenSource);

        // Kết quả được lưu trước khi cập nhật UI để khi dừng không phụ thuộc Dispatcher.
        var receivedResults = new ConcurrentDictionary<string, HostScanResult>(StringComparer.OrdinalIgnoreCase);
        int completedCount = 0;
        int totalAddressCount = 0;
        int aliveCount = 0;
        int noReplyCount = 0;
        int errorCount = 0;
        bool hasPingScanCompleted = false;
        bool scanCompleted = false;
        bool isDeviceDiscoveryPhase = false;
        int discoveryCompletedCount = 0;
        int discoveryTotalCount = 0;

        var progress = new InlineProgress<ScanProgressInfo>(update =>
        {
            if (!ReferenceEquals(
                    Volatile.Read(ref _scanCancellationTokenSource), cancellationTokenSource))
            {
                return;
            }

            if (!receivedResults.TryAdd(update.Result.IpAddress, update.Result))
            {
                return;
            }

            Interlocked.Exchange(ref totalAddressCount, update.TotalCount);
            if (update.Result.IsAlive)
            {
                Interlocked.Increment(ref aliveCount);
            }
            else if (string.Equals(update.Result.Status, "Error", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref errorCount);
            }
            else
            {
                Interlocked.Increment(ref noReplyCount);
            }

            Interlocked.Increment(ref completedCount);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(
                        Volatile.Read(ref _scanCancellationTokenSource), cancellationTokenSource))
                {
                    return;
                }

                if (receivedResults.TryGetValue(update.Result.IpAddress, out HostScanResult? latestResult))
                {
                    UpdateDisplayedResult(latestResult);
                }
                else
                {
                    UpdateDisplayedResult(update.Result);
                }

                if (!hasPingScanCompleted)
                {
                    UpdateRunningProgress(
                        Volatile.Read(ref completedCount),
                        Volatile.Read(ref totalAddressCount),
                        Volatile.Read(ref aliveCount),
                        Volatile.Read(ref noReplyCount),
                        Volatile.Read(ref errorCount));
                }
            }));
        });

        try
        {
            IReadOnlyList<HostScanResult> finalResults = await _networkScanner.ScanNetworkAsync(
                cidrInput,
                timeoutMs,
                maxConcurrency,
                cancellationTokenSource.Token,
                progress);

            // Kết quả cuối của scanner là nguồn chuẩn, bao gồm cả trường hợp callback UI còn chờ.
            hasPingScanCompleted = true;
            IReadOnlyList<HostScanResult> orderedResults = SortResults(finalResults);
            foreach (HostScanResult result in orderedResults)
            {
                receivedResults[result.IpAddress] = result;
            }

            ReplaceDisplayedResults(orderedResults);

            if (enableDiscovery)
            {
                isDeviceDiscoveryPhase = true;
                Interlocked.Exchange(ref discoveryCompletedCount, 0);
                Interlocked.Exchange(ref discoveryTotalCount, orderedResults.Count);
                prgScanProgress.Value = 0;
                lblScanStatus.Text = "Ping hoàn tất • Đang nhận diện hostname, MAC/OUI và TCP port...";

                var discoveryProgress = new InlineProgress<DeviceDiscoveryProgressInfo>(update =>
                {
                    if (!ReferenceEquals(
                            Volatile.Read(ref _scanCancellationTokenSource), cancellationTokenSource))
                    {
                        return;
                    }

                    if (!receivedResults.TryGetValue(update.Result.IpAddress, out HostScanResult? original))
                    {
                        return;
                    }

                    HostScanResult enrichedResult = ApplyDiscoveryResult(original, update.Result);
                    receivedResults[enrichedResult.IpAddress] = enrichedResult;
                    Interlocked.Exchange(ref discoveryCompletedCount, update.CompletedCount);
                    Interlocked.Exchange(ref discoveryTotalCount, update.TotalCount);

                    // Giao diện chỉ được cập nhật trên Dispatcher, trong khi kết quả thread-safe
                    // đã được ghi lại để bảo toàn dữ liệu nếu người dùng nhấn Dừng.
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!ReferenceEquals(
                                Volatile.Read(ref _scanCancellationTokenSource), cancellationTokenSource) ||
                            !isDeviceDiscoveryPhase)
                        {
                            return;
                        }

                        UpdateDisplayedResult(enrichedResult);
                        prgScanProgress.Value = update.TotalCount > 0
                            ? Math.Clamp(update.CompletedCount * 100.0 / update.TotalCount, 0, 100)
                            : 0;
                        lblScanStatus.Text =
                            $"Nhận diện thiết bị: {update.CompletedCount:N0}/{update.TotalCount:N0}" +
                            " • Kiểm tra TCP thật và tra cứu DNS/MAC cục bộ";
                    }));
                });

                IReadOnlyList<DeviceDiscoveryResult> deviceResults = await _deviceDiscoveryService.DiscoverHostsAsync(
                    orderedResults,
                    discoveryPorts,
                    DeviceDiscoveryService.DEFAULT_PORT_TIMEOUT_MS,
                    Math.Clamp(maxConcurrency, 1, DeviceDiscoveryService.MAX_DISCOVERY_CONCURRENCY),
                    probeNonResponsiveHosts,
                    cancellationTokenSource.Token,
                    discoveryProgress);

                foreach (DeviceDiscoveryResult deviceResult in deviceResults)
                {
                    if (receivedResults.TryGetValue(deviceResult.IpAddress, out HostScanResult? original))
                    {
                        receivedResults[deviceResult.IpAddress] = ApplyDiscoveryResult(original, deviceResult);
                    }
                }

                orderedResults = SortResults(receivedResults.Values);
                ReplaceDisplayedResults(orderedResults);
                isDeviceDiscoveryPhase = false;

                var completedCounts = CountResults(orderedResults);
                int hostnameCount = orderedResults.Count(result =>
                    !string.IsNullOrWhiteSpace(result.Hostname) &&
                    result.Hostname is not "—" and not "Not scanned");
                int macCount = orderedResults.Count(result =>
                    !string.IsNullOrWhiteSpace(result.MacAddress) &&
                    result.MacAddress is not "—" and not "Not scanned");
                int openPortCount = orderedResults.Sum(result => result.OpenPortCount);

                prgScanProgress.Value = 100;
                lblScanStatus.Text =
                    $"Hoàn tất: {orderedResults.Count:N0} IP • ICMP online: {completedCounts.Alive:N0}" +
                    $" • Hostname: {hostnameCount:N0} • MAC: {macCount:N0} • TCP port mở: {openPortCount:N0}";
            }
            else
            {
                var counts = CountResults(orderedResults);
                prgScanProgress.Value = 100;
                lblScanStatus.Text =
                    $"Hoàn tất: {orderedResults.Count:N0}/{orderedResults.Count:N0} địa chỉ" +
                    $" • Online: {counts.Alive:N0}" +
                    $" • Không phản hồi: {counts.NoReply:N0}" +
                    $" • Lỗi: {counts.Errors:N0}";
            }

            scanCompleted = true;
        }
        catch (OperationCanceledException)
        {
            IReadOnlyList<HostScanResult> partialResults = SortResults(receivedResults.Values);
            ReplaceDisplayedResults(partialResults);

            if (isDeviceDiscoveryPhase)
            {
                int discoveryCompleted = Volatile.Read(ref discoveryCompletedCount);
                int discoveryTotal = Volatile.Read(ref discoveryTotalCount);
                prgScanProgress.Value = discoveryTotal > 0
                    ? Math.Clamp(discoveryCompleted * 100.0 / discoveryTotal, 0, 100)
                    : 0;
                lblScanStatus.Text =
                    $"Đã dừng nhận diện: {discoveryCompleted:N0}/{discoveryTotal:N0} IP" +
                    $" • Giữ lại {partialResults.Count:N0} kết quả, gồm cả dữ liệu đã nhận diện";
            }
            else
            {
                int totalCount = Volatile.Read(ref totalAddressCount);
                var counts = CountResults(partialResults);
                prgScanProgress.Value = totalCount > 0
                    ? partialResults.Count * 100.0 / totalCount
                    : 0;

                lblScanStatus.Text = totalCount > 0
                    ? $"Đã dừng: {partialResults.Count:N0}/{totalCount:N0} địa chỉ" +
                      $" • Online: {counts.Alive:N0}" +
                      $" • Không phản hồi: {counts.NoReply:N0}" +
                      $" • Lỗi: {counts.Errors:N0}"
                    : $"Đã dừng quét • Đã nhận {partialResults.Count:N0} kết quả";
            }
        }
        catch (ArgumentException ex)
        {
            IReadOnlyList<HostScanResult> partialResults = SortResults(receivedResults.Values);
            ReplaceDisplayedResults(partialResults);
            lblScanStatus.Text = "Dữ liệu quét không hợp lệ.";

            MessageBox.Show(
                ex.Message,
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            IReadOnlyList<HostScanResult> partialResults = SortResults(receivedResults.Values);
            ReplaceDisplayedResults(partialResults);
            lblScanStatus.Text = partialResults.Count > 0
                ? $"Quét gặp lỗi • Đã giữ lại {partialResults.Count:N0} kết quả"
                : "Quá trình quét gặp lỗi.";

            MessageBox.Show(
                ex.Message,
                "Lỗi quét mạng",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            if (ReferenceEquals(
                    Volatile.Read(ref _scanCancellationTokenSource), cancellationTokenSource))
            {
                Volatile.Write(ref _scanCancellationTokenSource, null);
            }

            cancellationTokenSource.Dispose();

            btnStartScan.IsEnabled = true;
            btnStopScan.IsEnabled = false;
            btnSettings.IsEnabled = true;
            btnExportCsv.IsEnabled = _scanResults.Count > 0;
            txtScanCidr.IsEnabled = true;
            txtTimeoutMs.IsEnabled = true;
            txtConcurrency.IsEnabled = true;
            chkEnableDiscovery.IsEnabled = true;
            chkProbeNonPingHosts.IsEnabled = true;
            txtDiscoveryPorts.IsEnabled = true;
            DiscoveryOptions_Changed(this, new RoutedEventArgs());
            UpdateScanSelectionActions();

            // Đồng bộ danh mục sau khi quét kết thúc, không gắn thao tác lưu dữ liệu vào việc chuyển trang.
            // Lưu JSON chạy nền để tránh khóa giao diện khi danh sách lớn.
            await DeviceInventoryPage.RefreshFromScanAsync(
                _scanResults.ToArray(),
                NormalizeNetworkCidr(_lastScanCidr),
                scanTimestampUtc,
                scanCompleted,
                enableDiscovery);
            if (InfrastructureManagementPage.Visibility == Visibility.Visible)
            {
                await InfrastructureManagementPage.RefreshFromStorageAsync();
            }
        }
    }

    /// <summary>
    /// Yêu cầu hủy phiên quét hiện tại.
    /// </summary>
    private void BtnStopScan_Click(object sender, RoutedEventArgs e)
    {
        CancellationTokenSource? cancellationTokenSource =
            Volatile.Read(ref _scanCancellationTokenSource);

        if (cancellationTokenSource is null || cancellationTokenSource.IsCancellationRequested)
        {
            return;
        }

        btnStopScan.IsEnabled = false;
        lblScanStatus.Text = "Đang yêu cầu dừng quét...";
        cancellationTokenSource.Cancel();
    }

    /// <summary>
    /// Bật/tắt các tùy chọn nhận diện thiết bị theo trạng thái của checkbox.
    /// </summary>
    private void DiscoveryOptions_Changed(object sender, RoutedEventArgs e)
    {
        bool discoveryEnabled = chkEnableDiscovery.IsChecked == true;
        bool scanIsRunning = Volatile.Read(ref _scanCancellationTokenSource) is not null;

        chkProbeNonPingHosts.IsEnabled = discoveryEnabled && !scanIsRunning;
        txtDiscoveryPorts.IsEnabled = discoveryEnabled && !scanIsRunning;
        chkEnableDiscovery.IsEnabled = !scanIsRunning && !_isOuiUpdateInProgress;
        btnUpdateOuiDatabase.IsEnabled = !scanIsRunning && !_isOuiUpdateInProgress;
    }

    /// <summary>
    /// Tải registry OUI chính thức của IEEE, lưu cục bộ và cập nhật hãng trên các dòng hiện có.
    /// </summary>
    private async void BtnUpdateOuiDatabase_Click(object sender, RoutedEventArgs e)
    {
        if (Volatile.Read(ref _scanCancellationTokenSource) is not null || _isOuiUpdateInProgress)
        {
            return;
        }

        PopupTransitionAnimation.Close(FunctionsPopup);
        _isOuiUpdateInProgress = true;
        btnUpdateOuiDatabase.IsEnabled = false;
        btnStartScan.IsEnabled = false;
        btnSettings.IsEnabled = false;
        string previousStatus = lblScanStatus.Text;
        lblScanStatus.Text = "Đang tải OUI registry từ IEEE...";

        try
        {
            int loadedCount = await _ouiVendorLookupService.RefreshDatabaseAsync();

            // Chỉ cập nhật cột hãng; không cần quét lại IP hoặc TCP port.
            for (int index = 0; index < _scanResults.Count; index++)
            {
                HostScanResult current = _scanResults[index];
                if (current.MacAddress is "—" or "Not scanned" || string.IsNullOrWhiteSpace(current.MacAddress))
                {
                    continue;
                }

                string vendor = _ouiVendorLookupService.LookupVendor(current.MacAddress);
                _scanResults[index] = CopyWithManufacturer(
                    current,
                    string.IsNullOrWhiteSpace(vendor) ? "Unknown" : vendor);
            }

            MessageBox.Show(
                $"Đã cập nhật {loadedCount:N0} mục OUI từ registry IEEE.\n\nĐường dẫn cache:\n{_ouiVendorLookupService.DatabasePath}",
                "Cập nhật OUI thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Không thể cập nhật registry OUI từ IEEE. Hãy kiểm tra kết nối Internet rồi thử lại.\n\n" +
                $"Chi tiết: {ex.Message}",
                "Cập nhật OUI thất bại",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _isOuiUpdateInProgress = false;
            lblScanStatus.Text = previousStatus;
            btnStartScan.IsEnabled = true;
            btnSettings.IsEnabled = true;
            DiscoveryOptions_Changed(this, new RoutedEventArgs());
        }
    }

    /// <summary>
    /// Phân tích danh sách hoặc dải TCP port; loại bỏ trùng lặp và giới hạn tải quét.
    /// </summary>
    private static IReadOnlyList<int> ParseDiscoveryPorts(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Hãy nhập ít nhất một TCP port, ví dụ: 80,443,515,631,9100.");
        }

        var ports = new SortedSet<int>();
        string[] tokens = input.Split(
            new[] { ',', ';', ' ', '\t', '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string token in tokens)
        {
            string[] rangeParts = token.Split('-', StringSplitOptions.TrimEntries);
            if (rangeParts.Length == 1)
            {
                if (!int.TryParse(rangeParts[0], out int port) || port is < 1 or > 65535)
                {
                    throw new ArgumentException($"TCP port '{token}' không hợp lệ. Port phải nằm trong khoảng 1–65535.");
                }

                ports.Add(port);
            }
            else if (rangeParts.Length == 2 &&
                     int.TryParse(rangeParts[0], out int firstPort) &&
                     int.TryParse(rangeParts[1], out int lastPort) &&
                     firstPort is >= 1 and <= 65535 &&
                     lastPort is >= 1 and <= 65535 &&
                     firstPort <= lastPort)
            {
                if ((long)lastPort - firstPort + 1 > DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY)
                {
                    throw new ArgumentException(
                        $"Dải '{token}' vượt quá {DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY} port cho phép.");
                }

                for (int port = firstPort; port <= lastPort; port++)
                {
                    ports.Add(port);
                    if (ports.Count > DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY)
                    {
                        throw new ArgumentException(
                            $"Chỉ được kiểm tra tối đa {DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY} port mỗi lượt.");
                    }
                }
            }
            else
            {
                throw new ArgumentException(
                    $"Dải TCP port '{token}' không hợp lệ. Dùng port riêng lẻ hoặc dạng 8000-8010.");
            }

            if (ports.Count > DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY)
            {
                throw new ArgumentException(
                    $"Chỉ được kiểm tra tối đa {DeviceDiscoveryService.MAX_PORTS_PER_DISCOVERY} port mỗi lượt.");
            }
        }

        if (ports.Count == 0)
        {
            throw new ArgumentException("Không tìm thấy TCP port hợp lệ trong danh sách.");
        }

        return ports.ToArray();
    }

    private static HostScanResult ApplyDiscoveryResult(
        HostScanResult original,
        DeviceDiscoveryResult discoveryResult) => new()
    {
        IpAddress = original.IpAddress,
        IsAlive = original.IsAlive,
        Status = original.Status,
        RoundtripTimeMs = original.RoundtripTimeMs,
        Details = original.Details,
        Hostname = discoveryResult.Hostname,
        MacAddress = discoveryResult.MacAddress,
        Manufacturer = discoveryResult.Manufacturer,
        OpenTcpPorts = discoveryResult.OpenTcpPorts,
        PortsScanned = discoveryResult.PortsScanned,
        OpenPortCount = discoveryResult.OpenPortCount,
        TcpRespondedCount = discoveryResult.TcpRespondedCount,
        TcpProbeErrorCount = discoveryResult.TcpProbeErrorCount,
        TcpTimeoutCount = discoveryResult.TcpTimeoutCount,
        TcpResponseTimeMs = discoveryResult.TcpResponseTimeMs
    };

    private static HostScanResult CopyWithManufacturer(HostScanResult source, string manufacturer) => new()
    {
        IpAddress = source.IpAddress,
        IsAlive = source.IsAlive,
        Status = source.Status,
        RoundtripTimeMs = source.RoundtripTimeMs,
        Details = source.Details,
        Hostname = source.Hostname,
        MacAddress = source.MacAddress,
        Manufacturer = manufacturer,
        OpenTcpPorts = source.OpenTcpPorts,
        PortsScanned = source.PortsScanned,
        OpenPortCount = source.OpenPortCount,
        TcpRespondedCount = source.TcpRespondedCount,
        TcpProbeErrorCount = source.TcpProbeErrorCount,
        TcpTimeoutCount = source.TcpTimeoutCount,
        TcpResponseTimeMs = source.TcpResponseTimeMs
    };

    /// <summary>
    /// Thay thế dòng theo IP để DataGrid nhận cập nhật khi thông tin thiết bị được bổ sung.
    /// Chỉ gọi trên UI thread.
    /// </summary>
    private void UpdateDisplayedResult(HostScanResult updatedResult)
    {
        for (int index = 0; index < _scanResults.Count; index++)
        {
            if (string.Equals(
                    _scanResults[index].IpAddress,
                    updatedResult.IpAddress,
                    StringComparison.OrdinalIgnoreCase))
            {
                _scanResults[index] = updatedResult;
                return;
            }
        }

        _scanResults.Add(updatedResult);
        UpdateScanVisibleCount();
    }

    /// <summary>
    /// Xuất những kết quả đang hiển thị ra CSV UTF-8.
    /// </summary>
    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_scanResults.Count == 0)
        {
            MessageBox.Show(
                "Chưa có kết quả quét để xuất.",
                "Không có dữ liệu",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var saveFileDialog = new SaveFileDialog
        {
            Title = "Xuất kết quả quét mạng",
            Filter = "CSV UTF-8 (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"NetworkTools_Scan_{DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.csv"
        };

        if (saveFileDialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            int exportedCount = CsvExportService.ExportScanResults(
                saveFileDialog.FileName,
                _scanResults.ToArray(),
                _lastScanCidr,
                _lastTimeoutMs,
                _lastMaxConcurrency);

            MessageBox.Show(
                $"Đã xuất {exportedCount:N0} kết quả ra tệp CSV.\n\n{saveFileDialog.FileName}",
                "Xuất CSV thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            if (_appSettings.OpenCsvAfterExport)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(saveFileDialog.FileName)
                    {
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Tệp đã được lưu, nhưng Windows không thể tự mở tệp.\n\nChi tiết: {ex.Message}",
                        "Không thể mở tệp CSV",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể xuất tệp CSV. Hãy kiểm tra quyền ghi và đường dẫn tệp.\n\nChi tiết: {ex.Message}",
                "Xuất CSV thất bại",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void UpdateRunningProgress(
        int completed,
        int total,
        int alive,
        int noReply,
        int errors)
    {
        prgScanProgress.Value = total > 0
            ? Math.Clamp(completed * 100.0 / total, 0, 100)
            : 0;

        lblScanStatus.Text =
            $"Đã quét: {completed:N0}/{total:N0}" +
            $" • Online: {alive:N0}" +
            $" • Không phản hồi: {noReply:N0}" +
            $" • Lỗi: {errors:N0}";
    }

    private void ReplaceDisplayedResults(IEnumerable<HostScanResult> results)
    {
        _scanResults.Clear();
        foreach (HostScanResult result in results)
        {
            _scanResults.Add(result);
        }
        UpdateScanVisibleCount();
    }

    private static IReadOnlyList<HostScanResult> SortResults(IEnumerable<HostScanResult> results)
    {
        return results
            .OrderBy(result => result.Ipv4SortKey)
            .ToArray();
    }

    private static (int Alive, int NoReply, int Errors) CountResults(
        IEnumerable<HostScanResult> results)
    {
        HostScanResult[] resultArray = results.ToArray();
        int alive = resultArray.Count(result => result.IsAlive);
        int errors = resultArray.Count(result =>
            string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase));
        int noReply = resultArray.Length - alive - errors;
        return (alive, noReply, errors);
    }

    /// <summary>
    /// IProgress báo trực tiếp để kết quả được ghi nhận đồng bộ trước khi tác vụ quét kết thúc.
    /// Callback chỉ được phép cập nhật state thread-safe; thao tác UI vẫn qua Dispatcher.
    /// </summary>
    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _report;

        public InlineProgress(Action<T> report)
        {
            _report = report ?? throw new ArgumentNullException(nameof(report));
        }

        public void Report(T value) => _report(value);
    }
}
