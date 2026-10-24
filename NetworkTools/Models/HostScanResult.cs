namespace NetworkTools.Models;

/// <summary>
/// Lưu kết quả Ping của một địa chỉ IPv4
/// </summary>
public sealed class HostScanResult
{
    /// <summary>Địa chỉ IPv4 đã kiểm tra</summary>
    public string IpAddress { get; init; } = string.Empty;
    /// <summary>Cho biết địa chỉ có phản hồi ICMP thành công hay không</summary>
    public bool IsAlive { get; init; }
    /// <summary>Trạng thái hiển thị: Online, Timed out hoặc Error</summary>
    public string Status { get; init; } = string.Empty;
    /// <summary>Thời gian khứ hồi tính bằng mili giây; null nếu không thành công</summary>
    public long? RoundtripTimeMs { get; init; }
    /// <summary>Chi tiết trạng thái ICMP hoặc thông báo lỗi</summary>
    public string Details { get; set; } = string.Empty;
}