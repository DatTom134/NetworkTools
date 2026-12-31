using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using NetworkTools.Models;

namespace NetworkTools.Services;

public enum IncidentSeverity
{
    Critical,
    Warning,
    Info
}

public sealed record DashboardIncident(
    IncidentSeverity Severity,
    string Category,
    string Title,
    string Detail,
    string Recommendation,
    Guid? PrimaryDeviceId,
    string? IpAddress,
    bool CanDismiss = false,
    DateTime? DetectedAt = null);

public sealed record SubnetHealthItem(
    string NetworkCidr,
    int TotalHosts,
    int UsedCount,
    int FreeCount,
    double UsagePercent,
    bool IsNearFull);

public sealed record DashboardSnapshot(
    int TotalManagedDevices,
    int OnlineCount,
    int OfflineCount,
    int RemoteVpnCount,
    int FreeIpCount,
    int DuplicateIpCount,
    int TransmissionIssueCount,
    int UnknownRecentCount,
    int MissingProfileCount,
    DateTime? LastBackupAt,
    bool BackupOverdue,
    IReadOnlyList<DashboardIncident> Incidents,
    IReadOnlyList<SubnetHealthItem> Subnets,
    IReadOnlyList<WatchlistStateSnapshot> WatchlistStates,
    IReadOnlyList<InventoryDevice> UnknownRecentDevices);

/// <summary>
/// Tổng hợp dữ liệu sức khỏe mạng cho trang Tổng quan (Dashboard).
/// Toàn bộ logic là pure function để chạy an toàn trong Task.Run và dễ kiểm thử đơn vị.
/// </summary>
public static class DashboardAnalyticsService
{
    public static DashboardSnapshot BuildSnapshot(
        IReadOnlyList<InventoryDevice> allDevices,
        IpMacBindingState? bindingState,
        IReadOnlyList<WatchlistStateSnapshot> watchlistStates,
        AppSettings settings,
        DateTime now)
    {
        List<InventoryDevice> managed = allDevices.Where(d => d.IsManagedDevice).ToList();
        var deviceById = allDevices.ToDictionary(d => d.DeviceId);

        int onlineCount = managed.Count(d => d.CurrentStatus is "ICMP phản hồi" or "TCP có dịch vụ mở");
        int offlineCount = managed.Count(d => d.CurrentStatus == "Không phản hồi");
        int remoteVpnCount = managed.Count(d =>
            string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.RemoteVpnState, StringComparison.OrdinalIgnoreCase));
        int freeIpCount = allDevices.Count(d =>
            string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.AvailableState, StringComparison.OrdinalIgnoreCase) &&
            !d.IsManagedDevice);

        var incidents = new List<DashboardIncident>();

        // 1) Xung đột trùng IP trong hồ sơ (chỉ xét thiết bị đang quản lý, IPv4 hợp lệ, distinct DeviceId >= 2)
        var ipHolders = new Dictionary<string, List<InventoryDevice>>(StringComparer.OrdinalIgnoreCase);
        foreach (InventoryDevice device in managed)
        {
            foreach (string rawIp in device.AllAssignedIps)
            {
                if (!IsValidIpv4(rawIp)) continue;
                string ip = rawIp.Trim();
                if (!ipHolders.TryGetValue(ip, out List<InventoryDevice>? list))
                {
                    list = new List<InventoryDevice>();
                    ipHolders[ip] = list;
                }
                if (list.All(x => x.DeviceId != device.DeviceId))
                {
                    list.Add(device);
                }
            }
        }

        var conflictedIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in ipHolders.Where(kv => kv.Value.Count >= 2).OrderBy(kv => Ipv4AddressSortKey.Calculate(kv.Key)))
        {
            conflictedIps.Add(kv.Key);
            string pairText = string.Join("  ⚔  ", kv.Value.Select(FormatDeviceShort));
            incidents.Add(new DashboardIncident(
                IncidentSeverity.Critical,
                "Trùng IP (Hồ sơ)",
                $"Xung đột IP {kv.Key}",
                pairText,
                "Kiểm tra và giải phóng hoặc gắn lại đúng IP trong Hồ sơ thiết bị.",
                kv.Value[0].DeviceId,
                kv.Key));
        }

        // 2) Xung đột ARP/MAC ngoài mạng (từ IpMacBindingState)
        if (bindingState?.CurrentBindings is not null)
        {
            var conflictGroups = bindingState.CurrentBindings
                .Where(b => b.Status == BindingStatus.Conflict && IsValidIpv4(b.IpAddress))
                .GroupBy(b => b.IpAddress.Trim(), StringComparer.OrdinalIgnoreCase);

            foreach (IGrouping<string, CurrentBinding> group in conflictGroups)
            {
                if (conflictedIps.Contains(group.Key)) continue;
                List<string> macs = group
                    .Select(b => b.MacAddress?.Trim() ?? string.Empty)
                    .Where(HasRealMac)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (macs.Count < 2) continue;

                conflictedIps.Add(group.Key);
                var descriptions = macs.Select(mac =>
                {
                    InventoryDevice? matched = managed.FirstOrDefault(d =>
                        string.Equals(d.MacAddress?.Trim(), mac, StringComparison.OrdinalIgnoreCase));
                    return matched is not null
                        ? FormatDeviceShort(matched)
                        : $"Thiết bị lạ (MAC {mac})";
                }).ToList();

                InventoryDevice? primary = managed.FirstOrDefault(d =>
                    string.Equals(d.IpAddress?.Trim(), group.Key, StringComparison.OrdinalIgnoreCase));

                incidents.Add(new DashboardIncident(
                    IncidentSeverity.Critical,
                    "Xung đột ARP/MAC",
                    $"Nhiều MAC dùng chung IP {group.Key}",
                    string.Join("  ⚔  ", descriptions),
                    "Kiểm tra cổng Switch / thiết bị cấp IP tĩnh trùng nhau trong mạng LAN.",
                    primary?.DeviceId,
                    group.Key));
            }
        }

        int duplicateIpCount = conflictedIps.Count;

        // 3) Sự cố đường truyền từ WatchlistMonitorService (lịch sử 15 mẫu Ping)
        int transmissionIssues = 0;
        foreach (WatchlistStateSnapshot w in watchlistStates)
        {
            if (w.HealthStatus == "Mất kết nối")
            {
                transmissionIssues++;
                incidents.Add(new DashboardIncident(
                    IncidentSeverity.Critical,
                    "Mất kết nối",
                    $"{w.Hostname} ({w.IpAddress})",
                    $"Không phản hồi {w.ConsecutiveFailures} lần liên tiếp · Loss {w.PacketLossPercent:0.#}%",
                    "Nghi đứt/rút dây mạng, mất nguồn hoặc tắt máy. Kiểm tra cổng Switch & nguồn điện.",
                    w.DeviceId,
                    w.IpAddress));
            }
            else if (w.HealthStatus == "Chập chờn")
            {
                transmissionIssues++;
                incidents.Add(new DashboardIncident(
                    IncidentSeverity.Warning,
                    "Chập chờn",
                    $"{w.Hostname} ({w.IpAddress})",
                    $"Đổi trạng thái Online↔Offline {w.FlapCount} lần / {w.RecentSamples.Count} mẫu · Loss {w.PacketLossPercent:0.#}%",
                    "Nghi lỏng đầu RJ45, gãy ngầm lõi dây hoặc cổng Switch chập chờn.",
                    w.DeviceId,
                    w.IpAddress));
            }
            else if (w.HealthStatus == "Suy hao")
            {
                transmissionIssues++;
                string avgText = w.AvgRttMs.HasValue ? $"{w.AvgRttMs.Value} ms" : "—";
                incidents.Add(new DashboardIncident(
                    IncidentSeverity.Warning,
                    "Suy hao / Trễ cao",
                    $"{w.Hostname} ({w.IpAddress})",
                    $"Loss {w.PacketLossPercent:0.#}% · RTT TB {avgText} · Jitter {w.JitterMs:0.#} ms",
                    "Nghi dây bị gấp, nhiễu điện từ hoặc nghẽn đường truyền Switch.",
                    w.DeviceId,
                    w.IpAddress));
            }
        }

        // 3b) Máy "Lưu kho / Chờ cấp" hoạt động lại trong khoảng InStorageAlertRetentionHours (trực tiếp HOẶC khớp MAC khi đổi IP DHCP)
        int retentionHours = Math.Clamp(settings.InStorageAlertRetentionHours <= 0 ? 72 : settings.InStorageAlertRetentionHours, 1, 720);
        var devicesByMac = allDevices
            .Where(d => HasRealMac(d.MacAddress))
            .GroupBy(d => NormalizeMac(d.MacAddress), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (InventoryDevice stock in allDevices.Where(d =>
                     string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.InStorageState, StringComparison.OrdinalIgnoreCase)))
        {
            DateTime latestSeen = stock.LastSeen;
            string? matchedNewIp = null;

            if (HasRealMac(stock.MacAddress) &&
                devicesByMac.TryGetValue(NormalizeMac(stock.MacAddress), out List<InventoryDevice>? sameMacList))
            {
                foreach (InventoryDevice other in sameMacList)
                {
                    if (other.DeviceId == stock.DeviceId) continue;
                    if (other.LastSeen > latestSeen)
                    {
                        latestSeen = other.LastSeen;
                        if (IsValidIpv4(other.IpAddress) &&
                            !string.Equals(other.IpAddress?.Trim(), stock.IpAddress?.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            matchedNewIp = other.IpAddress!.Trim();
                        }
                    }
                }
            }

            if (latestSeen == DateTime.MinValue) continue;
            double ageHours = (now - latestSeen).TotalHours;
            if (ageHours < 0 || ageHours > retentionHours) continue;

            // Bỏ qua nếu IT đã xác nhận "Đang bảo trì" cho đúng phiên hoạt động này.
            if (stock.StorageAlertDismissedForSeenAt.HasValue && latestSeen <= stock.StorageAlertDismissedForSeenAt.Value)
            {
                continue;
            }

            transmissionIssues++;
            string stockName = string.IsNullOrWhiteSpace(stock.Hostname) || stock.Hostname == "—"
                ? (stock.IpAddress ?? "Thiết bị lưu kho")
                : stock.Hostname.Trim();
            string seenDetail = matchedNewIp is not null
                ? $"Khớp MAC {stock.MacAddress} tại IP mới {matchedNewIp} lúc {latestSeen:HH:mm dd/MM/yyyy} (tự ẩn sau {retentionHours}h)."
                : $"Phản hồi lúc {latestSeen:HH:mm dd/MM/yyyy} ({stock.IpAddress}) · tự ẩn sau {retentionHours}h.";

            incidents.Add(new DashboardIncident(
                IncidentSeverity.Warning,
                "Lưu kho hoạt động",
                stockName,
                seenDetail,
                "Nếu có nhân viên mới sử dụng, hãy cập nhật Người dùng / Bộ phận và chuyển sang Đang sử dụng.",
                stock.DeviceId,
                matchedNewIp ?? stock.IpAddress,
                CanDismiss: true,
                DetectedAt: latestSeen));
        }

        // 4) Sức khỏe dải mạng CIDR (bỏ qua "VPN / Từ xa", "Chưa gán dải mạng" và prefix ngoài [16..30])
        var subnets = new List<SubnetHealthItem>();
        var calc = new NetworkCalculator();
        foreach (IGrouping<string, InventoryDevice> grp in allDevices
                     .Where(d => !string.IsNullOrWhiteSpace(d.NetworkCidr))
                     .GroupBy(d => d.NetworkCidr.Trim(), StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!TryParseUsableCidr(grp.Key, out string netIp, out int prefix))
            {
                continue;
            }

            SubnetInfo info = calc.CalculateSubnet(netIp, prefix);
            int totalHosts = (int)Math.Min(int.MaxValue, info.UsableHosts);
            if (totalHosts <= 0) continue;

            int usedCount = grp
                .Where(d => d.IsManagedDevice && d.IsIpAllocated)
                .SelectMany(d => d.AllAssignedIps)
                .Where(IsValidIpv4)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            int freeCount = Math.Max(0, totalHosts - usedCount);
            double pct = Math.Round(Math.Min(100.0, usedCount * 100.0 / totalHosts), 1);
            subnets.Add(new SubnetHealthItem(grp.Key, totalHosts, usedCount, freeCount, pct, pct >= 85.0));
        }

        // 5) Thiết bị lạ mới xuất hiện trong 24h (loại trừ Rảnh, VPN, Lưu kho và USB/Local!)
        List<InventoryDevice> unknownRecent = allDevices
            .Where(d =>
                !string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.AvailableState, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.RemoteVpnState, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.InStorageState, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.DirectLocalState, StringComparison.OrdinalIgnoreCase) &&
                d.FirstSeen != DateTime.MinValue &&
                (now - d.FirstSeen).TotalHours is >= 0 and <= 24 &&
                (d.LastSeen != DateTime.MinValue || HasRealMac(d.MacAddress)) &&
                string.IsNullOrWhiteSpace(d.AssetTag) &&
                string.IsNullOrWhiteSpace(d.Owner) &&
                DepartmentService.IsSystemDefault(d.Department))
            .OrderByDescending(d => d.FirstSeen)
            .Take(20)
            .ToList();

        // Lưu kho / Chờ cấp bản chất chưa có người dùng nên không bắt buộc Owner/Department.
        int missingProfile = managed.Count(d =>
        {
            bool missingType = string.IsNullOrWhiteSpace(d.DeviceType) || d.DeviceType == "Chưa phân loại";
            if (string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.InStorageState, StringComparison.OrdinalIgnoreCase))
            {
                return missingType;
            }
            return missingType ||
                   DepartmentService.IsSystemDefault(d.Department) ||
                   string.IsNullOrWhiteSpace(d.Owner);
        });

        bool backupOverdue = !settings.LastBackupAt.HasValue ||
                             (now - settings.LastBackupAt.Value).TotalDays > 30;

        incidents = incidents
            .OrderBy(i => i.Severity)
            .ThenBy(i => i.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _ = deviceById;
        return new DashboardSnapshot(
            TotalManagedDevices: managed.Count,
            OnlineCount: onlineCount,
            OfflineCount: offlineCount,
            RemoteVpnCount: remoteVpnCount,
            FreeIpCount: freeIpCount,
            DuplicateIpCount: duplicateIpCount,
            TransmissionIssueCount: transmissionIssues,
            UnknownRecentCount: unknownRecent.Count,
            MissingProfileCount: missingProfile,
            LastBackupAt: settings.LastBackupAt,
            BackupOverdue: backupOverdue,
            Incidents: incidents,
            Subnets: subnets,
            WatchlistStates: watchlistStates,
            UnknownRecentDevices: unknownRecent);
    }

    private static string FormatDeviceShort(InventoryDevice d)
    {
        string name = string.IsNullOrWhiteSpace(d.Hostname) || d.Hostname == "—" ? "Chưa đặt tên" : d.Hostname.Trim();
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(d.Department)) meta.Add(d.Department.Trim());
        else if (!string.IsNullOrWhiteSpace(d.Owner)) meta.Add(d.Owner.Trim());
        if (HasRealMac(d.MacAddress)) meta.Add(d.MacAddress.Trim());
        return meta.Count > 0 ? $"{name} ({string.Join(" · ", meta)})" : name;
    }

    private static bool IsValidIpv4(string? ip) =>
        !string.IsNullOrWhiteSpace(ip) &&
        ip.Trim() != "—" &&
        IPAddress.TryParse(ip.Trim(), out IPAddress? parsed) &&
        parsed.AddressFamily == AddressFamily.InterNetwork;

    private static bool HasRealMac(string? mac)
    {
        string compact = NormalizeMac(mac);
        if (compact.Length != 12 || compact.Any(ch => !Uri.IsHexDigit(ch)))
        {
            return false;
        }

        if (compact.All(ch => ch == '0') || compact.All(ch => ch == 'F'))
        {
            return false;
        }

        byte firstOctet = byte.Parse(compact[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (firstOctet & 1) == 0;
    }

    private static string NormalizeMac(string? mac) =>
        (mac ?? string.Empty).Trim().Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();

    private static bool TryParseUsableCidr(string cidr, out string ipText, out int prefix)
    {
        ipText = string.Empty;
        prefix = 0;
        string[] parts = cidr.Split('/');
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0].Trim(), out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        if (!int.TryParse(parts[1].Trim(), out int p) || p < 16 || p > 30)
            return false;
        ipText = ip.ToString();
        prefix = p;
        return true;
    }
}
