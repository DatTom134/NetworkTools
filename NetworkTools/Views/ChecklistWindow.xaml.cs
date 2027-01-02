using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class ChecklistWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ObservableCollection<ChecklistCustomItem> _customItems = new();
    private readonly List<AutoChecklistItem> _autoItems = new();

    public event Action? RequestShowOnboarding;
    public event Action<AppSettings>? SettingsUpdated;

    public ChecklistWindow(AppSettings currentSettings)
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);

        _settings = currentSettings.Clone();
        foreach (ChecklistCustomItem item in _settings.CustomChecklistItems)
        {
            _customItems.Add(new ChecklistCustomItem
            {
                Id = item.Id,
                Title = item.Title,
                IsDone = item.IsDone
            });
        }
        lstCustomTasks.ItemsSource = _customItems;
        UpdateEmptyCustomLabel();

        Loaded += async (_, _) => await LoadAutoChecklistAsync();
    }

    private async Task LoadAutoChecklistAsync()
    {
        (List<string> departments, List<InventoryDevice> devices) = await Task.Run(() =>
        {
            var deptService = new DepartmentService();
            var invService = new DeviceInventoryService();
            return (deptService.Load(), invService.Load());
        });

        List<InventoryDevice> managed = devices.Where(d => d.IsManagedDevice).ToList();
        int missingProfile = managed.Count(d =>
            DeviceTypeService.IsUnclassified(d.DeviceType) ||
            DepartmentService.IsSystemDefault(d.Department) ||
            string.IsNullOrWhiteSpace(d.Owner));

        int dupHostnames = managed
            .Where(d => !string.IsNullOrWhiteSpace(d.Hostname) && d.Hostname.Trim() != "—")
            .GroupBy(d => d.Hostname.Trim(), StringComparer.OrdinalIgnoreCase)
            .Count(g => g.Count() > 1);

        bool hasRecentBackup = _settings.LastBackupAt.HasValue &&
                               (DateTime.Now - _settings.LastBackupAt.Value).TotalDays <= 30;

        _autoItems.Clear();
        _autoItems.Add(MakeAutoItem(
            "1. Thiết lập danh sách Bộ phận / Phòng ban",
            departments.Count > 0 ? $"Đã có {departments.Count} bộ phận." : "Vào Hồ sơ thiết bị để thêm phòng ban/xưởng.",
            departments.Count > 0));
        _autoItems.Add(MakeAutoItem(
            "2. Quét dải mạng LAN đầu tiên",
            managed.Count > 0 ? $"Đang quản lý {managed.Count:N0} thiết bị." : "Vào Danh sách scan, nhập CIDR và bấm Bắt đầu quét.",
            managed.Count > 0));
        _autoItems.Add(MakeAutoItem(
            "3. Hoàn thiện hồ sơ thiết bị (Loại, Bộ phận, Người phụ trách)",
            managed.Count == 0
                ? "Chưa có thiết bị để kiểm tra."
                : (missingProfile == 0 ? "Tất cả thiết bị đã đủ thông tin chính." : $"Còn {missingProfile:N0} thiết bị thiếu thông tin."),
            managed.Count > 0 && missingProfile == 0));
        _autoItems.Add(MakeAutoItem(
            "4. Kiểm tra & xử lý thiết bị trùng Hostname",
            dupHostnames == 0 ? "Không phát hiện thiết bị trùng tên." : $"Có {dupHostnames:N0} tên Hostname đang bị trùng.",
            dupHostnames == 0));
        _autoItems.Add(MakeAutoItem(
            "5. Tạo bản sao lưu dữ liệu (.zip) trong 30 ngày qua",
            hasRecentBackup
                ? $"Lần sao lưu gần nhất: {_settings.LastBackupAt!.Value:dd/MM/yyyy HH:mm}."
                : "Vào Cài đặt → Dữ liệu → Sao lưu dữ liệu (.zip).",
            hasRecentBackup));

        lstAutoTasks.ItemsSource = null;
        lstAutoTasks.ItemsSource = _autoItems;
        UpdateProgress();
    }

    private AutoChecklistItem MakeAutoItem(string title, string detail, bool isDone)
    {
        var accent = TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue;
        var success = TryFindResource("ThemeSuccessBrush") as Brush ?? Brushes.SeaGreen;
        var successSoft = TryFindResource("ThemeSuccessSoftBrush") as Brush ?? Brushes.Honeydew;
        var warning = TryFindResource("ThemeWarningBrush") as Brush ?? Brushes.DarkOrange;
        var warningSoft = TryFindResource("ThemeWarningSoftBrush") as Brush ?? Brushes.BlanchedAlmond;

        _ = accent;
        return new AutoChecklistItem(
            title,
            detail,
            isDone,
            isDone ? "✓ Xong" : "Cần làm",
            isDone ? successSoft : warningSoft,
            isDone ? success : warning);
    }

    private void UpdateProgress()
    {
        int total = _autoItems.Count + _customItems.Count;
        int done = _autoItems.Count(x => x.IsDone) + _customItems.Count(x => x.IsDone);
        double percent = total > 0 ? (done * 100.0 / total) : 0;
        prgChecklist.Value = percent;
        txtProgressLabel.Text = $"{done}/{total} hoàn thành ({percent:0}%)";
    }

    private void UpdateEmptyCustomLabel()
    {
        txtNoCustomTasks.Visibility = _customItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PersistCustomTasks()
    {
        _settings.CustomChecklistItems = _customItems.Select(x => new ChecklistCustomItem
        {
            Id = x.Id,
            Title = x.Title,
            IsDone = x.IsDone
        }).ToList();

        try
        {
            AppSettingsService.Save(_settings);
            SettingsUpdated?.Invoke(_settings.Clone());
        }
        catch
        {
            // Keep UI responsive if secondary settings write fails.
        }

        UpdateEmptyCustomLabel();
        UpdateProgress();
    }

    private void BtnAddTask_Click(object sender, RoutedEventArgs e)
    {
        string title = txtNewTask.Text?.Trim() ?? string.Empty;
        if (title.Length == 0)
        {
            return;
        }

        _customItems.Add(new ChecklistCustomItem { Title = title, IsDone = false });
        txtNewTask.Text = string.Empty;
        PersistCustomTasks();
    }

    private void TxtNewTask_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BtnAddTask_Click(sender, e);
            e.Handled = true;
        }
    }

    private void CustomTask_Changed(object sender, RoutedEventArgs e) => PersistCustomTasks();

    private void BtnDeleteCustomTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ChecklistCustomItem item })
        {
            _customItems.Remove(item);
            PersistCustomTasks();
        }
    }

    private void BtnShowOnboarding_Click(object sender, RoutedEventArgs e)
    {
        Close();
        RequestShowOnboarding?.Invoke();
    }

    private void BtnOpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var backupService = new DataBackupService();
            backupService.EnsureDataFolders();
            Process.Start(new ProcessStartInfo(backupService.DataDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Không thể mở thư mục dữ liệu", ex.Message, AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record AutoChecklistItem(
        string Title,
        string Detail,
        bool IsDone,
        string StatusBadge,
        Brush BadgeBg,
        Brush BadgeFg);
}
