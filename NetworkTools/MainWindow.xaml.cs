using System;
using System.Windows;
using NetworkTools.Services;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using NetworkTools.Models;
using System.Security.Cryptography.Xml;
using System.Linq;

namespace NetworkTools;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    // Khởi tạo Service một lần để tái sử dụng trong cửa sổ.
    private readonly NetworkCalculator _networkCalculator = new();

    // - Service chuyên thực hiện Ping và quét địa chỉ IPv4
    private readonly NetworkScanner _networkScanner = new();

    // - Collection cung cấp dữ liệu trực tiếp cho DataGrid
    private readonly ObservableCollection<HostScanResult> _scanResults = new();

    // - Quản lý phiên quét để có thể yêu cầu dừng
    private CancellationTokenSource? _scanCancellationTokenSource;

    public MainWindow()
    {
        InitializeComponent();

        // - Kết nối DataGrid với collection kết quả
        dgScanResults.ItemsSource = _scanResults;

        // - Thiết lập trạng thái ban đầu của nút điều khiển.
        btnStartScan.IsEnabled = true;
        btnStopScan.IsEnabled = false;
    }

    /// <summary>
    /// Xử lý sự kiện khi người dùng nhấn nút "Tính toán".
    /// </summary>
    private void BtnCalculate_Click(object sender, RoutedEventArgs e)
    {
        // Cụm 1: Lấy dữ liệu IP/CIDR từ ô nhập hiện có, ví dụ 192.168.1.10/24.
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
            // Cụm 2: Gọi Service để thực hiện toàn bộ thuật toán tính Subnet.
            var result = _networkCalculator.CalculateSubnet(parts[0].Trim(), cidr);

            // Cụm 3: Chỉ hiển thị kết quả; không xử lý bitwise tại giao diện.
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

    private async void BtnStartScan_Click(object sender, RoutedEventArgs e)
    {
        // - Kiểm tra cấu hình trước khi gọi service
        if (!int.TryParse(txtTimeoutMs.Text.Trim(), out int timeoutMs) ||
            timeoutMs <= 0)
        {
            MessageBox.Show("Timeout phải là số nguyên lớn hơn 0.");
            return;
        }

        if (!int.TryParse(txtConcurrency.Text.Trim(), out int maxConcurrency) ||
            maxConcurrency <= 0)
        {
            MessageBox.Show("Số tác vụ đồng thời phải lớn hơn 0.");
            return;
        }

        string cidrInput = txtScanCidr.Text.Trim();

        if (string.IsNullOrWhiteSpace(cidrInput))
        {
            MessageBox.Show("Vui lòng nhập dải IPv4/CIDR cần quét");
            return;
        }

        // - Ngăn khởi chạy nhiều phiên quét cùng lúc
        if (_scanCancellationTokenSource is not null)
        {
            return;
        }

        // - Khởi tạo phiên quét và cập nhật trạng thái giao diện.
        _scanResults.Clear();
        prgScanProgress.Value = 0;
        lblScanStatus.Text = "Đang khởi tạo quá trình quét...";

        btnStartScan.IsEnabled = false;
        btnStopScan.IsEnabled = true;

        txtScanCidr.IsEnabled = false;
        txtTimeoutMs.IsEnabled = false;
        txtConcurrency.IsEnabled = false;

        var cancellationTokenSource = new CancellationTokenSource();
        _scanCancellationTokenSource = cancellationTokenSource;

        try
        {
            // - Tạo bộ phận tiến trình trên luồng UI của WPF
            int aliveCount = 0;
            int noReplyCount = 0;
            int errorCount = 0;

            var progress = new Progress<ScanProgressInfo>(update =>
            {
                // bỏ qua callback cũ nếu phiên quét không còn hoạt động
                if (!ReferenceEquals(
                    _scanCancellationTokenSource, cancellationTokenSource))
                {
                    return;
                }

                // - Đưa kết quả Ping thật vào DataGrid
                _scanResults.Add(update.Result);

                if (update.Result.IsAlive)
                {
                    aliveCount++;
                }
                else if (update.Result.Status == "Error")
                {
                    errorCount++;
                }
                else
                {
                    noReplyCount++;
                }

                // - Cập nhật tiến trình và hệ thống
                prgScanProgress.Value = update.TotalCount > 0
                    ? update.CompletedCount * 100 / update.TotalCount
                    : 0;

                lblScanStatus.Text =
                    $"Đã quét: {update.CompletedCount}/{update.TotalCount}" +
                    $"| Online: {aliveCount}" +
                    $"| Không phản hồi: {noReplyCount}" +
                    $"| Lỗi: {errorCount}";
            });

            // - Gọi Service để thực hiện Ping: không xử lý ICMP ở UI
            IReadOnlyList<HostScanResult> finalResults =
                await _networkScanner.ScanNetworkAsync(
                    cidrInput,
                    timeoutMs,
                    maxConcurrency,
                    cancellationTokenSource.Token,
                    progress
                );

            // - Đồng bộ lại kết quả cuối cùng để tránh thiếu dòng
            // nếu một callback tiến trình chưa kịp được xử lý.
            if (ReferenceEquals(
                _scanCancellationTokenSource, cancellationTokenSource
            ))
            {
                _scanResults.Clear();

                foreach (HostScanResult result in finalResults)
                {
                    _scanResults.Add(result);
                }
            }

            // - Thông báo kết quả cuối cùng
            int finalAliveCount = finalResults.Count(result => result.IsAlive);

            prgScanProgress.Value = 100;
            lblScanStatus.Text =
                $"Hoàn tất: {finalResults.Count} địa chỉ" +
                $"| Online: {finalAliveCount}";
        }
        catch (OperationCanceledException)
        {
            // - Giữ lại các kết quả đã nhận được khi dừng.
            lblScanStatus.Text = $"Đã dừng quét. Số kết quả đã hiển thị: {_scanResults.Count}";
        }
        catch (ArgumentException ex)
        {
            // - Xử lý CIDR hoặc cấu hình không hợp lệ
            lblScanStatus.Text = "Dữ liệu quét không hợp lệ";

            MessageBox.Show(
                ex.Message,
                "Dữ liệu không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            // - Hiển thị lỗi ngoài dự kiến
            lblScanStatus.Text = "Quả trình quét gặp lỗi.";

            MessageBox.Show(
                ex.Message,
                "Lỗi quét mạng.",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            // - Giải phóng phiên quét và khôi phục dữ liệu
            if (ReferenceEquals(_scanCancellationTokenSource, cancellationTokenSource))
            {
                _scanCancellationTokenSource = null;
            }

            cancellationTokenSource.Dispose();

            btnStartScan.IsEnabled = true;
            btnStopScan.IsEnabled = false;

            txtScanCidr.IsEnabled = true;
            txtTimeoutMs.IsEnabled = true;
            txtConcurrency.IsEnabled = true;
        }
    }

    /// <summary>
    /// Yều cầu Service dừng phiên quét đang chạy
    /// </summary>
    private void BtnStopScan_Click(object sender, RoutedEventArgs e)
    {
        // - Kiểm tra phiên quét hiện tại
        CancellationTokenSource? cancellationTokenSource = _scanCancellationTokenSource;

        if (cancellationTokenSource is null ||
            cancellationTokenSource.IsCancellationRequested)
        {
            return;
        }

        // - Thông báo trạng thái và ngăn nhấn Dừng nhiều lần
        btnStopScan.IsEnabled = false;
        lblScanStatus.Text = "Đang yêu cầu dừng quét...";

        // - Gửi yêu cầu hủy tới NetworkScanner
        cancellationTokenSource.Cancel();
    }
}
