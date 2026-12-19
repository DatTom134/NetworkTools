using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed class CsvImportTable
{
    public IReadOnlyList<string> Headers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Array.Empty<IReadOnlyList<string>>();
}

public sealed record CsvImportResult(
    List<InventoryDevice> MergedDevices,
    int AddedCount,
    int UpdatedCount,
    int SkippedCount);

/// <summary>
/// Đọc CSV không đồng nhất (nhiều cột/định dạng khác nhau từ Excel) và ánh xạ linh hoạt sang InventoryDevice.
/// </summary>
public sealed class CsvDeviceImportService
{
    public static readonly string[] TargetFields =
    {
        "(Bỏ qua)",
        "Tên thiết bị / Hostname",
        "Địa chỉ IPv4",
        "Loại thiết bị",
        "Dải mạng CIDR",
        "MAC Address",
        "Hãng sản xuất",
        "Mã tài sản (AssetTag)",
        "Người / Bộ phận phụ trách",
        "Vị trí",
        "Trạng thái cấp phát",
        "Linh kiện đi kèm",
        "Ghi chú",
        "Thuộc tính mở rộng (CustomAttribute)"
    };

    public CsvImportTable ParseFile(string filePath)
    {
        string content = File.ReadAllText(filePath, Encoding.UTF8);
        return ParseContent(content);
    }

    public CsvImportTable ParseContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new CsvImportTable();
        }

        char delimiter = DetectDelimiter(content);
        List<List<string>> records = ParseRecords(content, delimiter);
        if (records.Count == 0)
        {
            return new CsvImportTable();
        }

        List<string> headers = records[0]
            .Select((h, idx) => string.IsNullOrWhiteSpace(h) ? $"Cột {idx + 1}" : h.Trim())
            .ToList();

        var dataRows = new List<IReadOnlyList<string>>();
        for (int i = 1; i < records.Count; i++)
        {
            List<string> row = records[i];
            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            while (row.Count < headers.Count)
            {
                row.Add(string.Empty);
            }

            dataRows.Add(row);
        }

        return new CsvImportTable
        {
            Headers = headers,
            Rows = dataRows
        };
    }

    public static string SuggestTargetField(string csvHeader)
    {
        string h = csvHeader.Trim().ToLowerInvariant();
        if (h.Contains("ip") && !h.Contains("nvr")) return "Địa chỉ IPv4";
        if (h.Contains("hostname") || h.Contains("tên máy") || h.Contains("tên thiết bị") || h == "name" || h == "device") return "Tên thiết bị / Hostname";
        if (h.Contains("loại") || h.Contains("type") || h.Contains("category")) return "Loại thiết bị";
        if (h.Contains("cidr") || h.Contains("subnet") || h.Contains("dải mạng") || h.Contains("network")) return "Dải mạng CIDR";
        if (h.Contains("mac")) return "MAC Address";
        if (h.Contains("hãng") || h.Contains("vendor") || h.Contains("manufacturer") || h.Contains("brand")) return "Hãng sản xuất";
        if (h.Contains("tài sản") || h.Contains("asset") || h.Contains("mã ts") || h == "code") return "Mã tài sản (AssetTag)";
        if (h.Contains("phụ trách") || h.Contains("người dùng") || h.Contains("owner") || h.Contains("user") || h.Contains("phòng ban")) return "Người / Bộ phận phụ trách";
        if (h.Contains("vị trí") || h.Contains("location") || h.Contains("khu vực") || h.Contains("rack") || h.Contains("phòng")) return "Vị trí";
        if (h.Contains("cấp phát") || h.Contains("allocation")) return "Trạng thái cấp phát";
        if (h.Contains("linh kiện") || h.Contains("màn hình") || h.Contains("component") || h.Contains("peripheral")) return "Linh kiện đi kèm";
        if (h.Contains("ghi chú") || h.Contains("note") || h.Contains("remark") || h.Contains("mô tả")) return "Ghi chú";
        return "Thuộc tính mở rộng (CustomAttribute)";
    }

    public CsvImportResult ImportAndMerge(
        CsvImportTable table,
        IReadOnlyDictionary<int, string> columnMappings,
        IReadOnlyCollection<InventoryDevice> existingDevices)
    {
        List<InventoryDevice> merged = existingDevices.Select(CloneDevice).ToList();
        int added = 0;
        int updated = 0;
        int skipped = 0;

        foreach (IReadOnlyList<string> row in table.Rows)
        {
            string? hostname = null;
            var ips = new List<string>();
            string? deviceType = null;
            string? cidr = null;
            string? mac = null;
            string? manufacturer = null;
            string? assetTag = null;
            string? owner = null;
            string? location = null;
            string? allocationState = null;
            var components = new List<string>();
            string? notes = null;
            var customAttrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int col = 0; col < table.Headers.Count && col < row.Count; col++)
            {
                if (!columnMappings.TryGetValue(col, out string? target) || string.IsNullOrWhiteSpace(target) || target == "(Bỏ qua)")
                {
                    continue;
                }

                string val = row[col]?.Trim() ?? string.Empty;
                if (val.Length == 0)
                {
                    continue;
                }

                switch (target)
                {
                    case "Tên thiết bị / Hostname":
                        hostname = val;
                        break;
                    case "Địa chỉ IPv4":
                        foreach (string token in val.Split(new[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string candidate = token.Trim();
                            if (IPAddress.TryParse(candidate, out IPAddress? parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
                            {
                                if (!ips.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                                {
                                    ips.Add(candidate);
                                }
                            }
                        }
                        break;
                    case "Loại thiết bị":
                        deviceType = NormalizeDeviceType(val);
                        break;
                    case "Dải mạng CIDR":
                        cidr = val;
                        break;
                    case "MAC Address":
                        mac = val;
                        break;
                    case "Hãng sản xuất":
                        manufacturer = val;
                        break;
                    case "Mã tài sản (AssetTag)":
                        assetTag = val;
                        break;
                    case "Người / Bộ phận phụ trách":
                        owner = val;
                        break;
                    case "Vị trí":
                        location = val;
                        break;
                    case "Trạng thái cấp phát":
                        allocationState = NormalizeAllocationState(val);
                        break;
                    case "Linh kiện đi kèm":
                        foreach (string comp in val.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string trimmed = comp.Trim();
                            if (trimmed.Length > 0) components.Add(trimmed);
                        }
                        break;
                    case "Ghi chú":
                        notes = val;
                        break;
                    case "Thuộc tính mở rộng (CustomAttribute)":
                        customAttrs[table.Headers[col]] = val;
                        break;
                }
            }

            if (ips.Count == 0 && string.IsNullOrWhiteSpace(hostname) && string.IsNullOrWhiteSpace(assetTag))
            {
                skipped++;
                continue;
            }

            InventoryDevice? match = null;
            if (!string.IsNullOrWhiteSpace(assetTag))
            {
                match = merged.FirstOrDefault(d => string.Equals(d.AssetTag?.Trim(), assetTag, StringComparison.OrdinalIgnoreCase));
            }

            if (match is null && ips.Count > 0)
            {
                match = merged.FirstOrDefault(d => d.AllAssignedIps.Any(a => string.Equals(a, ips[0], StringComparison.OrdinalIgnoreCase)));
            }

            if (match is null)
            {
                var created = new InventoryDevice
                {
                    DeviceId = Guid.NewGuid(),
                    IpAddress = ips.Count > 0 ? ips[0] : "—",
                    AdditionalIps = ips.Skip(1).ToList(),
                    Hostname = string.IsNullOrWhiteSpace(hostname) ? "—" : hostname,
                    DeviceType = string.IsNullOrWhiteSpace(deviceType) ? "Chưa phân loại" : deviceType,
                    NetworkCidr = cidr ?? (ips.Count > 0 ? InferCidr24(ips[0]) : string.Empty),
                    MacAddress = string.IsNullOrWhiteSpace(mac) ? "—" : mac,
                    Manufacturer = string.IsNullOrWhiteSpace(manufacturer) ? "—" : manufacturer,
                    AssetTag = assetTag ?? string.Empty,
                    Owner = owner ?? string.Empty,
                    Location = location ?? string.Empty,
                    AllocationState = allocationState ?? "Đang sử dụng",
                    AttachedComponents = components,
                    Notes = notes ?? string.Empty,
                    CustomAttributes = customAttrs,
                    FirstSeen = DateTime.Now,
                    LastSeen = DateTime.MinValue,
                    OpenTcpPorts = "Not scanned"
                };
                merged.Add(created);
                added++;
            }
            else
            {
                if (ips.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(match.IpAddress) || match.IpAddress == "—")
                    {
                        match.IpAddress = ips[0];
                        foreach (string extra in ips.Skip(1))
                        {
                            if (!match.AdditionalIps.Contains(extra, StringComparer.OrdinalIgnoreCase))
                            {
                                match.AdditionalIps.Add(extra);
                            }
                        }
                    }
                    else
                    {
                        foreach (string ip in ips)
                        {
                            if (!string.Equals(match.IpAddress, ip, StringComparison.OrdinalIgnoreCase) &&
                                !match.AdditionalIps.Contains(ip, StringComparer.OrdinalIgnoreCase))
                            {
                                match.AdditionalIps.Add(ip);
                            }
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(hostname)) match.Hostname = hostname;
                if (!string.IsNullOrWhiteSpace(deviceType)) match.DeviceType = deviceType;
                if (!string.IsNullOrWhiteSpace(cidr)) match.NetworkCidr = cidr;
                if (!string.IsNullOrWhiteSpace(mac)) match.MacAddress = mac;
                if (!string.IsNullOrWhiteSpace(manufacturer)) match.Manufacturer = manufacturer;
                if (!string.IsNullOrWhiteSpace(assetTag)) match.AssetTag = assetTag;
                if (!string.IsNullOrWhiteSpace(owner)) match.Owner = owner;
                if (!string.IsNullOrWhiteSpace(location)) match.Location = location;
                if (!string.IsNullOrWhiteSpace(allocationState)) match.AllocationState = allocationState;
                if (!string.IsNullOrWhiteSpace(notes)) match.Notes = notes;
                foreach (string comp in components)
                {
                    if (!match.AttachedComponents.Contains(comp, StringComparer.OrdinalIgnoreCase))
                    {
                        match.AttachedComponents.Add(comp);
                    }
                }
                foreach (KeyValuePair<string, string> pair in customAttrs)
                {
                    match.CustomAttributes[pair.Key] = pair.Value;
                }
                updated++;
            }
        }

        return new CsvImportResult(merged, added, updated, skipped);
    }

    private static string NormalizeDeviceType(string raw)
    {
        string v = raw.Trim().ToLowerInvariant();
        if (v is "pc" or "desktop" or "máy tính bàn" or "may tinh") return "Máy tính";
        if (v.Contains("mini") || v == "nuc") return "Máy tính nhỏ (Mini PC)";
        if (v.Contains("công nghiệp") || v == "ipc" || v.Contains("industrial")) return "Máy tính công nghiệp";
        if (v.Contains("in") || v.Contains("print")) return "Máy in";
        if (v.Contains("core")) return "Switch core";
        if (v.Contains("switch") || v == "sw") return "Switch";
        if (v.Contains("router") || v.Contains("wifi") || v.Contains("wi-fi")) return "Router Wi-Fi";
        if (v.Contains("access point") || v == "ap") return "Access Point";
        if (v.Contains("firewall") || v == "fw") return "Firewall";
        if (v.Contains("laptop") || v.Contains("notebook")) return "Laptop";
        if (v.Contains("điện thoại") || v.Contains("phone") || v.Contains("mobile")) return "Điện thoại";
        if (v.Contains("cam") || v.Contains("cctv")) return "Camera";
        if (v.Contains("server") || v.Contains("máy chủ")) return "Server";
        if (v.Contains("nas") || v.Contains("storage")) return "NAS";
        return raw.Trim();
    }

    private static string NormalizeAllocationState(string raw)
    {
        string v = raw.Trim().ToLowerInvariant();
        if (v.Contains("giữ") || v.Contains("tạm vắng") || v.Contains("reserve") || v.Contains("roam")) return "Giữ chỗ / Tạm vắng";
        if (v.Contains("thu hồi") || v.Contains("release") || v.Contains("trống")) return "Đã thu hồi";
        return "Đang sử dụng";
    }

    private static string InferCidr24(string ip)
    {
        string[] octets = ip.Split('.');
        return octets.Length == 4 ? $"{octets[0]}.{octets[1]}.{octets[2]}.0/24" : string.Empty;
    }

    private static char DetectDelimiter(string content)
    {
        string firstLine = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        int commas = firstLine.Count(c => c == ',');
        int semis = firstLine.Count(c => c == ';');
        int tabs = firstLine.Count(c => c == '\t');
        if (tabs > commas && tabs > semis) return '\t';
        if (semis > commas) return ';';
        return ',';
    }

    private static List<List<string>> ParseRecords(string content, char delimiter)
    {
        var records = new List<List<string>>();
        var currentRow = new List<string>();
        var currentField = new StringBuilder();
        bool inQuotes = false;

        int i = content.Length > 0 && content[0] == '\uFEFF' ? 1 : 0;
        for (; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == delimiter)
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                    {
                        i++;
                    }

                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    records.Add(currentRow);
                    currentRow = new List<string>();
                }
                else
                {
                    currentField.Append(c);
                }
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            records.Add(currentRow);
        }

        return records;
    }

    private static InventoryDevice CloneDevice(InventoryDevice d) => new()
    {
        DeviceId = d.DeviceId == Guid.Empty ? Guid.NewGuid() : d.DeviceId,
        AssetTag = d.AssetTag,
        Owner = d.Owner,
        AllocationState = string.IsNullOrWhiteSpace(d.AllocationState) ? "Đang sử dụng" : d.AllocationState,
        AttachedComponents = d.AttachedComponents is not null ? new List<string>(d.AttachedComponents) : new List<string>(),
        CustomAttributes = d.CustomAttributes is not null
            ? new Dictionary<string, string>(d.CustomAttributes, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        AdditionalIps = d.AdditionalIps is not null ? new List<string>(d.AdditionalIps) : new List<string>(),
        IpAddress = d.IpAddress,
        Hostname = d.Hostname,
        MacAddress = d.MacAddress,
        Manufacturer = d.Manufacturer,
        DeviceType = d.DeviceType,
        OpenTcpPorts = d.OpenTcpPorts,
        TcpRefusedPortCount = d.TcpRefusedPortCount,
        Status = d.Status,
        PingMs = d.PingMs,
        LastSeen = d.LastSeen,
        FirstSeen = d.FirstSeen,
        Notes = d.Notes,
        NetworkCidr = d.NetworkCidr,
        Location = d.Location,
        LastProbeAt = d.LastProbeAt,
        LastProbeMethod = d.LastProbeMethod,
        LastProbeSummary = d.LastProbeSummary,
        LastStatusReason = d.LastStatusReason
    };
}
