using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private readonly NetworkCalculator _networkCalculator = new();
    private readonly NetworkScanner _networkScanner = new();
    private readonly ObservableCollection<HostScanResult> _scanResults = new();
    private readonly OuiVendorLookupService _ouiVendorLookupService;
    private readonly DeviceDiscoveryService _deviceDiscoveryService;
    private AppSettings _appSettings = new();
    private TcpPortTesterWindow? _tcpPortTesterWindow;
    private bool _isOuiUpdateInProgress;

    // Snapshot để khôi phục hiệu ứng nền sau khi popup Liquid Glass đóng.
    private Effect? _contextMenuPreviousEffect;
    private double _contextMenuPreviousOpacity = 1.0;
    private Visibility _contextMenuPreviousBackdropVisibility = Visibility.Collapsed;
    private bool _contextMenuBackdropApplied;

    // Chỉ có một phiên quét được phép hoạt động tại một thời điểm.
    private CancellationTokenSource? _scanCancellationTokenSource;

    // Lưu cấu hình của lượt quét gần nhất để ghi đầy đủ ngữ cảnh vào CSV.
    private string _lastScanCidr = string.Empty;
    private int _lastTimeoutMs;
    private int _lastMaxConcurrency;

    public MainWindow()
    {
        InitializeComponent();

        _ouiVendorLookupService = new OuiVendorLookupService();
        _deviceDiscoveryService = new DeviceDiscoveryService(_ouiVendorLookupService);
        _appSettings = AppSettingsService.Load();

        dgScanResults.ItemsSource = _scanResults;
        txtTimeoutMs.Text = _appSettings.DefaultTimeoutMs.ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = _appSettings.DefaultConcurrency.ToString(CultureInfo.InvariantCulture);
        dgScanResults.RowHeight = _appSettings.CompactDataGrid ? 32 : 38;

        btnStartScan.IsEnabled = true;
        btnStopScan.IsEnabled = false;
        btnExportCsv.IsEnabled = false;
        DiscoveryOptions_Changed(this, new RoutedEventArgs());
        SetActiveNavigation(inventorySelected: false);
    }

    /// <summary>
    /// Mở menu ngữ cảnh dạng kính khi nhấn chuột phải lên vùng làm việc.
    /// Giữ nguyên menu chỉnh sửa mặc định của Windows khi nhấn phải trong ô nhập liệu.
    /// </summary>
    private void MainContentRoot_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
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

        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            UpdateContextPopupState();
            LiquidContextPopup.IsOpen = true;
        }));
    }

    private void LiquidContextPopup_Opened(object? sender, EventArgs e)
    {
        if (_contextMenuBackdropApplied)
        {
            return;
        }

        _contextMenuPreviousEffect = MainContentRoot.Effect;
        _contextMenuPreviousOpacity = MainContentRoot.Opacity;
        _contextMenuPreviousBackdropVisibility = SettingsBackdrop.Visibility;

        // Làm mờ nội dung của chính cửa sổ ứng dụng phía sau menu; popup nằm ở cửa sổ WPF riêng nên vẫn sắc nét.
        MainContentRoot.Effect = new BlurEffect { Radius = 2.5 };
        MainContentRoot.Opacity = 0.96;
        SettingsBackdrop.Visibility = Visibility.Visible;
        _contextMenuBackdropApplied = true;
    }

    private void LiquidContextPopup_Closed(object? sender, EventArgs e)
    {
        if (!_contextMenuBackdropApplied)
        {
            return;
        }

        MainContentRoot.Effect = _contextMenuPreviousEffect;
        MainContentRoot.Opacity = _contextMenuPreviousOpacity;
        SettingsBackdrop.Visibility = _contextMenuPreviousBackdropVisibility;
        _contextMenuBackdropApplied = false;
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && LiquidContextPopup.IsOpen)
        {
            LiquidContextPopup.IsOpen = false;
            e.Handled = true;
        }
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
        LiquidContextPopup.IsOpen = false;
    }

    private void ContextCalculate_Click(object sender, RoutedEventArgs e)
    {
        CloseLiquidContextPopup();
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
        MainContentRoot.Visibility = Visibility.Visible;
        DeviceInventoryPage.Visibility = Visibility.Collapsed;
        SetActiveNavigation(inventorySelected: false);
    }

    private void BtnNavigateInventory_Click(object sender, RoutedEventArgs e)
    {
        // Hợp nhất dữ liệu quét mới nhất trước khi hiển thị danh mục đã lưu.
        DeviceInventoryPage.RefreshFromScan(_scanResults.ToList());
        MainContentRoot.Visibility = Visibility.Collapsed;
        DeviceInventoryPage.Visibility = Visibility.Visible;
        SetActiveNavigation(inventorySelected: true);
    }

    private void SetActiveNavigation(bool inventorySelected)
    {
        btnNavigateScan.Tag = inventorySelected ? "Inactive" : "Active";
        btnNavigateInventory.Tag = inventorySelected ? "Active" : "Inactive";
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

        if (enableDiscovery && probeNonResponsiveHosts)
        {
            try
            {
                int targetCount = _networkScanner.GetTargetAddress(cidrInput).Count;
                if (targetCount > 1024)
                {
                    MessageBoxResult confirm = MessageBox.Show(
                        $"Bạn đang bật dò TCP trên cả IP không phản hồi Ping với {targetCount:N0} địa chỉ × {discoveryPorts.Count:N0} port. " +
                        "Lượt quét có thể mất nhiều thời gian và tạo nhiều kết nối thử.\n\nBạn có muốn tiếp tục?",
                        "Xác nhận LAN Device Discovery Pro",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (confirm != MessageBoxResult.Yes)
                    {
                        return;
                    }
                }
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(ex.Message, "Dải mạng không hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        if (Volatile.Read(ref _scanCancellationTokenSource) is not null || _isOuiUpdateInProgress)
        {
            return;
        }

        _scanResults.Clear();
        btnExportCsv.IsEnabled = false;
        prgScanProgress.Value = 0;
        lblScanStatus.Text = enableDiscovery
            ? "Đang khởi tạo quét ICMP và nhận diện thiết bị..."
            : "Đang khởi tạo quá trình quét...";

        _lastScanCidr = cidrInput;
        _lastTimeoutMs = timeoutMs;
        _lastMaxConcurrency = maxConcurrency;

        btnStartScan.IsEnabled = false;
        btnStopScan.IsEnabled = true;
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

            // Nếu người dùng đang ở trang thiết bị trong lúc scan chạy, đồng bộ cả kết quả cuối hoặc một phần.
            if (DeviceInventoryPage.Visibility == Visibility.Visible)
            {
                DeviceInventoryPage.RefreshFromScan(_scanResults.ToList());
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

        _isOuiUpdateInProgress = true;
        btnUpdateOuiDatabase.IsEnabled = false;
        btnStartScan.IsEnabled = false;
        btnSettings.IsEnabled = false;
        string originalButtonText = btnUpdateOuiDatabase.Content?.ToString() ?? "Cập nhật OUI";
        btnUpdateOuiDatabase.Content = "Đang tải...";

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
            btnUpdateOuiDatabase.Content = originalButtonText;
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
    }

    private static IReadOnlyList<HostScanResult> SortResults(IEnumerable<HostScanResult> results)
    {
        return results
            .OrderBy(result => GetIpv4SortKey(result.IpAddress))
            .ToArray();
    }

    private static uint GetIpv4SortKey(string ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out IPAddress? parsedAddress))
        {
            return uint.MaxValue;
        }

        byte[] bytes = parsedAddress.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return uint.MaxValue;
        }

        return ((uint)bytes[0] << 24) |
               ((uint)bytes[1] << 16) |
               ((uint)bytes[2] << 8) |
               bytes[3];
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
