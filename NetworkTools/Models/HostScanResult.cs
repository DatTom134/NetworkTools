namespace NetworkTools.Models;

/// <summary>
/// Lưu kết quả Ping và thông tin nhận diện bổ sung của một địa chỉ IPv4.
/// </summary>
public sealed class HostScanResult
{
    /// <summary>Địa chỉ IPv4 đã kiểm tra.</summary>
    public string IpAddress { get; init; } = string.Empty;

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

    /// <summary>Thời gian nhanh nhất của kết nối TCP mở, tính bằng mili giây.</summary>
    public long? TcpResponseTimeMs { get; init; }
}
