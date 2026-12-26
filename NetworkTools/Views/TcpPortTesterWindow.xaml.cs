using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Giao diện kiểm tra kết nối TCP tới các cổng trên máy đích.
/// </summary>
public partial class TcpPortTesterWindow : Window
{
    private const int MaxPortsPerRun = 256;
    private const int MaxConcurrency = 64;

    private readonly TcpPortTesterService _tcpPortTesterService = new();
    private readonly ObservableCollection<TcpPortTestResult> _results = new();
    private ICollectionView _resultsView = null!;
    private readonly bool _openCsvAfterExport;
    private CancellationTokenSource? _testCancellationTokenSource;
    private bool _closeWhenStopped;
    private string _lastPortsText = string.Empty;
    private int _lastTimeoutMs;

    public TcpPortTesterWindow(
        int defaultTimeoutMs = 1500,
        int defaultConcurrency = 32,
        bool openCsvAfterExport = false,
        string? initialTarget = null)
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);
        _openCsvAfterExport = openCsvAfterExport;
        if (!string.IsNullOrWhiteSpace(initialTarget))
        {
            txtTarget.Text = initialTarget.Trim();
        }
        txtTimeoutMs.Text = Math.Clamp(defaultTimeoutMs, 1, 60000).ToString(CultureInfo.InvariantCulture);
        txtConcurrency.Text = Math.Clamp(defaultConcurrency, 1, MaxConcurrency).ToString(CultureInfo.InvariantCulture);
        _resultsView = CollectionViewSource.GetDefaultView(_results);
        _resultsView.Filter = FilterResult;
        dgPortResults.ItemsSource = _resultsView;
        cmbResultStatusFilter.ItemsSource = new[]
        { "Tất cả trạng thái", "Open", "Closed", "Timeout", "DNS error", "Network error", "Error" };
        cmbResultStatusFilter.SelectedIndex = 0;
        UpdateFilteredResultCount();
        btnStopTest.IsEnabled = false;
        btnExportCsv.IsEnabled = false;
    }

    private bool FilterResult(object item)
    {
        if (item is not TcpPortTestResult result) return false;
        string query = txtResultFilter?.Text?.Trim() ?? string.Empty;
        string selectedStatus = cmbResultStatusFilter?.SelectedItem as string ?? "Tất cả trạng thái";
        if (selectedStatus != "Tất cả trạng thái" && !string.Equals(result.Status, selectedStatus, StringComparison.OrdinalIgnoreCase))
            return false;

        return query.Length == 0 ||
               Contains(result.Target, query) ||
               result.Port.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase) ||
               Contains(result.Status, query) || Contains(result.Details, query) ||
               result.DurationMs.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void TxtResultFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        _resultsView?.Refresh();
        UpdateFilteredResultCount();
    }

    private void ResultStatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _resultsView?.Refresh();
        UpdateFilteredResultCount();
    }

    private void UpdateFilteredResultCount()
    {
        if (lblFilteredResultCount is not null && _resultsView is not null)
            lblFilteredResultCount.Text = $"{_resultsView.Cast<object>().Count():N0}/{_results.Count:N0} kết quả";
    }

    private async void BtnStartTest_Click(object sender, RoutedEventArgs e)
    {
        if (_testCancellationTokenSource is not null)
        {
            return;
        }

        string target = txtTarget.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            ShowValidationMessage("Vui lòng nhập địa chỉ IP hoặc hostname của máy đích.");
            txtTarget.Focus();
            return;
        }

        if (target.Contains("://", StringComparison.Ordinal))
        {
            ShowValidationMessage("Chỉ nhập IP hoặc hostname, không nhập http://, https:// hay số cổng.");
            txtTarget.Focus();
            return;
        }

        if (!int.TryParse(txtTimeoutMs.Text.Trim(), out int timeoutMs) || timeoutMs is < 1 or > 60000)
        {
            ShowValidationMessage("Timeout phải là số nguyên từ 1 đến 60000 ms.");
            txtTimeoutMs.Focus();
            return;
        }

        if (!int.TryParse(txtConcurrency.Text.Trim(), out int maxConcurrency) || maxConcurrency is < 1 or > MaxConcurrency)
        {
            ShowValidationMessage($"Số kết nối đồng thời phải là số nguyên từ 1 đến {MaxConcurrency}.");
            txtConcurrency.Focus();
            return;
        }

        int[] ports;
        try
        {
            ports = ParsePorts(txtPorts.Text);
        }
        catch (ArgumentException ex)
        {
            ShowValidationMessage(ex.Message);
            txtPorts.Focus();
            return;
        }

        _results.Clear();
        _lastPortsText = txtPorts.Text.Trim();
        _lastTimeoutMs = timeoutMs;
        prgTestProgress.Minimum = 0;
        prgTestProgress.Maximum = ports.Length;
        prgTestProgress.Value = 0;
        lblTestStatus.Text = $"Đang kiểm tra {ports.Length:N0} cổng trên {target}...";
        lblResultSummary.Text = "Đang kiểm tra kết nối TCP...";
        SetTestingState(isTesting: true);

        var cancellationTokenSource = new CancellationTokenSource();
        _testCancellationTokenSource = cancellationTokenSource;
        int completedCount = 0;
        int openCount = 0;
        int closedCount = 0;
        int otherCount = 0;
        bool wasCanceled = false;

        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        try
        {
            Task[] tasks = ports.Select(async port =>
            {
                await semaphore.WaitAsync(cancellationTokenSource.Token);
                try
                {
                    TcpPortTestResult result = await _tcpPortTesterService.TestPortAsync(
                        target, port, timeoutMs, cancellationTokenSource.Token);

                    await Dispatcher.InvokeAsync(() =>
                    {
                        _results.Add(result);
                        UpdateFilteredResultCount();
                        completedCount++;
                        if (result.IsOpen)
                        {
                            openCount++;
                        }
                        else if (string.Equals(result.Status, "Closed", StringComparison.Ordinal))
                        {
                            closedCount++;
                        }
                        else
                        {
                            otherCount++;
                        }

                        prgTestProgress.Value = completedCount;
                        lblTestStatus.Text = $"Đã kiểm tra {completedCount:N0}/{ports.Length:N0} • Mở: {openCount:N0} • Đóng: {closedCount:N0} • Khác/timeout: {otherCount:N0}";
                    });
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToArray();

            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            wasCanceled = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể hoàn tất kiểm tra TCP.\n\nChi tiết: {ex.Message}",
                "Lỗi TCP Port Tester",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _testCancellationTokenSource = null;
            cancellationTokenSource.Dispose();
            SetTestingState(isTesting: false);
            SortResultsByPort();
            btnExportCsv.IsEnabled = _results.Count > 0;
        }

        int finalOpen = _results.Count(result => result.IsOpen);
        int finalClosed = _results.Count(result => string.Equals(result.Status, "Closed", StringComparison.Ordinal));
        int finalOther = _results.Count - finalOpen - finalClosed;
        string completionText = wasCanceled ? "Đã dừng kiểm tra" : "Hoàn tất kiểm tra";
        lblTestStatus.Text = $"{completionText}: {_results.Count:N0}/{ports.Length:N0} cổng • Mở: {finalOpen:N0} • Đóng: {finalClosed:N0} • Khác/timeout: {finalOther:N0}";
        lblResultSummary.Text = BuildSummary(finalOpen, finalClosed, finalOther, wasCanceled);
        prgTestProgress.Value = _results.Count;

        if (_closeWhenStopped)
        {
            Close();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        CancellationTokenSource? cancellationTokenSource = _testCancellationTokenSource;
        if (cancellationTokenSource is null)
        {
            return;
        }

        // Dừng các kết nối đang chờ rồi mới đóng để không để tác vụ nền truy cập UI đã đóng.
        e.Cancel = true;
        _closeWhenStopped = true;
        lblTestStatus.Text = "Đang dừng kiểm tra trước khi đóng cửa sổ...";
        cancellationTokenSource.Cancel();
    }

    private void BtnStopTest_Click(object sender, RoutedEventArgs e)
    {
        CancellationTokenSource? cancellationTokenSource = _testCancellationTokenSource;
        if (cancellationTokenSource is null || cancellationTokenSource.IsCancellationRequested)
        {
            return;
        }

        btnStopTest.IsEnabled = false;
        lblTestStatus.Text = "Đang dừng kiểm tra...";
        cancellationTokenSource.Cancel();
    }

    private void BtnClearResults_Click(object sender, RoutedEventArgs e)
    {
        if (_testCancellationTokenSource is not null)
        {
            return;
        }

        _results.Clear();
        UpdateFilteredResultCount();
        prgTestProgress.Value = 0;
        lblTestStatus.Text = "Đã xóa kết quả. Sẵn sàng kiểm tra.";
        lblResultSummary.Text = "Chưa có kết quả.";
        btnExportCsv.IsEnabled = false;
    }

    private void CmbPortPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (cmbPortPreset.SelectedItem is ComboBoxItem selectedItem &&
            selectedItem.Tag is string ports &&
            !string.IsNullOrWhiteSpace(ports) &&
            txtPorts is not null)
        {
            txtPorts.Text = ports;
        }
    }

    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_results.Count == 0)
        {
            MessageBox.Show("Chưa có kết quả để xuất.", "Không có dữ liệu", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Xuất kết quả TCP Port Tester",
            Filter = "CSV UTF-8 (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"NetworkTools_TCP_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            int exportedCount = CsvExportService.ExportTcpPortTestResults(
                dialog.FileName, _results.ToArray(), _lastPortsText, _lastTimeoutMs);
            MessageBox.Show(
                $"Đã xuất {exportedCount:N0} kết quả TCP ra tệp CSV.\n\n{dialog.FileName}",
                "Xuất CSV thành công", MessageBoxButton.OK, MessageBoxImage.Information);

            if (_openCsvAfterExport)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Tệp đã được lưu nhưng không thể tự mở.\n\nChi tiết: {ex.Message}",
                        "Không thể mở CSV", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể xuất CSV. Kiểm tra quyền ghi và đường dẫn tệp.\n\nChi tiết: {ex.Message}",
                "Xuất CSV thất bại", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetTestingState(bool isTesting)
    {
        btnStartTest.IsEnabled = !isTesting;
        btnStopTest.IsEnabled = isTesting;
        btnClearResults.IsEnabled = !isTesting;
        txtTarget.IsEnabled = !isTesting;
        txtPorts.IsEnabled = !isTesting;
        txtTimeoutMs.IsEnabled = !isTesting;
        txtConcurrency.IsEnabled = !isTesting;
        cmbPortPreset.IsEnabled = !isTesting;
    }

    private void SortResultsByPort()
    {
        TcpPortTestResult[] sorted = _results.OrderBy(result => result.Port).ToArray();
        _results.Clear();
        foreach (TcpPortTestResult result in sorted)
        {
            _results.Add(result);
        }
        UpdateFilteredResultCount();
    }

    private static int[] ParsePorts(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Vui lòng nhập ít nhất một TCP port.");
        }

        var ports = new SortedSet<int>();
        string[] tokens = input.Replace(';', ',')
            .Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string token in tokens)
        {
            int separatorIndex = token.IndexOf('-');
            if (separatorIndex >= 0)
            {
                if (separatorIndex == 0 || separatorIndex == token.Length - 1 ||
                    token.IndexOf('-', separatorIndex + 1) >= 0 ||
                    !int.TryParse(token[..separatorIndex], out int startPort) ||
                    !int.TryParse(token[(separatorIndex + 1)..], out int endPort))
                {
                    throw new ArgumentException($"Dải cổng không hợp lệ: '{token}'. Ví dụ hợp lệ: 8000-8010.");
                }

                ValidatePortRange(startPort, endPort, token);
                for (int port = startPort; port <= endPort; port++)
                {
                    ports.Add(port);
                    EnsurePortLimit(ports.Count);
                }
            }
            else
            {
                if (!int.TryParse(token, out int port))
                {
                    throw new ArgumentException($"TCP port không hợp lệ: '{token}'.");
                }

                if (port is < 1 or > 65535)
                {
                    throw new ArgumentException($"TCP port '{token}' phải nằm trong khoảng 1–65535.");
                }

                ports.Add(port);
                EnsurePortLimit(ports.Count);
            }
        }

        if (ports.Count == 0)
        {
            throw new ArgumentException("Vui lòng nhập ít nhất một TCP port hợp lệ.");
        }

        return ports.ToArray();
    }

    private static void ValidatePortRange(int startPort, int endPort, string token)
    {
        if (startPort is < 1 or > 65535 || endPort is < 1 or > 65535)
        {
            throw new ArgumentException($"Dải cổng '{token}' phải nằm trong khoảng 1–65535.");
        }

        if (startPort > endPort)
        {
            throw new ArgumentException($"Dải cổng '{token}' không hợp lệ: cổng bắt đầu lớn hơn cổng kết thúc.");
        }
    }

    private static void EnsurePortLimit(int count)
    {
        if (count > MaxPortsPerRun)
        {
            throw new ArgumentException($"Mỗi lượt chỉ hỗ trợ tối đa {MaxPortsPerRun} cổng khác nhau.");
        }
    }

    private void ShowValidationMessage(string message)
    {
        MessageBox.Show(message, "Dữ liệu chưa hợp lệ", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static string BuildSummary(int openCount, int closedCount, int otherCount, bool wasCanceled)
    {
        string ending = wasCanceled ? "Kết quả là phần đã kiểm tra trước khi dừng." : "Đã hoàn tất toàn bộ cổng được yêu cầu.";
        return $"Mở: {openCount:N0} • Đóng: {closedCount:N0} • Timeout/lỗi/khác: {otherCount:N0}. {ending} Timeout không có nghĩa chắc chắn cổng đóng; firewall có thể đang lọc gói TCP.";
    }
}
