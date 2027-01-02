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
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Effects;
using System.Windows.Shell;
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

    private readonly WatchlistMonitorService _watchlistMonitor = new();
    private DispatcherTimer? _scanFilterDebounceTimer;
    // Lưu cấu hình của lượt quét gần nhất để ghi đầy đủ ngữ cảnh vào CSV.
    private string _lastScanCidr = string.Empty;
    private int _lastTimeoutMs;
    private int _lastMaxConcurrency;

    public MainWindow()
    {
        InitializeComponent();
        SyncMaximizeStateChrome();
        PopupTransitionAnimation.Configure(RecentCidrPopup);
        PopupTransitionAnimation.Configure(SubnetCalculatorPopup);
        PopupTransitionAnimation.Configure(LiquidContextPopup);
        AttachToolArrowHover(btnTcpPortTester, arrowTcpPortTesterTx);
        AttachToolArrowHover(btnDiagnostics, arrowDiagnosticsTx);
        _scanSelectAllCheckBox = dgScanResults.Columns
            .OfType<DataGridTemplateColumn>()
            .Select(column => column.Header)
            .OfType<CheckBox>()
            .FirstOrDefault();

        _ouiVendorLookupService = new OuiVendorLookupService();
        _deviceDiscoveryService = new DeviceDiscoveryService(_ouiVendorLookupService);
        _appSettings = AppSettingsService.Load();
        DepartmentService.DefaultLabel = string.IsNullOrWhiteSpace(_appSettings.DefaultDepartmentLabel)
            ? DepartmentService.BuiltInDefaultDepartment
            : _appSettings.DefaultDepartmentLabel.Trim();
        DeviceTypeService.SetActiveUnclassifiedLabel(_appSettings.DefaultDeviceTypeLabel);
        try { new DataBackupService().EnsureDataFolders(); } catch { }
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
        ScanColumnVisibilityPopup.Closed += (_, _) => _lastScanColumnPopupClosedTick = Environment.TickCount64;
        DataGridColumnManager.ApplySavedVisibility(dgScanResults, ScanResultsGridKey, LockedScanColumns);
        DataGridColumnManager.AttachHeaderContextMenu(
            dgScanResults,
            ScanResultsGridKey,
            OpenScanColumnVisibilityPopup,
            LockedScanColumns);
        cboScanStatusFilter.ItemsSource = new[]
        {
            "Tất cả trạng thái", "Online", "Timed out", "No reply", "Error", "Chưa có Hostname", "Có Hostname"
        };
        cboScanStatusFilter.SelectedIndex = 0;
        cboScanIpSort.SelectedIndex = 0;
        txtTimeoutMs.Text = _appSettings.DefaultTimeoutMs.ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = _appSettings.DefaultConcurrency.ToString(CultureInfo.InvariantCulture);
        dgScanResults.RowHeight = _appSettings.CompactDataGrid ? 32 : 38;

        btnStartScan.IsEnabled = true;
        InfrastructureManagementPage.OpenInDeviceProfileRequested += async device =>
            await NavigateToDeviceProfileAsync(device);
        InfrastructureManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();
        DeviceManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();

        _watchlistMonitor.AlertRaised += OnWatchlistAlertRaised;
        _watchlistMonitor.SummaryUpdated += OnWatchlistSummaryUpdated;
        _watchlistMonitor.Configure(
            _appSettings.WatchlistEnabled,
            _appSettings.WatchlistIntervalSeconds,
            _appSettings.WatchlistFailureThreshold);
        btnStopScan.IsEnabled = false;
        btnExportCsv.IsEnabled = false;
        btnStopSelectedPing.IsEnabled = false;
        UpdateScanSelectionActions();
        DiscoveryOptions_Changed(this, new RoutedEventArgs());
        ThemeService.ThemeChanged += OnGlobalThemeChanged;
        Closed += (_, _) =>
        {
            ThemeService.ThemeChanged -= OnGlobalThemeChanged;
            DashboardPage?.Shutdown();
        };
        DashboardPage.Initialize(_watchlistMonitor, () => _appSettings);
        DashboardPage.OpenDeviceRequested += async dev => await NavigateToDeviceProfileAsync(dev);
        DashboardPage.OpenHardwareRequested += async dev => await NavigateToHardwareAsync(dev);
        DashboardPage.NavigateToScanRequested += () => BtnNavigateScan_Click(this, new RoutedEventArgs());
        DashboardPage.NavigateToScanWithCidrRequested += cidr =>
        {
            txtScanCidr.Text = cidr;
            BtnNavigateScan_Click(this, new RoutedEventArgs());
        };
        DashboardPage.NavigateToDeviceManagementRequested += () => BtnNavigateDeviceManager_Click(this, new RoutedEventArgs());
        DashboardPage.OpenSettingsRequested += () => BtnSettings_Click(this, new RoutedEventArgs());
        HardwareInventoryPage.OpenDeviceProfileRequested += async dev => await NavigateToDeviceProfileAsync(dev);
        DeviceManagementPage.OpenHardwareRequested += async dev => await NavigateToHardwareAsync(dev);
        ApplyCurrentTheme();
        BtnNavigateDashboard_Click(this, new RoutedEventArgs());
        Loaded += (_, _) =>
        {
            if (!_appSettings.HasCompletedOnboarding)
            {
                MotionHelper.OpenModal(OnboardingOverlay, OnboardingCard);
            }
        };
    }

    private void BtnChecklist_Click(object sender, RoutedEventArgs e)
    {
        var window = new ChecklistWindow(_appSettings) { Owner = this };
        window.SettingsUpdated += updated => _appSettings = updated.Clone();
        window.RequestShowOnboarding += () => MotionHelper.OpenModal(OnboardingOverlay, OnboardingCard);
        window.Show();
    }

    private void MarkOnboardingCompleted()
    {
        if (!_appSettings.HasCompletedOnboarding)
        {
            _appSettings.HasCompletedOnboarding = true;
            try { AppSettingsService.Save(_appSettings); } catch { }
        }
    }

    private void BtnOnboardingStart_Click(object sender, RoutedEventArgs e)
    {
        MarkOnboardingCompleted();
        MotionHelper.CloseModal(OnboardingOverlay, OnboardingCard);
    }

    private void BtnOnboardingOpenChecklist_Click(object sender, RoutedEventArgs e)
    {
        MarkOnboardingCompleted();
        MotionHelper.CloseModal(OnboardingOverlay, OnboardingCard);
        BtnChecklist_Click(sender, e);
    }

    private void BtnOnboardingLater_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.CloseModal(OnboardingOverlay, OnboardingCard);
    }

    private void OnboardingOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == OnboardingOverlay)
        {
            MotionHelper.CloseModal(OnboardingOverlay, OnboardingCard);
        }
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            // Đăng ký hook TRƯỚC WindowChrome để WM_NCHITTEST trả về HTMAXBUTTON (9) cho Snap Layouts Win 11.
            source.AddHook(CaptionWndProc);
        }

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 38,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(1),
            UseAeroCaptionButtons = false
        });
        SyncMaximizeStateChrome();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        SyncMaximizeStateChrome();
    }

    private void SyncMaximizeStateChrome()
    {
        if (WindowRoot is null || CaptionMaxRestoreGlyph is null)
        {
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            Thickness border = SystemParameters.WindowResizeBorderThickness;
            WindowRoot.Margin = new Thickness(
                Math.Max(7, border.Left + 3),
                Math.Max(7, border.Top + 3),
                Math.Max(7, border.Right + 3),
                Math.Max(7, border.Bottom + 3));
            CaptionMaxRestoreGlyph.Data = Geometry.Parse("M 0,2.5 L 6.5,2.5 L 6.5,9 L 0,9 Z M 2.5,2.5 L 2.5,0 L 9,0 L 9,6.5 L 6.5,6.5");
        }
        else
        {
            WindowRoot.Margin = new Thickness(0);
            CaptionMaxRestoreGlyph.Data = Geometry.Parse("M 0,0 L 9,0 L 9,9 L 0,9 Z");
        }
    }

    private void BtnCaptionMinimize_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(this);

    private void BtnCaptionMaxRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void BtnCaptionClose_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.CloseWindow(this);

    private IntPtr CaptionWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        const int WM_NCLBUTTONDOWN = 0x00A1;
        const int WM_NCLBUTTONUP = 0x00A2;
        const int WM_NCMOUSELEAVE = 0x02A2;
        const int HTMAXBUTTON = 9;

        if (msg == WM_NCHITTEST && btnCaptionMaxRestore is not null && btnCaptionMaxRestore.IsVisible)
        {
            long lp = lParam.ToInt64();
            int screenX = unchecked((short)(lp & 0xFFFF));
            int screenY = unchecked((short)((lp >> 16) & 0xFFFF));
            try
            {
                Point ptInButton = btnCaptionMaxRestore.PointFromScreen(new Point(screenX, screenY));
                Rect bounds = new(0, 0, btnCaptionMaxRestore.ActualWidth, btnCaptionMaxRestore.ActualHeight);
                if (bounds.Contains(ptInButton))
                {
                    btnCaptionMaxRestore.Tag = "Win11Hover";
                    handled = true;
                    return new IntPtr(HTMAXBUTTON);
                }
            }
            catch
            {
                // Visual might not be connected yet.
            }

            if (btnCaptionMaxRestore.Tag as string == "Win11Hover")
            {
                btnCaptionMaxRestore.Tag = null;
            }
        }
        else if (msg == WM_NCMOUSELEAVE && btnCaptionMaxRestore is not null)
        {
            btnCaptionMaxRestore.Tag = null;
        }
        else if (msg == WM_NCLBUTTONDOWN && wParam.ToInt32() == HTMAXBUTTON)
        {
            handled = true;
            return IntPtr.Zero;
        }
        else if (msg == WM_NCLBUTTONUP && wParam.ToInt32() == HTMAXBUTTON)
        {
            handled = true;
            BtnCaptionMaxRestore_Click(this, new RoutedEventArgs());
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    private bool FilterScanResult(object item)
    {
        if (item is not HostScanResult result) return false;
        string query = txtScanResultsFilter?.Text?.Trim() ?? string.Empty;
        string ouiQuery = txtOuiVendorFilter?.Text?.Trim() ?? string.Empty;
        string selectedStatus = cboScanStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";
        if (selectedStatus == "Chưa có Hostname")
        {
            if (!string.IsNullOrWhiteSpace(result.Hostname) && result.Hostname != "—")
                return false;
        }
        else if (selectedStatus == "Có Hostname")
        {
            if (string.IsNullOrWhiteSpace(result.Hostname) || result.Hostname == "—")
                return false;
        }
        else if (selectedStatus != "Tất cả trạng thái" &&
                 !string.Equals(result.Status, selectedStatus, StringComparison.OrdinalIgnoreCase))
            return false;
        if (ouiQuery.Length > 0 && !ContainsFilterValue(result.Manufacturer, ouiQuery))
            return false;
        if (query.Length == 0) return true;

        return ContainsFilterValue(result.IpAddress, query) ||
               ContainsFilterValue(result.Status, query) ||
               ContainsFilterValue(result.Hostname, query) ||
               SearchMatchHelper.MatchesMac(result.MacAddress, query) ||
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
        if (_scanFilterDebounceTimer is null)
        {
            _scanFilterDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _scanFilterDebounceTimer.Tick += (_, _) =>
            {
                _scanFilterDebounceTimer.Stop();
                _scanResultsView?.Refresh();
                UpdateScanVisibleCount();
                UpdateScanSelectionActions();
            };
        }

        _scanFilterDebounceTimer.Stop();
        _scanFilterDebounceTimer.Start();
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

        brdRecentCidrPopup.Width = Math.Max(220, txtScanCidr.ActualWidth);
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
        if (btnOpenScanInProfile is not null)
            btnOpenScanInProfile.IsEnabled = selectedCount > 0;
        if (btnStopSelectedPing is not null)
            btnStopSelectedPing.IsEnabled = _selectedPingCancellationTokenSource is not null;

        if (pnlScanBatchSelectionBar is not null)
        {
            bool showBatchBar = selectedCount > 0 || _selectedPingCancellationTokenSource is not null;
            if (showBatchBar && pnlScanBatchSelectionBar.Visibility != Visibility.Visible)
            {
                pnlScanBatchSelectionBar.Visibility = Visibility.Visible;
                MotionHelper.SlideFadeIn(pnlScanBatchSelectionBar, offsetX: 0, offsetY: -6, fromOpacity: 0, duration: TimeSpan.FromMilliseconds(160));
            }
            else if (!showBatchBar && pnlScanBatchSelectionBar.Visibility == Visibility.Visible)
            {
                pnlScanBatchSelectionBar.Visibility = Visibility.Collapsed;
            }
        }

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
        InfrastructureManagementPage.OpenInDeviceProfileRequested += async device =>
            await NavigateToDeviceProfileAsync(device);
        InfrastructureManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();
        DeviceManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();

        _watchlistMonitor.AlertRaised += OnWatchlistAlertRaised;
        _watchlistMonitor.SummaryUpdated += OnWatchlistSummaryUpdated;
        _watchlistMonitor.Configure(
            _appSettings.WatchlistEnabled,
            _appSettings.WatchlistIntervalSeconds,
            _appSettings.WatchlistFailureThreshold);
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

        _contextMenuPreviousBackdropVisibility = GlobalModalHost.Visibility;

        // Chỉ phủ tint nhẹ trên cùng lớp backdrop duy nhất.
        GlobalModalHost.IsHitTestVisible = _hostedModalStack.Count > 0;
        GlobalModalHost.Visibility = Visibility.Visible;
        MotionHelper.Fade(GlobalModalHost, 1.0, TimeSpan.FromMilliseconds(150));
        _contextMenuBackdropApplied = true;
    }

    private void LiquidContextPopup_Closed(object? sender, EventArgs e)
    {
        if (!_contextMenuBackdropApplied)
        {
            return;
        }

        if (_contextMenuPreviousBackdropVisibility == Visibility.Collapsed && _hostedModalStack.Count == 0)
        {
            MotionHelper.Fade(GlobalModalHost, 0.0, TimeSpan.FromMilliseconds(150),
                () => GlobalModalHost.Visibility = Visibility.Collapsed);
        }
        else
        {
            GlobalModalHost.Visibility = _contextMenuPreviousBackdropVisibility;
        }
        _contextMenuBackdropApplied = false;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (LiquidContextPopup.IsOpen)
            {
                PopupTransitionAnimation.Close(LiquidContextPopup);
                e.Handled = true;
                return;
            }

            if (SubnetCalculatorPopup.IsOpen)
            {
                PopupTransitionAnimation.Close(SubnetCalculatorPopup);
                e.Handled = true;
                return;
            }
        }

        if (_appSettings?.Shortcuts is null || _appSettings.Shortcuts.Count == 0)
        {
            return;
        }

        // Cho phép gõ chữ bình thường trong TextBox nếu không giữ Ctrl/Alt (trừ F-keys như F5)
        if (Keyboard.FocusedElement is TextBox &&
            Keyboard.Modifiers == ModifierKeys.None &&
            !(e.Key >= Key.F1 && e.Key <= Key.F12))
        {
            return;
        }

        if (MatchesShortcut("NavScan", e))
        {
            BtnNavigateScan_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("NavInfrastructure", e))
        {
            BtnNavigateInfrastructure_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("NavDeviceProfile", e))
        {
            BtnNavigateDeviceManager_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("NavHardware", e))
        {
            BtnNavigateHardware_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("StartOrStopScan", e))
        {
            if (btnStopScan.IsEnabled) BtnStopScan_Click(this, new RoutedEventArgs());
            else if (btnStartScan.IsEnabled) BtnStartScan_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("FocusSearch", e))
        {
            if (InfrastructureManagementPage.Visibility == Visibility.Visible)
                InfrastructureManagementPage.FocusSearchBox();
            else if (DeviceManagementPage.Visibility == Visibility.Visible)
                DeviceManagementPage.FocusSearchBox();
            else if (HardwareInventoryPage.Visibility == Visibility.Visible)
                HardwareInventoryPage.FocusSearchBox();
            else
            {
                txtScanResultsFilter.Focus();
                txtScanResultsFilter.SelectAll();
            }
            e.Handled = true;
        }
        else if (MatchesShortcut("QuickSave", e))
        {
            if (InfrastructureManagementPage.Visibility == Visibility.Visible)
                InfrastructureManagementPage.TriggerQuickSave();
            else if (DeviceManagementPage.Visibility == Visibility.Visible)
                DeviceManagementPage.TriggerQuickSave();
            else if (HardwareInventoryPage.Visibility == Visibility.Visible)
                HardwareInventoryPage.TriggerQuickSave();
            e.Handled = true;
        }
        else if (MatchesShortcut("OpenDiagram3D", e))
        {
            if (InfrastructureManagementPage.Visibility != Visibility.Visible)
                BtnNavigateInfrastructure_Click(this, new RoutedEventArgs());
            InfrastructureManagementPage.TriggerOpenDiagram3D();
            e.Handled = true;
        }
        else if (MatchesShortcut("OpenPortTester", e))
        {
            BtnTcpPortTester_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("OpenDiagnostics", e))
        {
            BtnDiagnostics_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (MatchesShortcut("OpenSettings", e))
        {
            BtnSettings_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private bool MatchesShortcut(string actionId, KeyEventArgs e) =>
        _appSettings.Shortcuts.TryGetValue(actionId, out string? gesture) &&
        ShortcutGestureHelper.Matches(e, gesture);

    private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;

        ClosePopupIfOutside(RecentCidrPopup, source, btnRecentCidrPopup);
        ClosePopupIfOutside(SubnetCalculatorPopup, source);
        ClosePopupIfOutside(LiquidContextPopup, source);
    }

    private void MainWindow_Deactivated(object? sender, EventArgs e)
    {
        PopupTransitionAnimation.Close(RecentCidrPopup);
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

        const double compactBreakpoint = 760;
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

        if (SubnetCalculatorPopup.IsOpen)
        {
            SubnetCalculatorPopup.HorizontalOffset = Math.Max(16, MainContentRoot.ActualWidth - 440);
        }
    }

    private void BtnCloseSubnetPopup_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
    }

    private void OpenSubnetCalculatorPopup()
    {
        SubnetCalculatorPopup.HorizontalOffset = Math.Max(16, MainContentRoot.ActualWidth - 440);
        SubnetCalculatorPopup.VerticalOffset = 16;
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
    /// Mở hộp thoại cài đặt; phủ backdrop tối đồng bộ (không blur) lên toàn bộ cửa sổ chính kể cả Sidebar.
    /// </summary>
    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        var settingsWindow = new SettingsWindow(_appSettings)
        {
            Owner = this
        };

        Visibility previousBackdropVisibility = GlobalModalHost.Visibility;
        GlobalModalHost.IsHitTestVisible = false;
        GlobalModalHost.Visibility = Visibility.Visible;
        MotionHelper.Fade(GlobalModalHost, 1.0, TimeSpan.FromMilliseconds(150));

        bool saved = false;
        bool themeChanged = false;
        try
        {
            if (settingsWindow.ShowDialog() == true)
            {
                saved = true;
                themeChanged =
                    !string.Equals(_appSettings.ThemeMode, settingsWindow.UpdatedSettings.ThemeMode, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(_appSettings.CustomBackgroundHex, settingsWindow.UpdatedSettings.CustomBackgroundHex, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(_appSettings.CustomSurfaceHex, settingsWindow.UpdatedSettings.CustomSurfaceHex, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(_appSettings.CustomAccentHex, settingsWindow.UpdatedSettings.CustomAccentHex, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(_appSettings.CustomTextHex, settingsWindow.UpdatedSettings.CustomTextHex, StringComparison.OrdinalIgnoreCase);

                _appSettings = settingsWindow.UpdatedSettings.Clone();
            }
        }
        finally
        {
            if (previousBackdropVisibility == Visibility.Collapsed && _hostedModalStack.Count == 0)
            {
                GlobalModalHost.BeginAnimation(UIElement.OpacityProperty, null);
                GlobalModalHost.Opacity = 0;
                GlobalModalHost.Visibility = Visibility.Collapsed;
            }
            else
            {
                GlobalModalHost.Visibility = previousBackdropVisibility;
            }
        }

        if (saved)
        {
            // Áp dụng SAU khi gỡ Backdrop để Snapshot Cross-Fade chụp khung hình sắc nét
            // của theme cũ rồi chuyển dần mượt mà sang theme mới.
            ApplyAppSettings(animateTheme: themeChanged);
        }
    }

    private readonly List<FrameworkElement> _hostedModalStack = new();

    /// <summary>
    /// Đưa một modal overlay vào GlobalModalHost duy nhất của MainWindow để toàn cửa sổ
    /// (Thanh tiêu đề + Sidebar + Nội dung) dùng chung đúng 1 lớp backdrop và 1 animation.
    /// </summary>
    public void ShowHostedModal(FrameworkElement overlay, FrameworkElement card)
    {
        if (!ReferenceEquals(overlay.Parent, GlobalModalHost))
        {
            if (overlay.Parent is Panel oldPanel)
            {
                oldPanel.Children.Remove(overlay);
            }
            Grid.SetRow(overlay, 0);
            Grid.SetRowSpan(overlay, 1);
            Grid.SetColumn(overlay, 0);
            Grid.SetColumnSpan(overlay, 1);
            GlobalModalHost.Children.Add(overlay);
        }

        bool wasEmpty = _hostedModalStack.Count == 0;
        _hostedModalStack.Remove(overlay);
        _hostedModalStack.Add(overlay);
        Panel.SetZIndex(overlay, _hostedModalStack.Count);

        GlobalModalHost.IsHitTestVisible = true;
        overlay.Visibility = Visibility.Visible;
        overlay.Opacity = 1;

        if (wasEmpty)
        {
            MotionHelper.OpenModal(GlobalModalHost, card);
        }
        else
        {
            MotionHelper.OpenModal(overlay, card);
        }
    }

    public void HideHostedModal(FrameworkElement overlay, FrameworkElement card, Action? afterClosed = null)
    {
        _hostedModalStack.Remove(overlay);
        if (_hostedModalStack.Count == 0)
        {
            MotionHelper.CloseModal(GlobalModalHost, card, () =>
            {
                overlay.Visibility = Visibility.Collapsed;
                GlobalModalHost.IsHitTestVisible = false;
                afterClosed?.Invoke();
            });
        }
        else
        {
            MotionHelper.CloseModal(overlay, card, () =>
            {
                overlay.Visibility = Visibility.Collapsed;
                afterClosed?.Invoke();
            });
        }
    }

    /// <summary>
    /// Mở TCP Port Tester dưới dạng cửa sổ độc lập không chặn thao tác với cửa sổ chính.
    /// </summary>
    private async void BtnNavigateDashboard_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        DashboardPage.Visibility = Visibility.Visible;
        SetActiveNavigation("dashboard");
        await DashboardPage.RefreshAsync(forceReload: false);
    }

    private void BtnNavigateScan_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Visible;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        SetActiveNavigation("scan");
        MotionHelper.SlideFadeIn(MainContentRoot, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));
    }

    private async void BtnNavigateInventory_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Visible;
        SetActiveNavigation("inventory");
        MotionHelper.SlideFadeIn(DeviceInventoryPage, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));

        await DeviceInventoryPage.ReloadFromStorageAsync();
    }

    private async void BtnNavigateInfrastructure_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Visible;
        InfrastructureManagementPage.SetPageActive(true);
        SetActiveNavigation("infrastructure");
        MotionHelper.SlideFadeIn(InfrastructureManagementPage, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));

        // Đưa I/O đọc JSON ra worker thread, không giữ UI khi mở trang quản lý hạ tầng.
        await InfrastructureManagementPage.RefreshFromStorageAsync();
    }

    private async void BtnNavigateDeviceManager_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Visible;
        MotionHelper.SlideFadeIn(DeviceManagementPage, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));
        SetActiveNavigation("devicemanager");

        await DeviceManagementPage.ReloadFromStorageAsync();
    }

    private async void BtnNavigateHardware_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Visible;
        MotionHelper.SlideFadeIn(HardwareInventoryPage, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));
        SetActiveNavigation("hardware");

        await HardwareInventoryPage.RefreshAsync(forceReload: false);
    }

    private async Task NavigateToHardwareAsync(InventoryDevice device)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        DashboardPage.Visibility = Visibility.Collapsed;
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Visible;
        MotionHelper.SlideFadeIn(HardwareInventoryPage, offsetX: 10, offsetY: 0, fromOpacity: 0.25, duration: TimeSpan.FromMilliseconds(180));
        SetActiveNavigation("hardware");

        await HardwareInventoryPage.SelectDeviceAsync(device.DeviceId);
    }

    private async Task NavigateToDeviceProfileAsync(InventoryDevice device)
    {
        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Collapsed;
        DashboardPage.Visibility = Visibility.Collapsed;
        HardwareInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Visible;
        SetActiveNavigation("devicemanager");

        await DeviceManagementPage.ReloadFromStorageAsync(forceReload: true);
        DeviceManagementPage.SelectDevice(device.DeviceId, device.IpAddress);
    }

    private async void ContextWolScan_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(LiquidContextPopup);
        HostScanResult? selected = dgScanResults.SelectedItems.OfType<HostScanResult>().FirstOrDefault();
        if (selected is null) return;

        string? cidr = string.IsNullOrWhiteSpace(_lastScanCidr) ? null : NormalizeNetworkCidr(_lastScanCidr);
        var service = new NetworkDiagnosticsService();
        WolSendResult result = await service.SendWakeOnLanAsync(selected.MacAddress, cidr);
        if (!result.Success)
        {
            new WolErrorWindow($"{selected.Hostname} ({selected.IpAddress})", result.ErrorMessage, result.Hint)
            {
                Owner = this
            }.ShowDialog();
            return;
        }

        ToastHost.Show("Đã gửi Magic Packet (WoL)", $"Gửi tới {selected.MacAddress} qua {result.TargetEndpoint}.", ToastKind.Success);
    }

    private void ContextDiagnosticsScan_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(LiquidContextPopup);
        HostScanResult? selected = dgScanResults.SelectedItems.OfType<HostScanResult>().FirstOrDefault();
        string? mac = selected is null || selected.MacAddress == "—" ? null : selected.MacAddress;
        new NetworkDiagnosticsWindow(selected?.IpAddress, mac) { Owner = this }.Show();
    }

    private async void BtnOpenScanInProfile_Click(object sender, RoutedEventArgs e) =>
        await OpenSelectedScanResultInProfileAsync();

    private async void ContextOpenDeviceProfile_Click(object sender, RoutedEventArgs e)
    {
        PopupTransitionAnimation.Close(LiquidContextPopup);
        await OpenSelectedScanResultInProfileAsync();
    }

    private async Task OpenSelectedScanResultInProfileAsync()
    {
        HostScanResult? selected = dgScanResults.SelectedItems.OfType<HostScanResult>().FirstOrDefault();
        if (selected is null)
        {
            return;
        }

        PopupTransitionAnimation.Close(SubnetCalculatorPopup);
        MainContentRoot.Visibility = Visibility.Collapsed;
        DashboardPage.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.Visibility = Visibility.Collapsed;
        InfrastructureManagementPage.SetPageActive(false);
        DeviceManagementPage.Visibility = Visibility.Visible;
        SetActiveNavigation("devicemanager");

        string? cidr = string.IsNullOrWhiteSpace(_lastScanCidr)
            ? (string.IsNullOrWhiteSpace(txtScanCidr.Text) ? null : NormalizeNetworkCidr(txtScanCidr.Text))
            : NormalizeNetworkCidr(_lastScanCidr);

        await DeviceManagementPage.OpenOrPrefillFromScanResultAsync(selected, cidr);
    }

    private void SetActiveNavigation(string selectedPage)
    {
        btnNavigateDashboard.Tag = selectedPage == "dashboard" ? "Active" : "Inactive";
        btnNavigateScan.Tag = selectedPage == "scan" ? "Active" : "Inactive";
        btnNavigateInventory.Tag = selectedPage == "inventory" ? "Active" : "Inactive";
        btnNavigateInfrastructure.Tag = selectedPage == "infrastructure" ? "Active" : "Inactive";
        btnNavigateDeviceManager.Tag = selectedPage == "devicemanager" ? "Active" : "Inactive";
        btnNavigateHardware.Tag = selectedPage == "hardware" ? "Active" : "Inactive";

        Button activeBtn = selectedPage switch
        {
            "dashboard" => btnNavigateDashboard,
            "inventory" => btnNavigateInventory,
            "infrastructure" => btnNavigateInfrastructure,
            "devicemanager" => btnNavigateDeviceManager,
            "hardware" => btnNavigateHardware,
            _ => btnNavigateScan
        };

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (NavButtonsHost is null || NavActiveIndicatorTransform is null || activeBtn.Visibility != Visibility.Visible) return;
            Point pos = activeBtn.TranslatePoint(new Point(0, 0), NavButtonsHost);
            double targetY = pos.Y;
            if (MotionHelper.IsAnimationEnabled)
            {
                NavActiveIndicatorTransform.BeginAnimation(
                    TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(targetY, TimeSpan.FromMilliseconds(200))
                    {
                        EasingFunction = MotionHelper.EaseOut()
                    },
                    System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
            }
            else
            {
                NavActiveIndicatorTransform.Y = targetY;
            }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static void AttachToolArrowHover(Button button, TranslateTransform arrowTransform)
    {
        button.MouseEnter += (_, _) =>
        {
            if (!MotionHelper.IsAnimationEnabled) return;
            arrowTransform.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(2, MotionHelper.Fast) { EasingFunction = MotionHelper.EaseOut() },
                System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
            arrowTransform.BeginAnimation(TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(-2, MotionHelper.Fast) { EasingFunction = MotionHelper.EaseOut() },
                System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        };
        button.MouseLeave += (_, _) =>
        {
            if (!MotionHelper.IsAnimationEnabled) return;
            arrowTransform.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, MotionHelper.Fast) { EasingFunction = MotionHelper.EaseOut() },
                System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
            arrowTransform.BeginAnimation(TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, MotionHelper.Fast) { EasingFunction = MotionHelper.EaseOut() },
                System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        };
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

    private void BtnDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var diagnosticsWindow = new NetworkDiagnosticsWindow
        {
            Owner = this
        };
        diagnosticsWindow.Show();
    }

    private void ApplyAppSettings(bool animateTheme = false)
    {
        txtTimeoutMs.Text = _appSettings.DefaultTimeoutMs.ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = _appSettings.DefaultConcurrency.ToString(CultureInfo.InvariantCulture);
        dgScanResults.RowHeight = _appSettings.CompactDataGrid ? 32 : 38;
        _watchlistMonitor.Configure(
            _appSettings.WatchlistEnabled,
            _appSettings.WatchlistIntervalSeconds,
            _appSettings.WatchlistFailureThreshold);
        ToastHost.DefaultAnimationStyle = string.IsNullOrWhiteSpace(_appSettings.ToastAnimationStyle)
            ? ToastHost.PresetOvershootPop
            : _appSettings.ToastAnimationStyle;
        ApplyCurrentTheme(animateTheme);
        if (DashboardPage is not null)
        {
            _ = DashboardPage.RefreshAsync(forceReload: true);
        }
    }

    private void ApplyCurrentTheme(bool animateTheme = false)
    {
        if (animateTheme && WindowRoot is not null && ThemeCrossFadeOverlay is not null)
        {
            MotionHelper.RunThemeCrossFade(
                WindowRoot,
                ThemeCrossFadeOverlay,
                () => ThemeService.ApplyGlobalTheme(_appSettings),
                durationMs: 280);
        }
        else
        {
            ThemeService.ApplyGlobalTheme(_appSettings);
        }
    }

    private void OnGlobalThemeChanged(ThemePalette p)
    {
        ApplyThemePalette(p);
    }

    private void ApplyThemePalette(ThemePalette p)
    {
        if (DashboardPage is not null)
        {
            ThemeService.ApplyToResources(DashboardPage.Resources, p);
            DashboardPage.RefreshThemeBrushes();
        }
        if (HardwareInventoryPage is not null)
        {
            ThemeService.ApplyToResources(HardwareInventoryPage.Resources, p);
            HardwareInventoryPage.RefreshThemeBrushes();
        }
        if (InfrastructureManagementPage is not null) ThemeService.ApplyToResources(InfrastructureManagementPage.Resources, p);
        if (DeviceManagementPage is not null) ThemeService.ApplyToResources(DeviceManagementPage.Resources, p);
        if (DeviceInventoryPage is not null) ThemeService.ApplyToResources(DeviceInventoryPage.Resources, p);

        if (AmbientBackgroundLayer is not null)
        {
            var bgGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            bgGrad.GradientStops.Add(new GradientStop(p.BgGradStart, 0.0));
            bgGrad.GradientStops.Add(new GradientStop(p.BgGradMid, 0.48));
            bgGrad.GradientStops.Add(new GradientStop(p.BgGradEnd, 1.0));
            AmbientBackgroundLayer.Background = bgGrad;
        }

        if (CustomCaptionBar is not null)
        {
            CustomCaptionBar.Background = new SolidColorBrush(p.CaptionBarBg);
            CustomCaptionBar.BorderBrush = new SolidColorBrush(p.CaptionBarBorder);
        }
    }

    private void OnWatchlistAlertRaised(WatchlistAlertEvent evt)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (evt.Kind == WatchlistEventKind.OfflineAlert)
            {
                ToastHost.Show(
                    "Mất kết nối thiết bị trọng yếu",
                    $"{evt.Hostname} ({evt.IpAddress}) không phản hồi {evt.ConsecutiveFailures} lần liên tiếp.",
                    ToastKind.Error,
                    details: $"Thiết bị: {evt.Hostname} ({evt.DeviceType})\nIP: {evt.IpAddress}\nThời điểm phát hiện: {evt.Timestamp:HH:mm:ss dd/MM/yyyy}",
                    onViewDetails: async () => await NavigateToDeviceProfileAsync(new InventoryDevice
                    {
                        DeviceId = evt.DeviceId,
                        IpAddress = evt.IpAddress
                    }),
                    durationSeconds: 10);
            }
            else
            {
                ToastHost.Show(
                    "Thiết bị trọng yếu đã có mạng lại",
                    $"{evt.Hostname} ({evt.IpAddress}) đã phản hồi ({evt.RttMs ?? 0} ms).",
                    ToastKind.Success,
                    durationSeconds: 6);
            }
        }));
    }

    private void OnWatchlistSummaryUpdated(WatchlistSummary summary)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (lblWatchlistStatus is null || dotWatchlistStatus is null) return;
            if (!summary.IsEnabled)
            {
                lblWatchlistStatus.Text = "Giám sát: Đang tắt";
                dotWatchlistStatus.Fill = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                dotWatchlistStatus.BeginAnimation(UIElement.OpacityProperty, null);
                dotWatchlistStatus.Opacity = 1;
                return;
            }

            if (summary.OfflineCount > 0)
            {
                lblWatchlistStatus.Text = $"Cảnh báo: {summary.OfflineCount}/{summary.TotalWatchlisted} rớt";
                dotWatchlistStatus.Fill = new SolidColorBrush(Color.FromRgb(225, 29, 72));
                if (MotionHelper.IsAnimationEnabled)
                {
                    dotWatchlistStatus.BeginAnimation(UIElement.OpacityProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(900))
                        {
                            AutoReverse = true,
                            RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
                        });
                }
            }
            else
            {
                dotWatchlistStatus.BeginAnimation(UIElement.OpacityProperty, null);
                dotWatchlistStatus.Opacity = 1;
                lblWatchlistStatus.Text = $"Giám sát: {summary.OnlineCount}/{summary.TotalWatchlisted} Online";
                dotWatchlistStatus.Fill = new SolidColorBrush(Color.FromRgb(5, 150, 105));
            }
        }));
    }

    private async void BtnWatchlistStatus_Click(object sender, RoutedEventArgs e)
    {
        if (!_appSettings.WatchlistEnabled)
        {
            ToastHost.Show("Giám sát tự động đang tắt", "Vào Cài đặt → Quét mạng để bật Watchlist Auto-Ping.", ToastKind.Info);
            return;
        }

        MotionHelper.StartSpin(WatchlistRefreshIcon);
        try
        {
            await _watchlistMonitor.RunCycleOnceAsync();
        }
        finally
        {
            MotionHelper.StopSpin(WatchlistRefreshIcon);
        }
        WatchlistSummary summary = _watchlistMonitor.GetSummary();
        IReadOnlyList<WatchlistStateSnapshot> states = _watchlistMonitor.GetStatesSnapshot();
        string details = states.Count == 0
            ? "Chưa có thiết bị nào được gắn ★ Watchlist. Chuột phải vào thiết bị ở Quản lý hạ tầng hoặc tích ★ trong Hồ sơ thiết bị."
            : string.Join("\n", states.Select(s =>
                $"{(s.AlertActive ? "✖ RỚT" : s.IsOnline == true ? "✔ ONLINE" : "…")}  {s.Hostname} ({s.IpAddress}) {(s.LastRttMs.HasValue ? $"— {s.LastRttMs} ms" : string.Empty)}"));

        ToastHost.Show(
            summary.OfflineCount > 0 ? $"Watchlist: {summary.OfflineCount} thiết bị mất kết nối" : $"Watchlist: {summary.OnlineCount}/{summary.TotalWatchlisted} Online",
            summary.TotalWatchlisted == 0 ? "Chưa đánh dấu thiết bị trọng yếu nào." : "Bấm Xem chi tiết để xem danh sách trạng thái.",
            summary.OfflineCount > 0 ? ToastKind.Error : ToastKind.Info,
            details: details);
    }

    protected override void OnClosed(EventArgs e)
    {
        _watchlistMonitor.Dispose();
        base.OnClosed(e);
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
        InfrastructureManagementPage.OpenInDeviceProfileRequested += async device =>
            await NavigateToDeviceProfileAsync(device);
        InfrastructureManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();
        DeviceManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();

        _watchlistMonitor.AlertRaised += OnWatchlistAlertRaised;
        _watchlistMonitor.SummaryUpdated += OnWatchlistSummaryUpdated;
        _watchlistMonitor.Configure(
            _appSettings.WatchlistEnabled,
            _appSettings.WatchlistIntervalSeconds,
            _appSettings.WatchlistFailureThreshold);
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

        CloseLiquidContextPopup();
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
        InfrastructureManagementPage.OpenInDeviceProfileRequested += async device =>
            await NavigateToDeviceProfileAsync(device);
        InfrastructureManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();
        DeviceManagementPage.WatchlistUpdated += async () =>
            await _watchlistMonitor.RunCycleOnceAsync();

        _watchlistMonitor.AlertRaised += OnWatchlistAlertRaised;
        _watchlistMonitor.SummaryUpdated += OnWatchlistSummaryUpdated;
        _watchlistMonitor.Configure(
            _appSettings.WatchlistEnabled,
            _appSettings.WatchlistIntervalSeconds,
            _appSettings.WatchlistFailureThreshold);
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
    private const string ScanResultsGridKey = "ScanResults";
    private long _lastScanColumnPopupClosedTick;
    private static readonly HashSet<string> LockedScanColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "ĐỊA CHỈ IPV4"
    };

    private void OpenScanColumnVisibilityPopup()
    {
        DataGridColumnManager.PopulatePopupList(
            dgScanResults,
            ScanResultsGridKey,
            pnlScanColumnCheckBoxes,
            txtScanColumnSummary,
            LockedScanColumns);
        PopupTransitionAnimation.Open(ScanColumnVisibilityPopup);
    }

    private void BtnToggleScanColumns_Click(object sender, RoutedEventArgs e)
    {
        if (ScanColumnVisibilityPopup.IsOpen)
        {
            PopupTransitionAnimation.Close(ScanColumnVisibilityPopup);
            return;
        }

        if (Environment.TickCount64 - _lastScanColumnPopupClosedTick < 220)
        {
            return;
        }

        OpenScanColumnVisibilityPopup();
    }

    private void BtnShowAllScanColumns_Click(object sender, RoutedEventArgs e)
    {
        DataGridColumnManager.ShowAllColumns(
            dgScanResults,
            ScanResultsGridKey,
            pnlScanColumnCheckBoxes,
            txtScanColumnSummary,
            LockedScanColumns);
    }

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

        HashSet<string> visibleHeaders = DataGridColumnManager.GetVisibleHeaders(dgScanResults);
        var columns = new (string Key, string Label, string? GridHeader, Func<HostScanResult, string?> Getter)[]
        {
            ("IP", "Địa chỉ IPv4", "ĐỊA CHỈ IPV4", r => r.IpAddress),
            ("Status", "Trạng thái", "TRẠNG THÁI", r => r.Status),
            ("PingMs", "Ping (ms)", "PING (MS)", r => r.RoundtripTimeMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            ("TcpRttMs", "TCP RTT (ms)", "TCP RTT (MS)", r => r.TcpResponseTimeMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            ("Hostname", "Hostname", "HOSTNAME", r => r.Hostname),
            ("MAC", "MAC Address", "MAC ADDRESS", r => r.MacAddress),
            ("Manufacturer", "Hãng (OUI)", "HÃNG (OUI)", r => r.Manufacturer),
            ("OpenTcpPorts", "TCP Ports mở", "TCP PORTS MỞ", r => r.OpenTcpPorts),
            ("OpenPortCount", "Số port mở", null, r => r.PortsScanned ? r.OpenPortCount.ToString(CultureInfo.InvariantCulture) : string.Empty),
            ("TcpRespondedCount", "Số port TCP phản hồi", null, r => r.PortsScanned ? r.TcpRespondedCount.ToString(CultureInfo.InvariantCulture) : string.Empty),
            ("TcpTimeoutCount", "Số port timeout", null, r => r.PortsScanned ? r.TcpTimeoutCount.ToString(CultureInfo.InvariantCulture) : string.Empty),
            ("Details", "Chi tiết", "CHI TIẾT", r => r.Details)
        };

        var options = columns
            .Select(c => new CsvExportColumnOption(
                c.Key,
                c.Label,
                c.GridHeader,
                c.GridHeader is null || visibleHeaders.Contains(c.GridHeader),
                c.GridHeader is null))
            .ToList();

        var presets = new List<CsvExportPreset>
        {
            new("Danh sách IP cơ bản", new[] { "IP", "Status", "Hostname", "MAC", "Manufacturer" }),
            new("Kỹ thuật / Port", new[] { "IP", "Status", "PingMs", "TcpRttMs", "Hostname", "MAC", "OpenTcpPorts", "Details" }),
            new("Tất cả cột", columns.Select(c => c.Key).ToList())
        };

        int filteredCount = _scanResultsView.Cast<object>().Count();
        var picker = new CsvExportColumnWindow(
            "Xuất kết quả quét mạng (CSV)",
            ScanResultsGridKey,
            options,
            _scanResults.Count,
            filteredCount,
            presets)
        {
            Owner = this
        };

        if (picker.ShowDialog() != true)
        {
            return;
        }

        var selectedSet = new HashSet<string>(picker.SelectedColumnKeys, StringComparer.OrdinalIgnoreCase);
        var activeColumns = columns.Where(c => selectedSet.Contains(c.Key)).ToList();
        IEnumerable<HostScanResult> sourceRows = picker.ExportFilteredOnly
            ? _scanResultsView.Cast<HostScanResult>()
            : _scanResults;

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
            var rows = new List<string>
            {
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Key)))
            };
            rows.AddRange(sourceRows.Select(item =>
                string.Join(",", activeColumns.Select(c => CsvExportService.EscapeField(c.Getter(item))))));
            File.WriteAllText(saveFileDialog.FileName, string.Join(Environment.NewLine, rows), new System.Text.UTF8Encoding(true));

            int exportedCount = rows.Count - 1;
            string exportedPath = saveFileDialog.FileName;
            ToastHost.Show(
                "Xuất CSV thành công",
                $"Đã xuất {exportedCount:N0} kết quả × {activeColumns.Count} cột ra tệp CSV.",
                ToastKind.Success,
                details: $"Đường dẫn tệp:\n{exportedPath}",
                actionText: "Mở thư mục",
                onAction: () => ToastHost.OpenContainingFolder(exportedPath));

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
