using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed record DeviceTypePreset(string Key, string DisplayName, string Description, IReadOnlyList<string> Types);

/// <summary>
/// Nguồn dữ liệu tập trung cho danh sách Loại thiết bị (lưu tại device-types.json).
/// Bảo toàn 2 loại hệ thống bắt buộc ("Chưa phân loại", "Khác") và hỗ trợ bộ mẫu theo ngành nghề.
/// </summary>
public sealed class DeviceTypeService
{
    public const string UnclassifiedType = "Chưa phân loại";
    public const string OtherType = "Khác";
    public static string ActiveUnclassifiedLabel { get; private set; } = UnclassifiedType;

    public static void SetActiveUnclassifiedLabel(string? label)
    {
        ActiveUnclassifiedLabel = string.IsNullOrWhiteSpace(label) ? UnclassifiedType : label.Trim();
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;

    /// <summary>
    /// Phát ra mỗi khi danh sách loại thiết bị được lưu hoặc thay đổi để mọi trang đồng bộ ngay lập tức.
    /// </summary>
    public static event Action? DeviceTypesChanged;

    public static IReadOnlyList<string> DefaultTypes { get; } = new[]
    {
        UnclassifiedType,
        "Máy tính",
        "Máy tính nhỏ (Mini PC)",
        "Máy tính công nghiệp",
        "Máy in",
        "Switch",
        "Switch core",
        "Router Wi-Fi",
        "Access Point",
        "Firewall",
        "Laptop",
        "Điện thoại",
        "Camera",
        "Server",
        "NAS",
        OtherType
    };

    public static IReadOnlyList<DeviceTypePreset> Presets { get; } = new[]
    {
        new DeviceTypePreset(
            "Default",
            "Tiêu chuẩn (đầy đủ)",
            "Danh sách 16 loại thiết bị mặc định của NetworkTools.",
            DefaultTypes),
        new DeviceTypePreset(
            "Office",
            "Văn phòng cơ bản",
            "Gọn nhẹ cho doanh nghiệp văn phòng: PC, Laptop, Máy in, Wi-Fi, Switch, Camera, Server, NAS.",
            new[]
            {
                UnclassifiedType, "Máy tính", "Laptop", "Máy in", "Router Wi-Fi",
                "Access Point", "Switch", "Camera", "Điện thoại", "Server", "NAS", OtherType
            }),
        new DeviceTypePreset(
            "Factory",
            "Nhà máy / Công nghiệp",
            "Bổ sung thiết bị OT/IoT: Máy tính công nghiệp, PLC, Biến tần, Cảm biến IoT, AGV, Máy chấm công.",
            new[]
            {
                UnclassifiedType, "Máy tính", "Máy tính nhỏ (Mini PC)", "Máy tính công nghiệp",
                "PLC", "Biến tần", "Cảm biến IoT", "AGV / Robot", "Máy chấm công",
                "Máy in", "Switch", "Switch core", "Router Wi-Fi", "Access Point",
                "Firewall", "Camera", "Server", "NAS", OtherType
            }),
        new DeviceTypePreset(
            "Hospitality",
            "Bệnh viện / Khách sạn",
            "Bổ sung Tổng đài IP, Máy POS, IPTV, Kiosk, Thiết bị y tế.",
            new[]
            {
                UnclassifiedType, "Máy tính", "Laptop", "Máy in", "Tổng đài IP",
                "Máy POS", "IPTV", "Kiosk", "Thiết bị y tế",
                "Router Wi-Fi", "Access Point", "Switch", "Firewall", "Camera", "Server", "NAS", OtherType
            })
    };

    public DeviceTypeService(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools",
            "device-types.json");
    }

    public static bool IsSystemLocked(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return false;
        string trimmed = typeName.Trim();
        return string.Equals(trimmed, UnclassifiedType, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, ActiveUnclassifiedLabel, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, OtherType, StringComparison.OrdinalIgnoreCase);
    }

    public List<string> Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return Normalize(DefaultTypes);
            }

            string json = File.ReadAllText(_filePath);
            List<string>? loaded = JsonSerializer.Deserialize<List<string>>(json);
            return loaded is null || loaded.Count == 0
                ? Normalize(DefaultTypes)
                : Normalize(loaded);
        }
        catch
        {
            return Normalize(DefaultTypes);
        }
    }

    public void Save(IEnumerable<string> deviceTypes, bool notify = true)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        List<string> normalized = Normalize(deviceTypes);
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(_filePath, json);

        if (notify)
        {
            DeviceTypesChanged?.Invoke();
        }
    }

    /// <summary>
    /// Chuẩn hóa danh sách: loại trùng không phân biệt hoa/thường, luôn giữ "Chưa phân loại" ở đầu và "Khác" ở cuối.
    /// </summary>
    public static List<string> Normalize(IEnumerable<string>? items)
    {
        var result = new List<string> { UnclassifiedType };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UnclassifiedType, OtherType };

        if (items is not null)
        {
            foreach (string raw in items)
            {
                string trimmed = raw?.Trim() ?? string.Empty;
                if (trimmed.Length == 0) continue;
                if (seen.Add(trimmed))
                {
                    result.Add(trimmed);
                }
            }
        }

        result.Add(OtherType);
        return result;
    }

    /// <summary>
    /// Gộp thêm các loại thiết bị đang xuất hiện trong dữ liệu thực tế (khi mở CSV/dữ liệu công ty khác)
    /// mà không ghi đè làm mất loại thiết bị cũ.
    /// </summary>
    public static List<string> MergeWithExtra(IEnumerable<string> configuredTypes, string? currentValue)
    {
        List<string> list = Normalize(configuredTypes);
        string trimmed = currentValue?.Trim() ?? string.Empty;
        if (trimmed.Length > 0 && !list.Any(t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            int insertIndex = Math.Max(1, list.Count - 1); // Chèn trước "Khác"
            list.Insert(insertIndex, trimmed);
        }
        return list;
    }

    public static int RenameInInventory(IList<InventoryDevice> devices, string oldName, string newName)
    {
        string from = oldName?.Trim() ?? string.Empty;
        string to = newName?.Trim() ?? string.Empty;
        if (from.Length == 0 || to.Length == 0 || IsSystemLocked(from))
        {
            return 0;
        }

        int count = 0;
        foreach (InventoryDevice d in devices)
        {
            if (string.Equals(d.DeviceType?.Trim(), from, StringComparison.OrdinalIgnoreCase))
            {
                d.DeviceType = to;
                count++;
            }
        }
        return count;
    }

    public static int ReplaceInInventory(IList<InventoryDevice> devices, string removedName, string replacementName)
    {
        string from = removedName?.Trim() ?? string.Empty;
        string to = string.IsNullOrWhiteSpace(replacementName) ? UnclassifiedType : replacementName.Trim();
        if (from.Length == 0 || IsSystemLocked(from))
        {
            return 0;
        }

        int count = 0;
        foreach (InventoryDevice d in devices)
        {
            if (string.Equals(d.DeviceType?.Trim(), from, StringComparison.OrdinalIgnoreCase))
            {
                d.DeviceType = to;
                count++;
            }
        }
        return count;
    }
}
