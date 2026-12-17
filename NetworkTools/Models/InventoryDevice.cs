using System;
using System.Text.Json.Serialization;

namespace NetworkTools.Models;

/// <summary>
/// Bản ghi thiết bị trong danh mục hạ tầng; dữ liệu trạng thái luôn đi kèm bằng chứng và thời điểm kiểm tra.
/// </summary>
public sealed class InventoryDevice
{
    private string _ipAddress = string.Empty;
    private ulong _ipv4SortKey = Ipv4AddressSortKey.Invalid;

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
}
