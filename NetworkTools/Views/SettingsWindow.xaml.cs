using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Hộp thoại cài đặt theo bố cục 3:4, có sidebar tìm kiếm và nội dung theo mục được chọn.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _currentSettings;
    private readonly ObservableCollection<ShortcutRow> _shortcutRows = new();
    private bool _isInitializingThemeUi = true;
    private string _draftThemeMode = ThemeService.ModeLight;

    public AppSettings UpdatedSettings { get; private set; }

    public SettingsWindow(AppSettings currentSettings)
    {
        InitializeComponent();
        MotionHelper.AttachTransparentWindowMotion(this, SettingsRootBorder);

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
        chkStartWithWindows.IsChecked = StartupRegistryService.IsEnabled();
        chkWatchlistEnabled.IsChecked = _currentSettings.WatchlistEnabled;
        txtWatchlistThreshold.Text = _currentSettings.WatchlistFailureThreshold.ToString();
        foreach (ComboBoxItem item in cmbWatchlistInterval.Items.OfType<ComboBoxItem>())
        {
            if (int.TryParse(item.Tag?.ToString(), out int sec) && sec == _currentSettings.WatchlistIntervalSeconds)
            {
                cmbWatchlistInterval.SelectedItem = item;
                break;
            }
        }

        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        lblAppVersion.Text = version is null
            ? "Phiên bản chưa xác định"
            : $"Phiên bản {version.Major}.{version.Minor}.{version.Build}";

        LoadThemeControls();
        txtDefaultDepartmentLabel.Text = string.IsNullOrWhiteSpace(_currentSettings.DefaultDepartmentLabel)
            ? DepartmentService.BuiltInDefaultDepartment
            : _currentSettings.DefaultDepartmentLabel;
        txtDefaultDeviceTypeLabel.Text = string.IsNullOrWhiteSpace(_currentSettings.DefaultDeviceTypeLabel)
            ? DeviceTypeService.UnclassifiedType
            : _currentSettings.DefaultDeviceTypeLabel;
        txtInStorageRetentionHours.Text = Math.Clamp(_currentSettings.InStorageAlertRetentionHours <= 0 ? 72 : _currentSettings.InStorageAlertRetentionHours, 1, 720).ToString();
        txtDhcpCidrs.Text = _currentSettings.DhcpCidrs is { Count: > 0 } ? string.Join(", ", _currentSettings.DhcpCidrs) : string.Empty;
        txtStaticExceptionRanges.Text = _currentSettings.StaticExceptionRanges is { Count: > 0 } ? string.Join(", ", _currentSettings.StaticExceptionRanges) : string.Empty;
        ThemeService.ApplyToResources(Resources, ThemeService.CreatePalette(_currentSettings));
        LoadShortcutRows();
        ShowPage("general");
    }

    private void LoadThemeControls()
    {
        _isInitializingThemeUi = true;
        try
        {
            txtCustomBg.Text = _currentSettings.CustomBackgroundHex;
            txtCustomSurface.Text = _currentSettings.CustomSurfaceHex;
            txtCustomAccent.Text = _currentSettings.CustomAccentHex;
            txtCustomText.Text = _currentSettings.CustomTextHex;

            string mode = ThemeService.NormalizeThemeMode(_currentSettings.ThemeMode);
            _draftThemeMode = mode;
            rbThemeDark.IsChecked = mode == ThemeService.ModeDark;
            rbThemeCustom.IsChecked = mode == ThemeService.ModeCustom;
            rbThemeLight.IsChecked = mode == ThemeService.ModeLight;
            pnlCustomTheme.Visibility = mode == ThemeService.ModeCustom ? Visibility.Visible : Visibility.Collapsed;

            string animStyle = string.IsNullOrWhiteSpace(_currentSettings.ToastAnimationStyle)
                ? ToastHost.PresetOvershootPop
                : _currentSettings.ToastAnimationStyle;
            foreach (ComboBoxItem item in cmbToastAnimation.Items.OfType<ComboBoxItem>())
            {
                if (string.Equals(item.Tag?.ToString(), animStyle, StringComparison.OrdinalIgnoreCase))
                {
                    cmbToastAnimation.SelectedItem = item;
                    break;
                }
            }
            if (cmbToastAnimation.SelectedItem is null && cmbToastAnimation.Items.Count > 0)
            {
                cmbToastAnimation.SelectedIndex = 0;
            }
        }
        finally
        {
            _isInitializingThemeUi = false;
        }
        UpdateThemePreview();
    }

    private string GetSelectedToastAnimationStyle() =>
        (cmbToastAnimation?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? ToastHost.PresetOvershootPop;

    private void CmbToastAnimation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializingThemeUi || !IsLoaded) return;
        ShowPreviewToast(isAutoPreview: true);
    }

    private void BtnPreviewToast_Click(object sender, RoutedEventArgs e)
    {
        ShowPreviewToast(isAutoPreview: false);
    }

    private int _previewToastCounter;

    private void ShowPreviewToast(bool isAutoPreview)
    {
        if (SettingsToastPreviewHost is null) return;
        _previewToastCounter++;
        string style = GetSelectedToastAnimationStyle();
        string label = (cmbToastAnimation?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? style;
        ToastKind kind = (_previewToastCounter % 3) switch
        {
            1 => ToastKind.Info,
            2 => ToastKind.Success,
            _ => ToastKind.Warning
        };
        SettingsToastPreviewHost.ShowLocal(
            isAutoPreview ? $"Xem trước: {label}" : $"Toast mẫu #{_previewToastCounter}",
            "Di chuột vào thẻ này để tạm dừng thanh ngang của tất cả Toast đang mở.",
            kind,
            details: $"Preset hiện tại: {label} ({style})\nBấm 'Lưu thay đổi' để áp dụng cho toàn ứng dụng.",
            durationSeconds: 5,
            animationStyleOverride: style);
    }

    private void LoadShortcutRows()
    {
        _shortcutRows.Clear();
        foreach (ShortcutGestureHelper.ShortcutDescriptor item in ShortcutGestureHelper.Catalog)
        {
            string gesture = _currentSettings.Shortcuts.TryGetValue(item.ActionId, out string? saved)
                ? saved
                : item.DefaultGesture;
            _shortcutRows.Add(new ShortcutRow(item.ActionId, item.Title, item.Description, gesture));
        }
        lstShortcuts.ItemsSource = _shortcutRows;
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
        pageShortcuts.Visibility = pageKey == "shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        pageData.Visibility = pageKey == "data" ? Visibility.Visible : Visibility.Collapsed;
        pageAbout.Visibility = pageKey == "about" ? Visibility.Visible : Visibility.Collapsed;

        FrameworkElement? activePage = pageKey switch
        {
            "scanner" => pageScanner,
            "appearance" => pageAppearance,
            "shortcuts" => pageShortcuts,
            "data" => pageData,
            "about" => pageAbout,
            _ => pageGeneral
        };
        if (activePage is not null)
        {
            MotionHelper.SlideFadeIn(activePage, offsetX: 0, offsetY: 6, fromOpacity: 0, duration: TimeSpan.FromMilliseconds(160));
        }

        btnNavGeneral.IsChecked = pageKey == "general";
        btnNavScanner.IsChecked = pageKey == "scanner";
        btnNavAppearance.IsChecked = pageKey == "appearance";
        btnNavShortcuts.IsChecked = pageKey == "shortcuts";
        btnNavData.IsChecked = pageKey == "data";
        btnNavAbout.IsChecked = pageKey == "about";

        (lblPageTitle.Text, lblPageDescription.Text) = pageKey switch
        {
            "general" => ("Chung", "Tùy chỉnh cách NetworkTools hoạt động."),
            "scanner" => ("Quét mạng", "Thiết lập giá trị mặc định cho các lượt quét ICMP."),
            "appearance" => ("Giao diện", "Chọn chế độ Sáng, Tối (Dark Theme) hoặc tự tùy chỉnh màu sắc."),
            "shortcuts" => ("Phím tắt", "Thiết lập tổ hợp phím thao tác nhanh cho toàn ứng dụng."),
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
            btnNavShortcuts is null || btnNavData is null || btnNavAbout is null)
        {
            return;
        }

        string query = txtSettingsSearch.Text.Trim();
        ToggleButton[] navigationItems =
        {
            btnNavGeneral,
            btnNavScanner,
            btnNavAppearance,
            btnNavShortcuts,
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
        if (!TrySaveSettings(out AppSettings? updatedSettings) || updatedSettings is null)
        {
            return;
        }

        UpdatedSettings = updatedSettings;
        DialogResult = true;
    }

    private bool TrySaveSettings(out AppSettings? savedResult)
    {
        savedResult = null;
        if (!int.TryParse(txtDefaultTimeoutMs.Text.Trim(), out int timeoutMs) ||
            timeoutMs < 1 || timeoutMs > NetworkScanner.MAX_TIMEOUT_MS)
        {
            AppDialog.ShowBlocking(this, "Timeout không hợp lệ", $"Timeout mặc định phải là số nguyên từ 1 đến {NetworkScanner.MAX_TIMEOUT_MS} ms.", AppDialogTone.Warning, "Đã hiểu");
            ShowPage("scanner");
            txtDefaultTimeoutMs.Focus();
            txtDefaultTimeoutMs.SelectAll();
            return false;
        }

        if (!int.TryParse(txtDefaultConcurrency.Text.Trim(), out int concurrency) ||
            concurrency < 1 || concurrency > NetworkScanner.MAX_CONCURRENT_PINGS)
        {
            AppDialog.ShowBlocking(this, "Concurrency không hợp lệ", $"Concurrency mặc định phải là số nguyên từ 1 đến {NetworkScanner.MAX_CONCURRENT_PINGS}.", AppDialogTone.Warning, "Đã hiểu");
            ShowPage("scanner");
            txtDefaultConcurrency.Focus();
            txtDefaultConcurrency.SelectAll();
            return false;
        }

        if (!int.TryParse(txtWatchlistThreshold.Text.Trim(), out int watchlistThreshold) ||
            watchlistThreshold < 1 || watchlistThreshold > 10)
        {
            AppDialog.ShowBlocking(this, "Ngưỡng Watchlist không hợp lệ", "Ngưỡng số lần rớt liên tiếp phải từ 1 đến 10.", AppDialogTone.Warning, "Đã hiểu");
            ShowPage("scanner");
            txtWatchlistThreshold.Focus();
            txtWatchlistThreshold.SelectAll();
            return false;
        }

        int watchlistIntervalSec = 30;
        if (cmbWatchlistInterval.SelectedItem is ComboBoxItem intervalItem &&
            int.TryParse(intervalItem.Tag?.ToString(), out int parsedInterval))
        {
            watchlistIntervalSec = parsedInterval;
        }

        var shortcutsDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var seenGestures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ShortcutRow row in _shortcutRows)
        {
            string g = row.Gesture?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(g))
            {
                if (seenGestures.TryGetValue(g, out string? otherTitle))
                {
                    AppDialog.ShowBlocking(this, "Trùng phím tắt", $"Phím tắt \"{ShortcutGestureHelper.ToDisplayString(g)}\" đang bị trùng giữa \"{otherTitle}\" và \"{row.Title}\".\nVui lòng chọn phím khác.", AppDialogTone.Warning, "Đã hiểu");
                    ShowPage("shortcuts");
                    return false;
                }
                seenGestures[g] = row.Title;
            }
            shortcutsDict[row.ActionId] = g;
        }

        List<string> parsedDhcpCidrs = DhcpSubnetHelper.ParseCidrs(txtDhcpCidrs.Text, out List<string> invalidDhcpCidrs);
        if (invalidDhcpCidrs.Count > 0)
        {
            AppDialog.ShowBlocking(
                this,
                "Dải mạng DHCP không hợp lệ",
                $"Các giá trị sau không đúng định dạng CIDR IPv4 (ví dụ: 192.168.111.0/24):\n{string.Join(", ", invalidDhcpCidrs)}",
                AppDialogTone.Warning,
                "Đã hiểu");
            ShowPage("data");
            txtDhcpCidrs.Focus();
            txtDhcpCidrs.SelectAll();
            return false;
        }

        List<string> parsedStaticExceptions = DhcpSubnetHelper.ParseStaticExceptionRanges(txtStaticExceptionRanges.Text, out List<string> invalidStaticExceptions);
        if (invalidStaticExceptions.Count > 0)
        {
            AppDialog.ShowBlocking(
                this,
                "Dải IP tĩnh ngoại lệ không hợp lệ",
                $"Các giá trị sau không hợp lệ (hỗ trợ IP đơn, dải .200-250 hoặc CIDR):\n{string.Join(", ", invalidStaticExceptions)}",
                AppDialogTone.Warning,
                "Đã hiểu");
            ShowPage("data");
            txtStaticExceptionRanges.Focus();
            txtStaticExceptionRanges.SelectAll();
            return false;
        }

        string themeMode = ThemeService.NormalizeThemeMode(_draftThemeMode);

        var updatedSettings = new AppSettings
        {
            DefaultTimeoutMs = timeoutMs,
            DefaultConcurrency = concurrency,
            CompactDataGrid = chkCompactTable.IsChecked == true,
            OpenCsvAfterExport = chkOpenCsvAfterExport.IsChecked == true,
            StartWithWindows = chkStartWithWindows.IsChecked == true,
            WatchlistEnabled = chkWatchlistEnabled.IsChecked == true,
            WatchlistIntervalSeconds = watchlistIntervalSec,
            WatchlistFailureThreshold = watchlistThreshold,
            RecentScanCidrs = _currentSettings.RecentScanCidrs.ToList(),
            ThemeMode = themeMode,
            CustomBackgroundHex = txtCustomBg.Text?.Trim() ?? "#0F172A",
            CustomSurfaceHex = txtCustomSurface.Text?.Trim() ?? "#1E293B",
            CustomAccentHex = txtCustomAccent.Text?.Trim() ?? "#38BDF8",
            CustomTextHex = txtCustomText.Text?.Trim() ?? "#F1F5F9",
            ToastAnimationStyle = GetSelectedToastAnimationStyle(),
            Shortcuts = shortcutsDict,
            HiddenGridColumns = _currentSettings.Clone().HiddenGridColumns,
            LastCsvExportColumns = _currentSettings.Clone().LastCsvExportColumns,
            HasCompletedOnboarding = _currentSettings.HasCompletedOnboarding,
            DefaultDepartmentLabel = string.IsNullOrWhiteSpace(txtDefaultDepartmentLabel.Text)
                ? DepartmentService.BuiltInDefaultDepartment
                : txtDefaultDepartmentLabel.Text.Trim(),
            DefaultDeviceTypeLabel = string.IsNullOrWhiteSpace(txtDefaultDeviceTypeLabel.Text)
                ? DeviceTypeService.UnclassifiedType
                : txtDefaultDeviceTypeLabel.Text.Trim(),
            InStorageAlertRetentionHours = int.TryParse(txtInStorageRetentionHours.Text?.Trim(), out int retHours)
                ? Math.Clamp(retHours, 1, 720)
                : 72,
            DhcpCidrs = parsedDhcpCidrs,
            StaticExceptionRanges = parsedStaticExceptions,
            LastBackupAt = _currentSettings.LastBackupAt,
            CustomChecklistItems = _currentSettings.Clone().CustomChecklistItems
        };

        try
        {
            string oldDeptDefault = DepartmentService.DefaultLabel;
            string newDeptDefault = updatedSettings.DefaultDepartmentLabel;
            string oldTypeDefault = DeviceTypeService.ActiveUnclassifiedLabel;
            string newTypeDefault = updatedSettings.DefaultDeviceTypeLabel;

            AppSettingsService.Save(updatedSettings);

            if (!StartupRegistryService.TrySetEnabled(updatedSettings.StartWithWindows, out string? startupError))
            {
                AppDialog.ShowBlocking(
                    this,
                    "Không thể cập nhật khởi động cùng Windows",
                    $"Các cài đặt khác đã được lưu, nhưng Windows từ chối thay đổi khóa khởi động:\n{startupError}",
                    AppDialogTone.Warning,
                    "Đã hiểu");
            }

            bool deptChanged = !string.Equals(oldDeptDefault, newDeptDefault, StringComparison.Ordinal);
            bool typeChanged = !string.Equals(oldTypeDefault, newTypeDefault, StringComparison.Ordinal);
            if (deptChanged || typeChanged)
            {
                var invService = new DeviceInventoryService();
                List<InventoryDevice> devices = invService.Load();
                List<InventoryDevice> baseline = devices.Select(d => d.Clone()).ToList();
                int changedCount = 0;
                if (deptChanged)
                {
                    changedCount += DepartmentService.RenameDefaultInInventory(devices, oldDeptDefault, newDeptDefault);
                }
                if (typeChanged)
                {
                    foreach (InventoryDevice d in devices)
                    {
                        if (string.IsNullOrWhiteSpace(d.DeviceType) ||
                            string.Equals(d.DeviceType.Trim(), oldTypeDefault, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(d.DeviceTypeId?.Trim(), DeviceTypeService.UnclassifiedId, StringComparison.OrdinalIgnoreCase))
                        {
                            d.DeviceType = newTypeDefault;
                            d.DeviceTypeId = DeviceTypeService.UnclassifiedId;
                            changedCount++;
                        }
                    }
                }
                if (changedCount > 0) invService.SaveMerged(baseline, devices);

                DepartmentService.DefaultLabel = newDeptDefault;
                DeviceTypeService.SetActiveUnclassifiedLabel(newTypeDefault);
                if (typeChanged)
                {
                    DeviceTypeService.NotifyChanged();
                }
            }

            savedResult = updatedSettings;
            return true;
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lưu cài đặt thất bại", "Không thể lưu cài đặt. Hãy kiểm tra quyền ghi của tài khoản Windows.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
            return false;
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
        var backupService = new DataBackupService();
        backupService.EnsureDataFolders();

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Zip backup (*.zip)|*.zip",
            InitialDirectory = backupService.BackupsDirectory,
            FileName = $"NetworkTools-Backup-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Title = "Sao lưu toàn bộ dữ liệu NetworkTools"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            int count = backupService.ExportBackupZip(dialog.FileName);
            _currentSettings.LastBackupAt = DateTime.Now;
            AppSettingsService.Save(_currentSettings);
            AppDialog.ShowBlocking(this, "Sao lưu hoàn tất", $"Đã sao lưu {count:N0} tệp dữ liệu thành công.\n\nĐường dẫn:\n{dialog.FileName}", AppDialogTone.Info, "Đóng");
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi sao lưu", "Không thể sao lưu dữ liệu.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void BtnOpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var backupService = new DataBackupService();
            backupService.EnsureDataFolders();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(backupService.DataDirectory)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi mở thư mục", "Không thể mở thư mục dữ liệu.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private async void BtnManageDeviceTypes_Click(object sender, RoutedEventArgs e)
    {
        await DeviceTypeModalPanel.OpenAsync();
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

        bool confirm = AppDialog.ConfirmBlocking(
            this,
            "Xác nhận khôi phục dữ liệu",
            "Khôi phục sẽ ghi đè dữ liệu hiện tại bằng dữ liệu trong tệp sao lưu.\nBạn có chắc chắn muốn tiếp tục?",
            confirmText: "Khôi phục",
            cancelText: "Hủy",
            tone: AppDialogTone.Danger);
        if (!confirm)
        {
            return;
        }

        try
        {
            var backupService = new DataBackupService();
            int count = backupService.RestoreBackupZip(dialog.FileName);
            AppDialog.ShowBlocking(this, "Khôi phục hoàn tất", $"Đã khôi phục {count:N0} tệp dữ liệu thành công.\nHãy bấm Làm mới ở các trang (hoặc khởi động lại ứng dụng) để nạp dữ liệu mới.", AppDialogTone.Info, "Đóng");
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi khôi phục", "Không thể khôi phục dữ liệu.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void SettingsWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;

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

    private void ThemeMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingThemeUi || pnlCustomTheme is null) return;
        if (sender == rbThemeDark) _draftThemeMode = ThemeService.ModeDark;
        else if (sender == rbThemeCustom) _draftThemeMode = ThemeService.ModeCustom;
        else if (sender == rbThemeLight) _draftThemeMode = ThemeService.ModeLight;
        else _draftThemeMode = rbThemeDark.IsChecked == true ? ThemeService.ModeDark : (rbThemeCustom.IsChecked == true ? ThemeService.ModeCustom : ThemeService.ModeLight);

        pnlCustomTheme.Visibility = _draftThemeMode == ThemeService.ModeCustom ? Visibility.Visible : Visibility.Collapsed;
        UpdateThemePreview();
    }

    private void BtnThemePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string preset }) return;
        string[] parts = preset.Split('|');
        if (parts.Length != 4) return;
        _isInitializingThemeUi = true;
        try
        {
            _draftThemeMode = ThemeService.ModeCustom;
            if (rbThemeCustom is not null) rbThemeCustom.IsChecked = true;
            pnlCustomTheme.Visibility = Visibility.Visible;
            txtCustomBg.Text = parts[0];
            txtCustomSurface.Text = parts[1];
            txtCustomAccent.Text = parts[2];
            txtCustomText.Text = parts[3];
        }
        finally
        {
            _isInitializingThemeUi = false;
        }
        UpdateThemePreview();
    }

    private void CustomColorHex_Changed(object sender, TextChangedEventArgs e)
    {
        if (_isInitializingThemeUi) return;
        UpdateThemePreview();
    }

    private void UpdateThemePreview()
    {
        if (brdThemePreviewBg is null || brdThemePreviewCard is null || brdThemePreviewAccent is null) return;

        var tempSettings = new AppSettings
        {
            ThemeMode = ThemeService.NormalizeThemeMode(_draftThemeMode),
            CustomBackgroundHex = txtCustomBg?.Text ?? "#0F172A",
            CustomSurfaceHex = txtCustomSurface?.Text ?? "#1E293B",
            CustomAccentHex = txtCustomAccent?.Text ?? "#38BDF8",
            CustomTextHex = txtCustomText?.Text ?? "#F1F5F9"
        };

        ThemePalette p = ThemeService.CreatePalette(tempSettings);
        // Chỉ cập nhật khung xem trước cục bộ trong Cài đặt; bấm Áp dụng / Lưu mới đổi theme thật.
        brdThemePreviewBg.Background = new LinearGradientBrush(p.BgGradStart, p.BgGradEnd, 45);
        brdThemePreviewCard.Background = new SolidColorBrush(p.Surface);
        brdThemePreviewCard.BorderBrush = new SolidColorBrush(p.GlassBorder);
        brdThemePreviewAccent.Background = new SolidColorBrush(p.Accent);
        if (txtThemePreviewAccentFg is not null)
        {
            txtThemePreviewAccentFg.Foreground = new SolidColorBrush(
                ThemeService.IsColorDark(p.Accent) ? Color.FromRgb(255, 255, 255) : Color.FromRgb(11, 18, 32));
        }
        txtThemePreviewTitle.Foreground = new SolidColorBrush(p.TextPrimary);
        txtThemePreviewSub.Foreground = new SolidColorBrush(p.TextSecondary);

        if (swCustomBg is not null) swCustomBg.Background = new SolidColorBrush(ThemeService.ColorFromHex(tempSettings.CustomBackgroundHex));
        if (swCustomSurface is not null) swCustomSurface.Background = new SolidColorBrush(ThemeService.ColorFromHex(tempSettings.CustomSurfaceHex));
        if (swCustomAccent is not null) swCustomAccent.Background = new SolidColorBrush(ThemeService.ColorFromHex(tempSettings.CustomAccentHex));
        if (swCustomText is not null) swCustomText.Background = new SolidColorBrush(ThemeService.ColorFromHex(tempSettings.CustomTextHex));
    }

    private void TxtShortcut_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { Tag: ShortcutRow row }) return;

        if (e.Key == Key.Back || e.Key == Key.Delete)
        {
            row.Gesture = string.Empty;
            e.Handled = true;
            return;
        }

        if (ShortcutGestureHelper.TryFormatKeyEvent(e, out string gesture))
        {
            row.Gesture = gesture;
            e.Handled = true;
        }
    }

    private void BtnClearShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ShortcutRow row })
        {
            row.Gesture = string.Empty;
        }
    }

    private void BtnResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        var defaults = AppSettings.CreateDefaultShortcuts();
        foreach (ShortcutRow row in _shortcutRows)
        {
            if (defaults.TryGetValue(row.ActionId, out string? g))
            {
                row.Gesture = g;
            }
        }
    }

    public sealed class ShortcutRow : INotifyPropertyChanged
    {
        private string _gesture;

        public ShortcutRow(string actionId, string title, string description, string gesture)
        {
            ActionId = actionId;
            Title = title;
            Description = description;
            _gesture = gesture;
        }

        public string ActionId { get; }
        public string Title { get; }
        public string Description { get; }

        public string Gesture
        {
            get => _gesture;
            set
            {
                if (_gesture == value) return;
                _gesture = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Gesture)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayGesture)));
            }
        }

        public string DisplayGesture => ShortcutGestureHelper.ToDisplayString(_gesture);

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
