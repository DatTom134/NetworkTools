using System;
using System.Collections.Generic;
using System.Linq;

namespace NetworkTools.Models;

/// <summary>
/// Cấu hình người dùng của NetworkTools được lưu cục bộ trong hồ sơ người dùng Windows.
/// </summary>
public sealed class AppSettings
{
    public int DefaultTimeoutMs { get; set; } = 1000;
    public int DefaultConcurrency { get; set; } = 64;
    public bool CompactDataGrid { get; set; }
    public bool OpenCsvAfterExport { get; set; }
    public bool StartWithWindows { get; set; }
    public bool WatchlistEnabled { get; set; } = true;
    public int WatchlistIntervalSeconds { get; set; } = 30;
    public int WatchlistFailureThreshold { get; set; } = 2;
    public List<string> RecentScanCidrs { get; set; } = new();

    // Giao diện: Light | Dark | Custom
    public string ThemeMode { get; set; } = "Light";
    public string CustomBackgroundHex { get; set; } = "#0F172A";
    public string CustomSurfaceHex { get; set; } = "#1E293B";
    public string CustomAccentHex { get; set; } = "#38BDF8";
    public string CustomTextHex { get; set; } = "#F1F5F9";

    // Hoạt ảnh ToastHost: OvershootPop | SmoothZoom | SlideRight | SlideUp | Fade
    public string ToastAnimationStyle { get; set; } = "OvershootPop";

    // Phím tắt tùy chỉnh theo mã hành động
    public Dictionary<string, string> Shortcuts { get; set; } = CreateDefaultShortcuts();

    // Danh sách tiêu đề cột đang ẩn theo mã bảng (Infrastructure, ScanResults, DeviceInventory)
    public Dictionary<string, List<string>> HiddenGridColumns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Danh sách khóa cột xuất CSV gần nhất theo mã bảng
    public Dictionary<string, List<string>> LastCsvExportColumns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Nhãn mặc định hệ thống (chỉ cho phép sửa tại Cài đặt)
    public string DefaultDepartmentLabel { get; set; } = "Chưa có bộ phận";
    public string DefaultDeviceTypeLabel { get; set; } = "Chưa phân loại";
    // Số giờ giữ cảnh báo "Lưu kho / Chờ cấp" sau khi máy có phản hồi lại (1..720 giờ, mặc định 72 giờ = 3 ngày)
    public int InStorageAlertRetentionHours { get; set; } = 72;
    // Danh sách dải mạng DHCP động (VD: 192.168.111.0/24) để giảm báo động giả & ẩn/dọn thẻ DHCP rỗng
    public List<string> DhcpCidrs { get; set; } = new();
    // Danh sách dải IP tĩnh ngoại lệ trong dải DHCP (VD: 192.168.111.200-250 dành cho máy in/scan)
    public List<string> StaticExceptionRanges { get; set; } = new();

    // Onboarding & Quy trình việc cần làm
    public bool HasCompletedOnboarding { get; set; }
    public DateTime? LastBackupAt { get; set; }
    public List<ChecklistCustomItem> CustomChecklistItems { get; set; } = new();

    public static Dictionary<string, string> CreateDefaultShortcuts() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["NavScan"] = "Ctrl+1",
        ["NavInfrastructure"] = "Ctrl+2",
        ["NavDeviceProfile"] = "Ctrl+3",
        ["NavHardware"] = "Ctrl+4",
        ["StartOrStopScan"] = "F5",
        ["FocusSearch"] = "Ctrl+F",
        ["OpenPortTester"] = "Ctrl+T",
        ["OpenDiagnostics"] = "Ctrl+D",
        ["OpenDiagram3D"] = "Ctrl+M",
        ["QuickSave"] = "Ctrl+S",
        ["OpenSettings"] = "Ctrl+OemComma"
    };

    public AppSettings Clone()
    {
        var defaults = CreateDefaultShortcuts();
        var mergedShortcuts = new Dictionary<string, string>(defaults, StringComparer.OrdinalIgnoreCase);
        if (Shortcuts is not null)
        {
            foreach (var kv in Shortcuts)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                {
                    mergedShortcuts[kv.Key] = kv.Value;
                }
            }
        }

        return new AppSettings
        {
            DefaultTimeoutMs = DefaultTimeoutMs,
            DefaultConcurrency = DefaultConcurrency,
            CompactDataGrid = CompactDataGrid,
            OpenCsvAfterExport = OpenCsvAfterExport,
            StartWithWindows = StartWithWindows,
            WatchlistEnabled = WatchlistEnabled,
            WatchlistIntervalSeconds = WatchlistIntervalSeconds,
            WatchlistFailureThreshold = WatchlistFailureThreshold,
            RecentScanCidrs = RecentScanCidrs?.ToList() ?? new List<string>(),
            ThemeMode = string.IsNullOrWhiteSpace(ThemeMode) ? "Light" : ThemeMode,
            CustomBackgroundHex = string.IsNullOrWhiteSpace(CustomBackgroundHex) ? "#0F172A" : CustomBackgroundHex,
            CustomSurfaceHex = string.IsNullOrWhiteSpace(CustomSurfaceHex) ? "#1E293B" : CustomSurfaceHex,
            CustomAccentHex = string.IsNullOrWhiteSpace(CustomAccentHex) ? "#38BDF8" : CustomAccentHex,
            CustomTextHex = string.IsNullOrWhiteSpace(CustomTextHex) ? "#F1F5F9" : CustomTextHex,
            ToastAnimationStyle = string.IsNullOrWhiteSpace(ToastAnimationStyle) ? "OvershootPop" : ToastAnimationStyle,
            Shortcuts = mergedShortcuts,
            HiddenGridColumns = CloneStringListDict(HiddenGridColumns),
            LastCsvExportColumns = CloneStringListDict(LastCsvExportColumns),
            HasCompletedOnboarding = HasCompletedOnboarding,
            DefaultDepartmentLabel = string.IsNullOrWhiteSpace(DefaultDepartmentLabel) ? "Chưa có bộ phận" : DefaultDepartmentLabel.Trim(),
            DefaultDeviceTypeLabel = string.IsNullOrWhiteSpace(DefaultDeviceTypeLabel) ? "Chưa phân loại" : DefaultDeviceTypeLabel.Trim(),
            InStorageAlertRetentionHours = Math.Clamp(InStorageAlertRetentionHours <= 0 ? 72 : InStorageAlertRetentionHours, 1, 720),
            DhcpCidrs = DhcpCidrs?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
            StaticExceptionRanges = StaticExceptionRanges?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
            LastBackupAt = LastBackupAt,
            CustomChecklistItems = CustomChecklistItems?
                .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Title))
                .Select(x => new ChecklistCustomItem
                {
                    Id = string.IsNullOrWhiteSpace(x.Id) ? Guid.NewGuid().ToString("N") : x.Id,
                    Title = x.Title.Trim(),
                    IsDone = x.IsDone
                })
                .ToList() ?? new List<ChecklistCustomItem>()
        };
    }

    private static Dictionary<string, List<string>> CloneStringListDict(Dictionary<string, List<string>>? source)
    {
        var copy = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return copy;
        }

        foreach (var kv in source)
        {
            if (!string.IsNullOrWhiteSpace(kv.Key))
            {
                copy[kv.Key] = kv.Value?.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                    ?? new List<string>();
            }
        }

        return copy;
    }
}

public sealed class ChecklistCustomItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public bool IsDone { get; set; }
}
