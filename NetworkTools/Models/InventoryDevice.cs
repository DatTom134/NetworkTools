using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace NetworkTools.Models;

/// <summary>
/// Bản ghi thiết bị trong danh mục hạ tầng; dữ liệu trạng thái luôn đi kèm bằng chứng và thời điểm kiểm tra.
/// </summary>
public sealed class InventoryDevice
{
    private string _ipAddress = string.Empty;
    private ulong _ipv4SortKey = Ipv4AddressSortKey.Invalid;

    /// <summary>Định danh bền vững của thiết bị suốt vòng đời (không phụ thuộc IP).</summary>
    public Guid DeviceId { get; set; } = Guid.NewGuid();

    /// <summary>Mã tài sản nội bộ.</summary>
    public string AssetTag { get; set; } = string.Empty;

    /// <summary>Người phụ trách / sử dụng thiết bị.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>Bộ phận / Phòng ban quản lý thiết bị.</summary>
    public string Department { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasOwnerOrDepartment => !string.IsNullOrWhiteSpace(Owner) || !string.IsNullOrWhiteSpace(Department);

    [JsonIgnore]
    public string OwnerDepartmentLine
    {
        get
        {
            string dept = Department?.Trim() ?? string.Empty;
            string owner = Owner?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(dept) && !string.IsNullOrEmpty(owner))
                return $"{dept} · {owner}";
            return !string.IsNullOrEmpty(dept) ? dept : owner;
        }
    }

    /// <summary>Các trường mở rộng linh hoạt theo từng loại thiết bị (Camera, Mini PC, Công nghiệp, Switch...).</summary>
    public Dictionary<string, string> CustomAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Cấu hình phần cứng tùy chọn cho PC / Laptop / Mini PC / IPC / Server (null nếu chưa khai báo).</summary>
    public HardwareProfile? Hardware { get; set; }

    /// <summary>Mã định danh bất biến của loại thiết bị (DeviceTypeDefinition.Id), giúp đổi tên không lệch nhận dạng.</summary>
    public string? DeviceTypeId { get; set; }

    /// <summary>Mốc LastSeen mà IT đã bấm "Bỏ qua (Đang bảo trì)" cho cảnh báo máy Lưu kho hoạt động lại.</summary>
    public DateTime? StorageAlertDismissedForSeenAt { get; set; }

    /// <summary>Trạng thái cấp phát IP: Đang sử dụng, Giữ chỗ / Tạm vắng, hoặc Rảnh (Available).</summary>
    public string AllocationState { get; set; } = "Đang sử dụng";

    /// <summary>True nếu IP gắn với thiết bị này vẫn bị giữ chỗ (không cho cấp trùng cho máy khác).</summary>
    [JsonIgnore]
    public bool IsIpAllocated =>
        !string.Equals(AllocationState?.Trim(), "Rảnh (Available)", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(AllocationState?.Trim(), "Đã thu hồi", StringComparison.OrdinalIgnoreCase);

    /// <summary>True nếu bản ghi đã có thông tin định danh thiết bị (Hostname, Mã tài sản, Chủ sở hữu, Bộ phận hoặc Loại thiết bị).</summary>
    [JsonIgnore]
    public bool HasDeviceIdentity =>
        (!string.IsNullOrWhiteSpace(Hostname) && Hostname != "—") ||
        !string.IsNullOrWhiteSpace(AssetTag) ||
        !string.IsNullOrWhiteSpace(Owner) ||
        !string.IsNullOrWhiteSpace(Department) ||
        !Services.DeviceTypeService.IsUnclassified(DeviceType);

    /// <summary>True nếu là thiết bị đang quản lý (đã cấp phát/giữ chỗ kể cả đang tắt, hoặc đã có hồ sơ định danh).</summary>
    [JsonIgnore]
    public bool IsManagedDevice => IsIpAllocated || HasDeviceIdentity;

    /// <summary>Linh kiện / thiết bị đi kèm (màn hình, case, UPS...). Có thể để trống nếu lắp sẵn từ xưởng.</summary>
    public List<string> AttachedComponents { get; set; } = new();

    /// <summary>True nếu thiết bị được đánh dấu giám sát tự động (Watchlist / Auto-Ping).</summary>
    public bool IsWatchlisted { get; set; }

    [JsonIgnore]
    public string WatchlistBadge => IsWatchlisted ? "★" : string.Empty;

    /// <summary>Danh sách các địa chỉ IP phụ (nếu thiết bị có nhiều card mạng / nhiều IP).</summary>
    public List<string> AdditionalIps { get; set; } = new();

    /// <summary>Toàn bộ các địa chỉ IP đang gắn với thiết bị này (IP chính + IP phụ).</summary>
    [JsonIgnore]
    public IEnumerable<string> AllAssignedIps
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(IpAddress) && IpAddress != "—")
            {
                yield return IpAddress.Trim();
            }

            if (AdditionalIps is not null)
            {
                foreach (string extra in AdditionalIps)
                {
                    if (!string.IsNullOrWhiteSpace(extra) &&
                        !string.Equals(extra.Trim(), IpAddress?.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        yield return extra.Trim();
                    }
                }
            }
        }
    }

    /// <summary>Danh sách các địa chỉ IP phụ hợp lệ, loại trùng và loại IP chính.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> SecondaryIps
    {
        get
        {
            if (AdditionalIps is null || AdditionalIps.Count == 0)
            {
                return Array.Empty<string>();
            }

            string primary = IpAddress?.Trim() ?? string.Empty;
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(primary) && primary != "—")
            {
                seen.Add(primary);
            }

            foreach (string extra in AdditionalIps)
            {
                string trimmed = extra?.Trim() ?? string.Empty;
                if (trimmed.Length == 0 || trimmed == "—" || !seen.Add(trimmed))
                {
                    continue;
                }

                result.Add(trimmed);
            }

            return result;
        }
    }

    [JsonIgnore]
    public bool HasAdditionalIps => SecondaryIps.Count > 0;

    [JsonIgnore]
    public string AdditionalIpBadgeText => SecondaryIps.Count > 0 ? $"+{SecondaryIps.Count} IP" : string.Empty;

    [JsonIgnore]
    public string AllAssignedIpsTooltip
    {
        get
        {
            IReadOnlyList<string> secondary = SecondaryIps;
            string primary = string.IsNullOrWhiteSpace(IpAddress) ? "—" : IpAddress.Trim();
            if (secondary.Count == 0)
            {
                return $"IP chính: {primary}";
            }

            return $"Cùng thiết bị ({secondary.Count + 1} IP)\n• IP chính: {primary}\n• IP phụ: {string.Join(", ", secondary)}\nBấm nhãn +{secondary.Count} IP để mở rộng ngay trong bảng.";
        }
    }

    public string IpAddress
    {
        get => _ipAddress;
        set
        {
            _ipAddress = value ?? string.Empty;
            _ipv4SortKey = Ipv4AddressSortKey.Calculate(_ipAddress);
        }
    }

    [JsonIgnore]
    public ulong Ipv4SortKey => _ipv4SortKey;
    public string Hostname { get; set; } = "—";
    public string MacAddress { get; set; } = "—";
    public string Manufacturer { get; set; } = "—";
    public string DeviceType { get; set; } = "Chưa phân loại";
    public string OpenTcpPorts { get; set; } = "Not scanned";
    /// <summary>Số port bị Connection refused/RST ở lần dò TCP gần nhất; null nghĩa là chưa dò TCP.</summary>
    public int? TcpRefusedPortCount { get; set; }
    public string Status { get; set; } = "Chưa xác minh";
    public long? PingMs { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.MinValue;
    public DateTime FirstSeen { get; set; } = DateTime.Now;
    public string Notes { get; set; } = string.Empty;

    /// <summary>Thời điểm nhận được phản hồi tích cực gần nhất; không hiển thị ngày mặc định nếu chưa từng phản hồi.</summary>
    [JsonIgnore]
    public string LastSeenDisplay => LastSeen == DateTime.MinValue
        ? "Chưa có phản hồi xác nhận từ máy đích"
        : LastSeen.ToString("dd/MM/yyyy HH:mm");

    /// <summary>Dải CIDR mà thiết bị được quan sát trong lần quét gần nhất.</summary>
    public string NetworkCidr { get; set; } = string.Empty;

    /// <summary>Vị trí vật lý hoặc khu vực quản lý do kỹ thuật viên nhập.</summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>Thời điểm gần nhất có phép kiểm tra chủ động; null nghĩa là chưa có bằng chứng.</summary>
    public DateTime? LastProbeAt { get; set; }

    /// <summary>Phương pháp kiểm tra: ICMP, ICMP + TCP, hoặc Chưa kiểm tra.</summary>
    public string LastProbeMethod { get; set; } = "Chưa kiểm tra";

    /// <summary>Tóm tắt kết quả thô từ lần kiểm tra gần nhất.</summary>
    public string LastProbeSummary { get; set; } = string.Empty;

    /// <summary>Lý do trạng thái được gán từ bằng chứng lần kiểm tra gần nhất.</summary>
    public string LastStatusReason { get; set; } = "Chưa có bằng chứng kiểm tra.";

    /// <summary>Cảnh báo xung đột IP hoặc thay đổi MAC dựa trên lịch sử IpMacBindingState.</summary>
    [JsonIgnore]
    public string BindingAlert { get; set; } = "—";

    /// <summary>Chi tiết cảnh báo IP-MAC (hiển thị trong tooltip).</summary>
    [JsonIgnore]
    public string BindingAlertDetails { get; set; } = string.Empty;

    /// <summary>Số lượng thiết bị trong danh mục đang dùng cùng Hostname (phục vụ cảnh báo trùng tên).</summary>
    [JsonIgnore]
    public int DuplicateHostnameCount { get; set; } = 1;

    [JsonIgnore]
    public bool HasDuplicateHostname => DuplicateHostnameCount > 1;

    [JsonIgnore]
    public string DuplicateHostnameBadge => DuplicateHostnameCount > 1 ? $"Trùng tên ×{DuplicateHostnameCount}" : string.Empty;

    /// <summary>Chế độ cấp IP: Auto (kế thừa theo dải mạng), Static (IP tĩnh/cố định), Dhcp (IP động).</summary>
    public string IpAssignmentMode { get; set; } = "Auto";

    /// <summary>True khi thiết bị được ghim IP tĩnh thủ công (hoặc nằm trong dải tĩnh ngoại lệ).</summary>
    [JsonIgnore]
    public bool IsStaticPinned { get; set; }

    /// <summary>True khi thiết bị đang phản hồi nhưng chưa có hồ sơ và chưa được ghim tĩnh.</summary>
    [JsonIgnore]
    public bool IsNeedsVerification { get; set; }

    /// <summary>True khi thiết bị nằm trong dải DHCP đã cấu hình và chưa có hồ sơ thật.</summary>
    [JsonIgnore]
    public bool IsInDhcpPoolEmpty { get; set; }

    [JsonIgnore]
    public string DisambiguationLine
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(AssetTag)) parts.Add($"[{AssetTag.Trim()}]");
            int ipCount = AllAssignedIps.Count();
            if (ipCount == 1) parts.Add(AllAssignedIps.First());
            else if (ipCount > 1) parts.Add($"{AllAssignedIps.First()} (+{ipCount - 1} IP)");
            if (!string.IsNullOrWhiteSpace(MacAddress) && Services.MacAddressHelper.IsRealMac(MacAddress)) parts.Add(MacAddress.Trim());
            return parts.Count > 0 ? string.Join(" · ", parts) : "Chưa gán IP / MAC";
        }
    }

    /// <summary>Trạng thái hiển thị có xét độ mới của dữ liệu; không khẳng định thiết bị offline khi chỉ timeout.</summary>
    [JsonIgnore]
    public string CurrentStatus
    {
        get
        {
            if (!LastProbeAt.HasValue) return "Chưa xác minh";
            if (DateTime.Now - LastProbeAt.Value > TimeSpan.FromMinutes(15)) return "Dữ liệu cũ";
            return Status switch
            {
                "IcmpOnline" => "ICMP phản hồi",
                "TcpOpen" => "TCP có dịch vụ mở",
                "TcpRefused" => "TCP chủ động từ chối",
                "Online" or "Có TCP mở" => "Đang phản hồi", // Tương thích các bản ghi cũ chưa lưu nguồn phản hồi.
                "Không phản hồi" or "Timed out" or "No reply" => "Không phản hồi",
                _ => "Chưa xác minh"
            };
        }
    }

    [JsonIgnore]
    public string StatusReasonDisplay
    {
        get
        {
            if (!LastProbeAt.HasValue) return "Chưa có phép kiểm tra chủ động. Thiết bị được khai báo hoặc nhập thủ công.";
            string reason = string.IsNullOrWhiteSpace(LastStatusReason) ? "Không có chi tiết bổ sung." : LastStatusReason;
            TimeSpan age = DateTime.Now - LastProbeAt.Value;
            return age > TimeSpan.FromMinutes(15)
                ? $"Dữ liệu kiểm tra đã cũ ({LastProbeAt.Value:dd/MM/yyyy HH:mm}). {reason}"
                : reason;
        }
    }

    /// <summary>
    /// Tạo bản sao sâu duy nhất (Single Source of Truth) của toàn bộ trường dữ liệu bền vững.
    /// Mọi nơi cần clone thiết bị phải gọi hàm này để tránh sót trường và gây mất dữ liệu âm thầm.
    /// </summary>
    public InventoryDevice Clone() => new()
    {
        DeviceId = DeviceId == Guid.Empty ? Guid.NewGuid() : DeviceId,
        AssetTag = AssetTag,
        Owner = Owner,
        Department = Department,
        AllocationState = string.IsNullOrWhiteSpace(AllocationState) ? "Đang sử dụng" : AllocationState,
        IpAssignmentMode = string.IsNullOrWhiteSpace(IpAssignmentMode) ? "Auto" : IpAssignmentMode,
        IsWatchlisted = IsWatchlisted,
        AttachedComponents = AttachedComponents is not null ? new List<string>(AttachedComponents) : new List<string>(),
        CustomAttributes = CustomAttributes is not null
            ? new Dictionary<string, string>(CustomAttributes, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        Hardware = Hardware?.Clone(),
        StorageAlertDismissedForSeenAt = StorageAlertDismissedForSeenAt,
        AdditionalIps = AdditionalIps is not null ? new List<string>(AdditionalIps) : new List<string>(),
        IpAddress = IpAddress,
        Hostname = Hostname,
        MacAddress = MacAddress,
        Manufacturer = Manufacturer,
        DeviceType = DeviceType,
        DeviceTypeId = DeviceTypeId,
        OpenTcpPorts = OpenTcpPorts,
        TcpRefusedPortCount = TcpRefusedPortCount,
        Status = Status,
        PingMs = PingMs,
        LastSeen = LastSeen,
        FirstSeen = FirstSeen,
        Notes = Notes,
        NetworkCidr = NetworkCidr,
        Location = Location,
        LastProbeAt = LastProbeAt,
        LastProbeMethod = LastProbeMethod,
        LastProbeSummary = LastProbeSummary,
        LastStatusReason = LastStatusReason
    };
}
