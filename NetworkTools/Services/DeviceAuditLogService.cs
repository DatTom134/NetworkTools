using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Ghi và đọc nhật ký thay đổi thiết bị theo định dạng JSONL hàng tháng (append-only).
/// </summary>
public sealed class DeviceAuditLogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly string _auditDirectory;
    private readonly object _syncRoot = new();

    public DeviceAuditLogService(string? auditDirectory = null)
    {
        _auditDirectory = string.IsNullOrWhiteSpace(auditDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetworkTools",
                "audit-logs")
            : auditDirectory;
    }

    public string AuditDirectory => _auditDirectory;

    public void AppendEntries(IEnumerable<DeviceAuditLogEntry> entries)
    {
        List<DeviceAuditLogEntry> list = entries.Where(e => e is not null).ToList();
        if (list.Count == 0)
        {
            return;
        }

        lock (_syncRoot)
        {
            Directory.CreateDirectory(_auditDirectory);
            foreach (IGrouping<string, DeviceAuditLogEntry> monthGroup in list.GroupBy(e => e.Timestamp.ToString("yyyy-MM", CultureInfo.InvariantCulture)))
            {
                string filePath = Path.Combine(_auditDirectory, $"audit-{monthGroup.Key}.jsonl");
                var sb = new StringBuilder();
                foreach (DeviceAuditLogEntry entry in monthGroup)
                {
                    sb.AppendLine(JsonSerializer.Serialize(entry, JsonOptions));
                }

                File.AppendAllText(filePath, sb.ToString(), new UTF8Encoding(false));
            }
        }
    }

    public List<DeviceAuditLogEntry> LoadForDevice(Guid deviceId, string? ipAddress = null, int maxEntries = 200)
    {
        lock (_syncRoot)
        {
            if (!Directory.Exists(_auditDirectory))
            {
                return new List<DeviceAuditLogEntry>();
            }

            string normalizedIp = ipAddress?.Trim() ?? string.Empty;
            var results = new List<DeviceAuditLogEntry>();

            foreach (string file in Directory.GetFiles(_auditDirectory, "audit-*.jsonl").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase))
            {
                foreach (string line in File.ReadLines(file, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    try
                    {
                        DeviceAuditLogEntry? entry = JsonSerializer.Deserialize<DeviceAuditLogEntry>(line, JsonOptions);
                        if (entry is null)
                        {
                            continue;
                        }

                        bool idMatch = deviceId != Guid.Empty && entry.DeviceId == deviceId;
                        bool ipMatch = normalizedIp.Length > 0 &&
                                       string.Equals(entry.IpAddress?.Trim(), normalizedIp, StringComparison.OrdinalIgnoreCase);
                        if (idMatch || ipMatch)
                        {
                            results.Add(entry);
                        }
                    }
                    catch (JsonException)
                    {
                        // Bỏ qua dòng log hỏng để không làm gián đoạn việc tra cứu lịch sử.
                    }
                }
            }

            return results
                .OrderByDescending(e => e.Timestamp)
                .Take(Math.Max(1, maxEntries))
                .ToList();
        }
    }

    public List<DeviceAuditLogEntry> LoadAll(
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? actionFilter = null,
        int maxEntries = 1000)
    {
        lock (_syncRoot)
        {
            if (!Directory.Exists(_auditDirectory))
            {
                return new List<DeviceAuditLogEntry>();
            }

            var results = new List<DeviceAuditLogEntry>();
            foreach (string file in Directory.GetFiles(_auditDirectory, "audit-*.jsonl").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase))
            {
                foreach (string line in File.ReadLines(file, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    try
                    {
                        DeviceAuditLogEntry? entry = JsonSerializer.Deserialize<DeviceAuditLogEntry>(line, JsonOptions);
                        if (entry is null)
                        {
                            continue;
                        }

                        if (fromDate.HasValue && entry.Timestamp.Date < fromDate.Value.Date)
                        {
                            continue;
                        }

                        if (toDate.HasValue && entry.Timestamp.Date > toDate.Value.Date)
                        {
                            continue;
                        }

                        if (!string.IsNullOrWhiteSpace(actionFilter) &&
                            !string.Equals(actionFilter, "Tất cả", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(entry.Action, actionFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        results.Add(entry);
                    }
                    catch (JsonException)
                    {
                    }
                }
            }

            return results
                .OrderByDescending(e => e.Timestamp)
                .Take(Math.Max(1, maxEntries))
                .ToList();
        }
    }

    /// <summary>
    /// So sánh trạng thái trước và sau của danh mục để sinh danh sách bản ghi AuditLog theo từng trường thay đổi.
    /// </summary>
    public static List<DeviceAuditLogEntry> DiffDevices(
        IReadOnlyCollection<InventoryDevice> before,
        IReadOnlyCollection<InventoryDevice> after,
        string source = "ManualEdit",
        string? actor = null,
        DateTime? timestamp = null)
    {
        DateTime now = timestamp ?? DateTime.Now;
        string actorName = string.IsNullOrWhiteSpace(actor) ? Environment.UserName : actor;
        var entries = new List<DeviceAuditLogEntry>();

        Dictionary<Guid, InventoryDevice> beforeById = before
            .Where(d => d.DeviceId != Guid.Empty)
            .GroupBy(d => d.DeviceId)
            .ToDictionary(g => g.Key, g => g.First());

        Dictionary<Guid, InventoryDevice> afterById = after
            .Where(d => d.DeviceId != Guid.Empty)
            .GroupBy(d => d.DeviceId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (InventoryDevice current in after)
        {
            if (!beforeById.TryGetValue(current.DeviceId, out InventoryDevice? previous))
            {
                entries.Add(new DeviceAuditLogEntry
                {
                    Timestamp = now,
                    DeviceId = current.DeviceId,
                    IpAddress = current.IpAddress,
                    Actor = actorName,
                    Source = source,
                    Action = "Created",
                    FieldName = "Thiết bị",
                    OldValue = string.Empty,
                    NewValue = $"{current.IpAddress} ({current.DeviceType})"
                });
                continue;
            }

            CompareField(entries, previous, current, "Địa chỉ IP", previous.IpAddress, current.IpAddress, now, actorName, source);
            CompareField(entries, previous, current, "IP phụ",
                string.Join(", ", previous.AdditionalIps ?? new List<string>()),
                string.Join(", ", current.AdditionalIps ?? new List<string>()),
                now, actorName, source);
            CompareField(entries, previous, current, "Dải mạng", previous.NetworkCidr, current.NetworkCidr, now, actorName, source);
            CompareField(entries, previous, current, "Hostname", previous.Hostname, current.Hostname, now, actorName, source);
            CompareField(entries, previous, current, "Loại thiết bị", previous.DeviceType, current.DeviceType, now, actorName, source);
            CompareField(entries, previous, current, "Hãng", previous.Manufacturer, current.Manufacturer, now, actorName, source);
            CompareField(entries, previous, current, "MAC", previous.MacAddress, current.MacAddress, now, actorName, source);
            CompareField(entries, previous, current, "Vị trí", previous.Location, current.Location, now, actorName, source);
            CompareField(entries, previous, current, "Ghi chú", previous.Notes, current.Notes, now, actorName, source);
            CompareField(entries, previous, current, "Mã tài sản", previous.AssetTag, current.AssetTag, now, actorName, source);
            CompareField(entries, previous, current, "Người phụ trách", previous.Owner, current.Owner, now, actorName, source);
            CompareField(entries, previous, current, "Bộ phận / Phòng ban", previous.Department, current.Department, now, actorName, source);
            CompareField(entries, previous, current, "Trạng thái cấp phát", previous.AllocationState, current.AllocationState, now, actorName, source);
            CompareField(entries, previous, current, "Linh kiện đi kèm",
                string.Join(", ", previous.AttachedComponents ?? new List<string>()),
                string.Join(", ", current.AttachedComponents ?? new List<string>()),
                now, actorName, source);
            CompareCustomAttributes(entries, previous, current, now, actorName, source);
            CompareHardwareProfile(entries, previous, current, now, actorName, source);
        }

        foreach (InventoryDevice removed in before)
        {
            if (!afterById.ContainsKey(removed.DeviceId))
            {
                entries.Add(new DeviceAuditLogEntry
                {
                    Timestamp = now,
                    DeviceId = removed.DeviceId,
                    IpAddress = removed.IpAddress,
                    Actor = actorName,
                    Source = source,
                    Action = "Deleted",
                    FieldName = "Thiết bị",
                    OldValue = $"{removed.IpAddress} ({removed.Hostname} · {removed.DeviceType})",
                    NewValue = string.Empty
                });
            }
        }

        return entries;
    }

    private static void CompareField(
        ICollection<DeviceAuditLogEntry> entries,
        InventoryDevice previous,
        InventoryDevice current,
        string fieldName,
        string? oldValue,
        string? newValue,
        DateTime timestamp,
        string actor,
        string source)
    {
        string oldText = oldValue?.Trim() ?? string.Empty;
        string newText = newValue?.Trim() ?? string.Empty;
        if (string.Equals(oldText, newText, StringComparison.Ordinal))
        {
            return;
        }

        entries.Add(new DeviceAuditLogEntry
        {
            Timestamp = timestamp,
            DeviceId = current.DeviceId,
            IpAddress = current.IpAddress,
            Actor = actor,
            Source = source,
            Action = "Updated",
            FieldName = fieldName,
            OldValue = oldText,
            NewValue = newText
        });
    }

    private static void CompareCustomAttributes(
        ICollection<DeviceAuditLogEntry> entries,
        InventoryDevice previous,
        InventoryDevice current,
        DateTime timestamp,
        string actor,
        string source)
    {
        var prevMap = previous.CustomAttributes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var currMap = current.CustomAttributes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var allKeys = new HashSet<string>(prevMap.Keys, StringComparer.OrdinalIgnoreCase);
        allKeys.UnionWith(currMap.Keys);

        foreach (string key in allKeys)
        {
            prevMap.TryGetValue(key, out string? oldVal);
            currMap.TryGetValue(key, out string? newVal);
            CompareField(entries, previous, current, $"Thuộc tính [{key}]", oldVal, newVal, timestamp, actor, source);
        }
    }

    private static void CompareHardwareProfile(
        ICollection<DeviceAuditLogEntry> entries,
        InventoryDevice previous,
        InventoryDevice current,
        DateTime timestamp,
        string actor,
        string source)
    {
        HardwareProfile? p = previous.Hardware;
        HardwareProfile? c = current.Hardware;
        if (HardwareProfile.AreEqual(p, c)) return;

        CompareField(entries, previous, current, "Phần cứng · Model", p?.Model, c?.Model, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Serial/Service Tag", p?.SerialNumber, c?.SerialNumber, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Hệ điều hành", p?.OperatingSystem, c?.OperatingSystem, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · CPU", p?.Cpu, c?.Cpu, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · RAM", p?.RamSummary, c?.RamSummary, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Ổ cứng", p?.StorageSummary, c?.StorageSummary, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · GPU", p?.Gpu, c?.Gpu, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Mainboard", p?.Mainboard, c?.Mainboard, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Màn hình", p?.DisplaySpec, c?.DisplaySpec, timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Pin (%)", p?.BatteryHealthPercent?.ToString(), c?.BatteryHealthPercent?.ToString(), timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Bảo hành",
            p?.WarrantyUntil?.ToString("dd/MM/yyyy"),
            c?.WarrantyUntil?.ToString("dd/MM/yyyy"),
            timestamp, actor, source);
        CompareField(entries, previous, current, "Phần cứng · Ghi chú nâng cấp", p?.UpgradeNotes, c?.UpgradeNotes, timestamp, actor, source);
    }
}
