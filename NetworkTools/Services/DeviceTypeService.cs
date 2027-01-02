using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetworkTools.Models;

namespace NetworkTools.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HardwareFormFactorRole
{
    None = 0,
    DesktopModular = 1,
    Laptop = 2,
    PrebuiltBox = 3
}

public sealed class DeviceTypeDefinition
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public HardwareFormFactorRole HardwareRole { get; set; } = HardwareFormFactorRole.None;
    public bool IsSystemLocked { get; set; }

    public DeviceTypeDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        HardwareRole = HardwareRole,
        IsSystemLocked = IsSystemLocked
    };
}

public sealed record DeviceTypePreset(string Key, string DisplayName, string Description, IReadOnlyList<string> Types)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Nguồn dữ liệu tập trung cho danh sách Loại thiết bị (lưu tại device-types.json).
/// Sử dụng Id cố định bất biến để khi đổi tên/thêm/xóa/sắp xếp không bao giờ làm lệch nhận dạng.
/// Tương thích ngược hoàn toàn với tệp List&lt;string&gt; cũ.
/// </summary>
public sealed class DeviceTypeService
{
    public const string UnclassifiedType = "Chưa phân loại";
    public const string OtherType = "Khác";
    public const string UnclassifiedId = "sys-unclassified";
    public const string OtherId = "sys-other";

    public static string ActiveUnclassifiedLabel { get; private set; } = UnclassifiedType;

    public static void SetActiveUnclassifiedLabel(string? label)
    {
        ActiveUnclassifiedLabel = string.IsNullOrWhiteSpace(label) ? UnclassifiedType : label.Trim();
    }

    public static bool IsUnclassified(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return true;
        string trimmed = typeName.Trim();
        return string.Equals(trimmed, UnclassifiedType, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, ActiveUnclassifiedLabel, StringComparison.OrdinalIgnoreCase);
    }

    public static void NotifyChanged() => DeviceTypesChanged?.Invoke();

    /// <summary>
    /// Tra cứu Id cố định tương ứng với tên loại thiết bị.
    /// Trả về UnclassifiedId cho nhãn mặc định, Id khớp trong definitions nếu có, hoặc null nếu chưa định nghĩa.
    /// </summary>
    public static string? ResolveTypeId(IReadOnlyList<DeviceTypeDefinition>? definitions, string? typeName)
    {
        if (IsUnclassified(typeName)) return UnclassifiedId;
        string trimmed = typeName!.Trim();
        if (string.Equals(trimmed, OtherType, StringComparison.OrdinalIgnoreCase)) return OtherId;

        if (definitions is not null)
        {
            DeviceTypeDefinition? match = definitions.FirstOrDefault(d =>
                string.Equals(d.Name?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.Id;
            }
        }

        return BuiltInIdsByName.TryGetValue(trimmed, out string? builtInId) ? builtInId : null;
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly Dictionary<string, string> BuiltInIdsByName = new(StringComparer.OrdinalIgnoreCase)
    {
        [UnclassifiedType] = UnclassifiedId,
        [OtherType] = OtherId,
        ["Máy tính"] = "builtin-desktop",
        ["PC"] = "builtin-desktop",
        ["Desktop"] = "builtin-desktop",
        ["Máy tính nhỏ (Mini PC)"] = "builtin-minipc",
        ["Mini PC"] = "builtin-minipc",
        ["MiniPC"] = "builtin-minipc",
        ["Máy tính công nghiệp"] = "builtin-ipc",
        ["IPC"] = "builtin-ipc",
        ["Laptop"] = "builtin-laptop",
        ["Server"] = "builtin-server",
        ["Máy chủ"] = "builtin-server",
        ["Điện thoại"] = "builtin-phone",
        ["Smart Phone"] = "builtin-phone",
        ["Máy in"] = "builtin-printer",
        ["Switch"] = "builtin-switch",
        ["Switch core"] = "builtin-switch-core",
        ["Router Wi-Fi"] = "builtin-router-wifi",
        ["Access Point"] = "builtin-ap",
        ["Firewall"] = "builtin-firewall",
        ["Camera"] = "builtin-camera",
        ["NAS"] = "builtin-nas"
    };

    private readonly string _filePath;

    /// <summary>
    /// Phát ra mỗi khi danh sách loại thiết bị hoặc cấu hình nhóm phần cứng được lưu để mọi trang đồng bộ ngay.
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

    public static bool IsSystemLocked(DeviceTypeDefinition? definition)
    {
        if (definition is null) return false;
        return definition.IsSystemLocked ||
               string.Equals(definition.Id, UnclassifiedId, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(definition.Id, OtherId, StringComparison.OrdinalIgnoreCase) ||
               IsSystemLocked(definition.Name);
    }

    public static HardwareFormFactorRole InferDefaultHardwareRole(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName)) return HardwareFormFactorRole.None;
        string key = typeName.Trim();
        string compact = key.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal);

        if (string.Equals(key, "Laptop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Notebook", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Ultrabook", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "MacBook", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareFormFactorRole.Laptop;
        }

        if (string.Equals(key, "Máy tính", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "PC", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Desktop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Workstation", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Máy để bàn", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Máy bàn", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareFormFactorRole.DesktopModular;
        }

        if (string.Equals(key, "Máy tính nhỏ (Mini PC)", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(compact, "MiniPC", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Máy tính nhỏ", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Máy tính công nghiệp", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "IPC", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(compact, "IndustrialPC", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Server", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "Máy chủ", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(compact, "AllInOne", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "AIO", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(compact, "ThinClient", StringComparison.OrdinalIgnoreCase))
        {
            return HardwareFormFactorRole.PrebuiltBox;
        }

        return HardwareFormFactorRole.None;
    }

    public static string CreateCustomId() => $"custom-{Guid.NewGuid():N}";

    public static DeviceTypeDefinition CreateDefinition(string name, HardwareFormFactorRole? role = null, string? preferredId = null)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        string id = !string.IsNullOrWhiteSpace(preferredId)
            ? preferredId.Trim()
            : BuiltInIdsByName.TryGetValue(trimmed, out string? builtInId)
                ? builtInId
                : CreateCustomId();
        bool locked = string.Equals(id, UnclassifiedId, StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(id, OtherId, StringComparison.OrdinalIgnoreCase) ||
                      IsSystemLocked(trimmed);

        return new DeviceTypeDefinition
        {
            Id = id,
            Name = trimmed,
            HardwareRole = locked ? HardwareFormFactorRole.None : (role ?? InferDefaultHardwareRole(trimmed)),
            IsSystemLocked = locked
        };
    }

    public static HardwareFormFactorRole ResolveHardwareRole(
        IReadOnlyList<DeviceTypeDefinition>? definitions,
        string? deviceTypeId,
        string? deviceTypeName)
    {
        if (definitions is not null && definitions.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(deviceTypeId))
            {
                DeviceTypeDefinition? byId = definitions.FirstOrDefault(d =>
                    string.Equals(d.Id, deviceTypeId.Trim(), StringComparison.OrdinalIgnoreCase));
                if (byId is not null)
                {
                    return byId.HardwareRole;
                }
            }

            if (!string.IsNullOrWhiteSpace(deviceTypeName))
            {
                DeviceTypeDefinition? byName = definitions.FirstOrDefault(d =>
                    string.Equals(d.Name?.Trim(), deviceTypeName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (byName is not null)
                {
                    return byName.HardwareRole;
                }
            }
        }

        return InferDefaultHardwareRole(deviceTypeName);
    }

    public List<DeviceTypeDefinition> LoadDefinitions()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return BuildDefaultDefinitions();
            }

            string json = File.ReadAllText(_filePath);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return BuildDefaultDefinitions();
            }

            JsonElement first = doc.RootElement[0];
            if (first.ValueKind == JsonValueKind.String)
            {
                // Tự động chuyển đổi định dạng List<string> cũ sang List<DeviceTypeDefinition>.
                List<string>? legacy = JsonSerializer.Deserialize<List<string>>(json);
                return NormalizeDefinitions(FromNames(legacy));
            }

            List<DeviceTypeDefinition>? loaded = JsonSerializer.Deserialize<List<DeviceTypeDefinition>>(json, JsonOptions);
            return loaded is null || loaded.Count == 0
                ? BuildDefaultDefinitions()
                : NormalizeDefinitions(loaded);
        }
        catch
        {
            return BuildDefaultDefinitions();
        }
    }

    public List<string> Load() =>
        LoadDefinitions().Select(d => d.Name).ToList();

    public void SaveDefinitions(IEnumerable<DeviceTypeDefinition> definitions, bool notify = true)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        List<DeviceTypeDefinition> normalized = NormalizeDefinitions(definitions);
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        File.WriteAllText(_filePath, json);

        if (notify)
        {
            DeviceTypesChanged?.Invoke();
        }
    }

    public void Save(IEnumerable<string> deviceTypes, bool notify = true)
    {
        // Bảo toàn Id và HardwareRole của các loại đã lưu trước đó khi gọi từ overload List<string>.
        List<DeviceTypeDefinition> existing = LoadDefinitions();
        var byName = existing
            .GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var mapped = new List<DeviceTypeDefinition>();
        foreach (string raw in deviceTypes)
        {
            string trimmed = raw?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) continue;
            mapped.Add(byName.TryGetValue(trimmed, out DeviceTypeDefinition? match)
                ? match.Clone()
                : CreateDefinition(trimmed));
        }

        SaveDefinitions(mapped, notify);
    }

    public static List<DeviceTypeDefinition> BuildDefaultDefinitions() =>
        NormalizeDefinitions(FromNames(DefaultTypes));

    public static IEnumerable<DeviceTypeDefinition> FromNames(IEnumerable<string>? names)
    {
        if (names is null) yield break;
        foreach (string raw in names)
        {
            string trimmed = raw?.Trim() ?? string.Empty;
            if (trimmed.Length == 0) continue;
            yield return CreateDefinition(trimmed);
        }
    }

    public static List<DeviceTypeDefinition> NormalizeDefinitions(IEnumerable<DeviceTypeDefinition>? items)
    {
        string unclassifiedName = string.IsNullOrWhiteSpace(ActiveUnclassifiedLabel)
            ? UnclassifiedType
            : ActiveUnclassifiedLabel.Trim();

        var result = new List<DeviceTypeDefinition>
        {
            new()
            {
                Id = UnclassifiedId,
                Name = unclassifiedName,
                HardwareRole = HardwareFormFactorRole.None,
                IsSystemLocked = true
            }
        };

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            UnclassifiedType,
            unclassifiedName,
            OtherType
        };
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UnclassifiedId, OtherId };

        if (items is not null)
        {
            foreach (DeviceTypeDefinition raw in items)
            {
                string name = raw?.Name?.Trim() ?? string.Empty;
                if (name.Length == 0) continue;
                if (!seenNames.Add(name)) continue;

                string id = string.IsNullOrWhiteSpace(raw!.Id)
                    ? (BuiltInIdsByName.TryGetValue(name, out string? builtInId) ? builtInId : CreateCustomId())
                    : raw.Id.Trim();
                if (!seenIds.Add(id))
                {
                    id = CreateCustomId();
                    seenIds.Add(id);
                }

                bool locked = raw.IsSystemLocked ||
                              string.Equals(id, UnclassifiedId, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(id, OtherId, StringComparison.OrdinalIgnoreCase);

                result.Add(new DeviceTypeDefinition
                {
                    Id = id,
                    Name = name,
                    HardwareRole = locked ? HardwareFormFactorRole.None : raw.HardwareRole,
                    IsSystemLocked = locked
                });
            }
        }

        result.Add(new DeviceTypeDefinition
        {
            Id = OtherId,
            Name = OtherType,
            HardwareRole = HardwareFormFactorRole.None,
            IsSystemLocked = true
        });

        return result;
    }

    /// <summary>
    /// Chuẩn hóa danh sách: loại trùng không phân biệt hoa/thường, luôn giữ "Chưa phân loại" ở đầu và "Khác" ở cuối.
    /// </summary>
    public static List<string> Normalize(IEnumerable<string>? items) =>
        NormalizeDefinitions(FromNames(items)).Select(d => d.Name).ToList();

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

    public static int RenameInInventory(IList<InventoryDevice> devices, string oldName, string newName) =>
        RenameInInventory(devices, typeId: null, oldName, newName);

    public static int RenameInInventory(IList<InventoryDevice> devices, string? typeId, string oldName, string newName)
    {
        string from = oldName?.Trim() ?? string.Empty;
        string to = newName?.Trim() ?? string.Empty;
        string id = typeId?.Trim() ?? string.Empty;
        if (to.Length == 0 || (from.Length == 0 && id.Length == 0) || IsSystemLocked(from))
        {
            return 0;
        }

        int count = 0;
        foreach (InventoryDevice d in devices)
        {
            bool matchById = id.Length > 0 && string.Equals(d.DeviceTypeId?.Trim(), id, StringComparison.OrdinalIgnoreCase);
            bool matchByName = from.Length > 0 && string.Equals(d.DeviceType?.Trim(), from, StringComparison.OrdinalIgnoreCase);
            if (!matchById && !matchByName) continue;

            if (id.Length > 0) d.DeviceTypeId = id;
            d.DeviceType = to;
            count++;
        }
        return count;
    }

    public static int ReplaceInInventory(IList<InventoryDevice> devices, string removedName, string replacementName) =>
        ReplaceInInventory(devices, removedTypeId: null, removedName, replacementTypeId: null, replacementName);

    public static int ReplaceInInventory(
        IList<InventoryDevice> devices,
        string? removedTypeId,
        string removedName,
        string? replacementTypeId,
        string replacementName)
    {
        string from = removedName?.Trim() ?? string.Empty;
        string fromId = removedTypeId?.Trim() ?? string.Empty;
        string to = string.IsNullOrWhiteSpace(replacementName) ? UnclassifiedType : replacementName.Trim();
        string? toId = string.IsNullOrWhiteSpace(replacementTypeId) ? null : replacementTypeId.Trim();
        if ((from.Length == 0 && fromId.Length == 0) || IsSystemLocked(from))
        {
            return 0;
        }

        int count = 0;
        foreach (InventoryDevice d in devices)
        {
            bool matchById = fromId.Length > 0 && string.Equals(d.DeviceTypeId?.Trim(), fromId, StringComparison.OrdinalIgnoreCase);
            bool matchByName = from.Length > 0 && string.Equals(d.DeviceType?.Trim(), from, StringComparison.OrdinalIgnoreCase);
            if (!matchById && !matchByName) continue;

            d.DeviceTypeId = toId;
            d.DeviceType = to;
            count++;
        }
        return count;
    }
}
