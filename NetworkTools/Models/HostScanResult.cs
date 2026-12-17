using System.Text.Json.Serialization;

namespace NetworkTools.Models;

/// <summary>
/// Lưu kết quả Ping và thông tin nhận diện bổ sung của một địa chỉ IPv4.
/// </summary>
public sealed class HostScanResult
{
    private string _ipAddress = string.Empty;
    private ulong _ipv4SortKey = Ipv4AddressSortKey.Invalid;

    /// <summary>Địa chỉ IPv4 đã kiểm tra.</summary>
    public string IpAddress
    {
        get => _ipAddress;
        init
        {
            _ipAddress = value;
            _ipv4SortKey = Ipv4AddressSortKey.Calculate(value);
        }
    }

    [JsonIgnore]
    public ulong Ipv4SortKey => _ipv4SortKey;

    /// <summary>Cho biết địa chỉ có phản hồi ICMP thành công hay không.</summary>
    public bool IsAlive { get; init; }

    /// <summary>Trạng thái ICMP: Online, Timed out, No reply hoặc Error.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>Thời gian khứ hồi ICMP (ms); null nếu không thành công.</summary>
    public long? RoundtripTimeMs { get; init; }

    /// <summary>Chi tiết trạng thái ICMP hoặc thông báo lỗi.</summary>
    public string Details { get; set; } = string.Empty;

    /// <summary>Tên máy lấy từ reverse DNS, nếu có.</summary>
    public string Hostname { get; init; } = "Not scanned";

    /// <summary>MAC lấy từ bảng ARP/neighbor cục bộ của Windows, nếu có.</summary>
    public string MacAddress { get; init; } = "Not scanned";

    /// <summary>Nhà sản xuất theo OUI; phụ thuộc registry OUI đã được tải.</summary>
    public string Manufacturer { get; init; } = "Not scanned";

    /// <summary>Danh sách TCP port đã xác nhận mở kèm tên dịch vụ.</summary>
    public string OpenTcpPorts { get; init; } = "Not scanned";

    /// <summary>Cho biết có kiểm tra TCP port cho host hay không.</summary>
    public bool PortsScanned { get; init; }

    /// <summary>Số TCP port có bắt tay thành công.</summary>
    public int OpenPortCount { get; init; }

    /// <summary>Số cổng có phản hồi TCP chủ động: bắt tay thành công hoặc bị từ chối kết nối (RST).</summary>
    public int TcpRespondedCount { get; init; }

    /// <summary>Số phép thử TCP gặp lỗi mạng/DNS/lỗi kiểm tra, không bao gồm timeout.</summary>
    public int TcpProbeErrorCount { get; init; }

    /// <summary>Số phép thử TCP hết thời gian chờ; timeout không chứng minh host đã tắt.</summary>
    public int TcpTimeoutCount { get; init; }

    /// <summary>Thời gian nhanh nhất của phản hồi TCP chủ động (mở hoặc từ chối), tính bằng mili giây.</summary>
    public long? TcpResponseTimeMs { get; init; }

}
