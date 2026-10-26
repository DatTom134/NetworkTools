namespace NetworkTools.Models;

/// <summary>
/// Thông tin nhận diện bổ sung cho một địa chỉ IPv4 đã được quét.
/// </summary>
public sealed class DeviceDiscoveryResult
{
    /// <summary>IPv4 của thiết bị.</summary>
    public string IpAddress { get; init; } = string.Empty;

    /// <summary>Tên máy từ reverse DNS; có thể không tồn tại trong DNS.</summary>
    public string Hostname { get; init; } = "—";

    /// <summary>Địa chỉ MAC lấy từ bảng neighbor/ARP của Windows.</summary>
    public string MacAddress { get; init; } = "—";

    /// <summary>Nhà sản xuất tra theo OUI; phụ thuộc cơ sở dữ liệu OUI đã tải.</summary>
    public string Manufacturer { get; init; } = "—";

    /// <summary>Danh sách TCP port đã xác nhận mở, kèm nhãn dịch vụ nếu biết.</summary>
    public string OpenTcpPorts { get; init; } = "Not scanned";

    /// <summary>Cho biết có thực sự kiểm tra port cho địa chỉ này hay không.</summary>
    public bool PortsScanned { get; init; }

    /// <summary>Số port có bắt tay TCP thành công.</summary>
    public int OpenPortCount { get; init; }

    /// <summary>Thời gian nhanh nhất của các kết nối TCP thành công (ms).</summary>
    public long? TcpResponseTimeMs { get; init; }
}
