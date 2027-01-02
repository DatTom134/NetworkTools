using System;
using System.Collections.Generic;
using System.Linq;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed record SharedIpConflict(string IpAddress, InventoryDevice OtherDevice);

public sealed record DeleteDevicePlan(
    InventoryDevice Target,
    List<string> ExclusiveIps,
    List<SharedIpConflict> SharedConflicts)
{
    public bool HasAnyIp => ExclusiveIps.Count > 0 || SharedConflicts.Count > 0;
    public bool HasSharedConflicts => SharedConflicts.Count > 0;

    public List<string> DistinctSharedIps =>
        SharedConflicts
            .Select(c => c.IpAddress)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>
/// Phân tích và thực thi xóa hồ sơ thiết bị theo 3 kịch bản:
/// 1) Không giữ IP nào -> xóa ngay không cần hỏi.
/// 2) Chỉ giữ IP riêng -> chuyển về Rảnh (Available) và reset đủ 5 trường định danh.
/// 3) Có IP đang gán trùng ở thẻ khác -> giữ nguyên ở thẻ kia hoặc gỡ & chuyển toàn bộ về Rảnh.
/// </summary>
public static class DeviceDeletionHelper
{
    public const string AvailableState = "Rảnh (Available)";
    public const string RemoteVpnState = "Từ xa / VPN";
    public const string DirectLocalState = "Kết nối trực tiếp (USB / Local)";
    public const string InStorageState = "Lưu kho / Chờ cấp";

    public static readonly IReadOnlyList<string> StandardAllocationStates = new[]
    {
        "Đang sử dụng",
        "Giữ chỗ / Tạm vắng",
        InStorageState,
        DirectLocalState,
        RemoteVpnState,
        AvailableState
    };

    public static bool ShouldAutoDisableWatchlist(string? allocationState)
    {
        if (string.IsNullOrWhiteSpace(allocationState)) return false;
        string v = allocationState.Trim();
        return string.Equals(v, AvailableState, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, RemoteVpnState, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, DirectLocalState, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(v, InStorageState, StringComparison.OrdinalIgnoreCase);
    }

    public static DeleteDevicePlan Analyze(InventoryDevice target, IEnumerable<InventoryDevice> allDevices)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(allDevices);

        List<string> assignedIps = target.AllAssignedIps
            .Where(ip => !string.IsNullOrWhiteSpace(ip) && ip != "—")
            .Select(ip => ip.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var exclusiveIps = new List<string>();
        var sharedConflicts = new List<SharedIpConflict>();

        List<InventoryDevice> others = allDevices
            .Where(d => d.DeviceId != target.DeviceId && d.IsManagedDevice)
            .ToList();

        foreach (string ip in assignedIps)
        {
            List<InventoryDevice> holders = others
                .Where(d => d.AllAssignedIps.Any(otherIp => string.Equals(otherIp.Trim(), ip, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (holders.Count == 0)
            {
                exclusiveIps.Add(ip);
            }
            else
            {
                foreach (InventoryDevice holder in holders)
                {
                    sharedConflicts.Add(new SharedIpConflict(ip, holder));
                }
            }
        }

        return new DeleteDevicePlan(target, exclusiveIps, sharedConflicts);
    }

    /// <summary>
    /// Thực thi xóa thẻ thiết bị và giải phóng IP về Rảnh (Available) đúng chuẩn IsManagedDevice == false.
    /// Trả về danh sách IP đã được chuyển về Rảnh.
    /// </summary>
    public static List<string> ApplyDelete(
        IList<InventoryDevice> devices,
        DeleteDevicePlan plan,
        bool releaseSharedIps)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(plan);

        InventoryDevice target = plan.Target;
        string defaultCidr = target.NetworkCidr?.Trim() ?? string.Empty;
        var cidrByIp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (SharedIpConflict conflict in plan.SharedConflicts)
        {
            if (!cidrByIp.ContainsKey(conflict.IpAddress) && !string.IsNullOrWhiteSpace(conflict.OtherDevice.NetworkCidr))
            {
                cidrByIp[conflict.IpAddress] = conflict.OtherDevice.NetworkCidr.Trim();
            }
        }

        if (releaseSharedIps)
        {
            var sharedSet = new HashSet<string>(plan.DistinctSharedIps, StringComparer.OrdinalIgnoreCase);
            foreach (InventoryDevice other in devices)
            {
                if (other.DeviceId == target.DeviceId)
                {
                    continue;
                }

                StripIpsFromDevice(other, sharedSet);
            }
        }

        devices.Remove(target);

        var ipsToRelease = new List<string>(plan.ExclusiveIps);
        if (releaseSharedIps)
        {
            foreach (string ip in plan.DistinctSharedIps)
            {
                if (!ipsToRelease.Contains(ip, StringComparer.OrdinalIgnoreCase))
                {
                    ipsToRelease.Add(ip);
                }
            }
        }

        var releasedIps = new List<string>();
        bool reusedTarget = false;

        foreach (string ip in ipsToRelease)
        {
            string preservedCidr = !string.IsNullOrWhiteSpace(defaultCidr)
                ? defaultCidr
                : (cidrByIp.TryGetValue(ip, out string? foundCidr) ? foundCidr : string.Empty);

            // Nếu đã có bản ghi không quản lý (Rảnh / chưa có danh tính) giữ đúng IP này thì cập nhật lại.
            InventoryDevice? existingFree = devices.FirstOrDefault(d =>
                string.Equals(d.IpAddress?.Trim(), ip, StringComparison.OrdinalIgnoreCase) &&
                !d.IsManagedDevice);

            if (existingFree is not null)
            {
                ResetToAvailable(existingFree, ip, string.IsNullOrWhiteSpace(existingFree.NetworkCidr) ? preservedCidr : existingFree.NetworkCidr);
                releasedIps.Add(ip);
                continue;
            }

            if (!reusedTarget && string.Equals(target.IpAddress?.Trim(), ip, StringComparison.OrdinalIgnoreCase))
            {
                ResetToAvailable(target, ip, preservedCidr);
                devices.Add(target);
                reusedTarget = true;
                releasedIps.Add(ip);
                continue;
            }

            var releasedRecord = new InventoryDevice
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = ip,
                NetworkCidr = preservedCidr,
                AllocationState = AvailableState,
                Hostname = "—",
                AssetTag = string.Empty,
                Owner = string.Empty,
                Department = string.Empty,
                DeviceType = "Chưa phân loại",
                AdditionalIps = new List<string>(),
                AttachedComponents = new List<string>(),
                IsWatchlisted = false,
                Location = string.Empty,
                Notes = string.Empty,
                FirstSeen = DateTime.Now,
                LastSeen = DateTime.MinValue
            };
            devices.Add(releasedRecord);
            releasedIps.Add(ip);
        }

        return releasedIps;
    }

    /// <summary>
    /// Giải phóng các địa chỉ IP LAN hiện tại của thiết bị về Rảnh (Available) (giữ NetworkCidr)
    /// và chuyển hồ sơ thiết bị sang trạng thái Từ xa / VPN (giữ nguyên toàn bộ thông tin tài sản).
    /// </summary>
    public static List<string> ReleaseLanIpsAndMoveToVpn(
        IList<InventoryDevice> devices,
        InventoryDevice target,
        string? vpnIpAddress,
        string? vpnCidr,
        string? reasonNote)
    {
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(target);

        string normalizedVpnIp = string.IsNullOrWhiteSpace(vpnIpAddress) ? string.Empty : vpnIpAddress.Trim();
        string originalCidr = target.NetworkCidr?.Trim() ?? string.Empty;

        List<string> lanIpsToRelease = target.AllAssignedIps
            .Where(ip => !string.IsNullOrWhiteSpace(ip) && ip != "—")
            .Select(ip => ip.Trim())
            .Where(ip => !string.Equals(ip, normalizedVpnIp, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var releasedIps = new List<string>();
        List<InventoryDevice> otherManaged = devices
            .Where(d => d.DeviceId != target.DeviceId && d.IsManagedDevice)
            .ToList();

        foreach (string ip in lanIpsToRelease)
        {
            bool heldByOther = otherManaged.Any(other =>
                other.AllAssignedIps.Any(otherIp => string.Equals(otherIp.Trim(), ip, StringComparison.OrdinalIgnoreCase)));
            if (heldByOther)
            {
                continue;
            }

            InventoryDevice? existingFree = devices.FirstOrDefault(d =>
                d.DeviceId != target.DeviceId &&
                string.Equals(d.IpAddress?.Trim(), ip, StringComparison.OrdinalIgnoreCase) &&
                !d.IsManagedDevice);

            if (existingFree is not null)
            {
                ResetToAvailable(existingFree, ip, string.IsNullOrWhiteSpace(existingFree.NetworkCidr) ? originalCidr : existingFree.NetworkCidr);
                releasedIps.Add(ip);
                continue;
            }

            devices.Add(new InventoryDevice
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = ip,
                NetworkCidr = originalCidr,
                AllocationState = AvailableState,
                Hostname = "—",
                AssetTag = string.Empty,
                Owner = string.Empty,
                Department = string.Empty,
                DeviceType = "Chưa phân loại",
                AdditionalIps = new List<string>(),
                AttachedComponents = new List<string>(),
                IsWatchlisted = false,
                Location = string.Empty,
                Notes = string.Empty,
                FirstSeen = DateTime.Now,
                LastSeen = DateTime.MinValue
            });
            releasedIps.Add(ip);
        }

        target.AllocationState = RemoteVpnState;
        target.IpAddress = normalizedVpnIp.Length > 0 ? normalizedVpnIp : "—";
        target.AdditionalIps = new List<string>();
        target.NetworkCidr = !string.IsNullOrWhiteSpace(vpnCidr)
            ? vpnCidr.Trim()
            : (normalizedVpnIp.Length > 0 ? originalCidr : "VPN / Từ xa");
        target.IsWatchlisted = false;

        if (string.IsNullOrWhiteSpace(target.Location))
        {
            target.Location = "Ngoài mạng nội bộ (VPN)";
        }

        string trimmedNote = reasonNote?.Trim() ?? string.Empty;
        if (trimmedNote.Length > 0)
        {
            string entry = $"[VPN {DateTime.Now:dd/MM/yyyy}] {trimmedNote}";
            target.Notes = string.IsNullOrWhiteSpace(target.Notes)
                ? entry
                : $"{target.Notes.Trim()}\n{entry}";
        }

        return releasedIps;
    }

    private static void StripIpsFromDevice(InventoryDevice device, HashSet<string> ipsToRemove)
    {
        if (device.AdditionalIps is not null && device.AdditionalIps.Count > 0)
        {
            device.AdditionalIps.RemoveAll(extra =>
                !string.IsNullOrWhiteSpace(extra) && ipsToRemove.Contains(extra.Trim()));
        }

        string primary = device.IpAddress?.Trim() ?? string.Empty;
        if (primary.Length > 0 && ipsToRemove.Contains(primary))
        {
            string? nextPrimary = device.AdditionalIps?
                .Select(x => x?.Trim() ?? string.Empty)
                .FirstOrDefault(x => x.Length > 0 && x != "—" && !ipsToRemove.Contains(x));

            if (nextPrimary is not null)
            {
                device.IpAddress = nextPrimary;
                device.AdditionalIps!.RemoveAll(x => string.Equals(x?.Trim(), nextPrimary, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                device.IpAddress = "—";
            }
        }
    }

    /// <summary>
    /// Reset đủ 5 trường định danh để HasDeviceIdentity == false và IsManagedDevice == false,
    /// đồng thời giữ nguyên NetworkCidr để IP hiển thị lại trong Tìm IP trống.
    /// </summary>
    private static void ResetToAvailable(InventoryDevice record, string ip, string preservedCidr)
    {
        record.IpAddress = ip;
        record.NetworkCidr = preservedCidr;
        record.AllocationState = AvailableState;
        record.Hostname = "—";
        record.MacAddress = "—";
        record.Manufacturer = "—";
        record.OpenTcpPorts = "Not scanned";
        record.LastSeen = DateTime.MinValue;
        record.AssetTag = string.Empty;
        record.Owner = string.Empty;
        record.Department = string.Empty;
        record.DeviceType = DeviceTypeService.ActiveUnclassifiedLabel;
        record.DeviceTypeId = DeviceTypeService.UnclassifiedId;
        record.AdditionalIps = new List<string>();
        record.AttachedComponents = new List<string>();
        record.IsWatchlisted = false;
        record.Location = string.Empty;
        record.Notes = string.Empty;
    }
}
