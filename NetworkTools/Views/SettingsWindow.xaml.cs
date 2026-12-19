using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Hộp thoại cài đặt theo bố cục 3:4, có sidebar tìm kiếm và nội dung theo mục được chọn.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _currentSettings;

    public AppSettings UpdatedSettings { get; private set; }

    public SettingsWindow(AppSettings currentSettings)
    {
        InitializeComponent();

        _currentSettings = (currentSettings ?? new AppSettings()).Clone();
        UpdatedSettings = _currentSettings.Clone();

        // Giữ tỷ lệ 3:4 và giới hạn kích thước trong vùng làm việc trên màn hình.
        double workAreaWidth = SystemParameters.WorkArea.Width * 0.92;
        double workAreaHeight = SystemParameters.WorkArea.Height * 0.92;
        double targetWidth = Math.Min(780, Math.Min(workAreaWidth, workAreaHeight * 0.75));

        Width = Math.Max(360, targetWidth);
        Height = Width * 4.0 / 3.0;

        if (Height > workAreaHeight)
        {
            Height = workAreaHeight;
            Width = Height * 0.75;
        }

        txtDefaultTimeoutMs.Text = _currentSettings.DefaultTimeoutMs.ToString();
        txtDefaultConcurrency.Text = _currentSettings.DefaultConcurrency.ToString();
        chkCompactTable.IsChecked = _currentSettings.CompactDataGrid;
        chkOpenCsvAfterExport.IsChecked = _currentSettings.OpenCsvAfterExport;

        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        lblAppVersion.Text = version is null
            ? "Phiên bản chưa xác định"
            : $"Phiên bản {version.Major}.{version.Minor}.{version.Build}";

        ShowPage("general");
    }

    private void SettingsNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not string tag)
        {
            return;
        }

        string key = tag.Split('|', 2)[0];
        ShowPage(key);
    }

    private void ShowPage(string pageKey)
    {
        pageGeneral.Visibility = pageKey == "general" ? Visibility.Visible : Visibility.Collapsed;
        pageScanner.Visibility = pageKey == "scanner" ? Visibility.Visible : Visibility.Collapsed;
        pageAppearance.Visibility = pageKey == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        pageData.Visibility = pageKey == "data" ? Visibility.Visible : Visibility.Collapsed;
        pageAbout.Visibility = pageKey == "about" ? Visibility.Visible : Visibility.Collapsed;

        btnNavGeneral.IsChecked = pageKey == "general";
        btnNavScanner.IsChecked = pageKey == "scanner";
        btnNavAppearance.IsChecked = pageKey == "appearance";
        btnNavData.IsChecked = pageKey == "data";
        btnNavAbout.IsChecked = pageKey == "about";

        (lblPageTitle.Text, lblPageDescription.Text) = pageKey switch
        {
            "general" => ("Chung", "Tùy chỉnh cách NetworkTools hoạt động."),
            "scanner" => ("Quét mạng", "Thiết lập giá trị mặc định cho các lượt quét ICMP."),
            "appearance" => ("Giao diện", "Điều chỉnh mật độ bảng và cách hiển thị dữ liệu."),
            "data" => ("Dữ liệu & CSV", "Quản lý hành vi xuất kết quả quét mạng."),
            "about" => ("Giới thiệu", "Thông tin về NetworkTools và nơi lưu cấu hình."),
            _ => ("Cài đặt", "Tùy chỉnh NetworkTools.")
        };
    }

    private void TxtSettingsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (txtSettingsSearchPlaceholder is not null)
        {
            txtSettingsSearchPlaceholder.Visibility = string.IsNullOrEmpty(txtSettingsSearch.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        // TextChanged có thể phát sinh khi XAML đang khởi tạo; chờ navigation hoàn tất.
        if (btnNavGeneral is null || btnNavScanner is null || btnNavAppearance is null ||
            btnNavData is null || btnNavAbout is null)
        {
            return;
        }

        string query = txtSettingsSearch.Text.Trim();
        ToggleButton[] navigationItems =
        {
            btnNavGeneral,
            btnNavScanner,
            btnNavAppearance,
            btnNavData,
            btnNavAbout
        };

        foreach (ToggleButton item in navigationItems)
        {
            string searchableText = item.Tag?.ToString() ?? string.Empty;
            bool matches = query.Length == 0 || searchableText.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            item.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
        }

        bool hasVisibleItems = navigationItems.Any(item => item.Visibility == Visibility.Visible);
        lblNoSearchResults.Visibility = hasVisibleItems ? Visibility.Collapsed : Visibility.Visible;

        ToggleButton? selectedItem = navigationItems.FirstOrDefault(item => item.IsChecked == true);
        if (selectedItem is not null && selectedItem.Visibility == Visibility.Collapsed)
        {
            ToggleButton? firstVisible = navigationItems.FirstOrDefault(item => item.Visibility == Visibility.Visible);
            if (firstVisible?.Tag is string tag)
            {
                ShowPage(tag.Split('|', 2)[0]);
            }
        }
    }

    private void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        txtDefaultTimeoutMs.Text = "1000";
        txtDefaultConcurrency.Text = "64";
        chkCompactTable.IsChecked = false;
        chkOpenCsvAfterExport.IsChecked = false;
        ShowPage("scanner");
    }

    private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(txtDefaultTimeoutMs.Text.Trim(), out int timeoutMs) ||
            timeoutMs < 1 || timeoutMs > NetworkScanner.MAX_TIMEOUT_MS)
        {
            MessageBox.Show(
                $"Timeout mặc định phải là số nguyên từ 1 đến {NetworkScanner.MAX_TIMEOUT_MS} ms.",
                "Timeout không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ShowPage("scanner");
            txtDefaultTimeoutMs.Focus();
            txtDefaultTimeoutMs.SelectAll();
            return;
        }

        if (!int.TryParse(txtDefaultConcurrency.Text.Trim(), out int concurrency) ||
            concurrency < 1 || concurrency > NetworkScanner.MAX_CONCURRENT_PINGS)
        {
            MessageBox.Show(
                $"Concurrency mặc định phải là số nguyên từ 1 đến {NetworkScanner.MAX_CONCURRENT_PINGS}.",
                "Concurrency không hợp lệ",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            ShowPage("scanner");
            txtDefaultConcurrency.Focus();
            txtDefaultConcurrency.SelectAll();
            return;
        }

        var updatedSettings = new AppSettings
        {
            DefaultTimeoutMs = timeoutMs,
            DefaultConcurrency = concurrency,
            CompactDataGrid = chkCompactTable.IsChecked == true,
            OpenCsvAfterExport = chkOpenCsvAfterExport.IsChecked == true,
            RecentScanCidrs = _currentSettings.RecentScanCidrs.ToList()
        };

        try
        {
            AppSettingsService.Save(updatedSettings);
            UpdatedSettings = updatedSettings;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Không thể lưu cài đặt. Hãy kiểm tra quyền ghi của tài khoản Windows.\n\nChi tiết: {ex.Message}",
                "Lưu cài đặt thất bại",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void BtnCancelSettings_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void BtnCloseSettings_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void BtnBackupData_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Zip backup (*.zip)|*.zip",
            FileName = $"NetworkTools-Backup-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Title = "Sao lưu toàn bộ dữ liệu NetworkTools"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var backupService = new DataBackupService();
            int count = backupService.ExportBackupZip(dialog.FileName);
            MessageBox.Show(this, $"Đã sao lưu {count:N0} tệp dữ liệu thành công.\n\nĐường dẫn:\n{dialog.FileName}",
                "Sao lưu hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể sao lưu dữ liệu.\n{ex.Message}",
                "Lỗi sao lưu", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnRestoreData_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Zip backup (*.zip)|*.zip",
            Title = "Chọn tệp sao lưu NetworkTools (.zip)"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            this,
            "Khôi phục sẽ ghi đè dữ liệu hiện tại bằng dữ liệu trong tệp sao lưu.\nBạn có chắc chắn muốn tiếp tục?",
            "Xác nhận khôi phục dữ liệu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var backupService = new DataBackupService();
            int count = backupService.RestoreBackupZip(dialog.FileName);
            MessageBox.Show(this, $"Đã khôi phục {count:N0} tệp dữ liệu thành công.\nHãy bấm Làm mới ở các trang (hoặc khởi động lại ứng dụng) để nạp dữ liệu mới.",
                "Khôi phục hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể khôi phục dữ liệu.\n{ex.Message}",
                "Lỗi khôi phục", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SettingsWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            BtnSaveSettings_Click(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }
}
