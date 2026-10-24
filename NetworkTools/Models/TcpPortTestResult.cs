namespace NetworkTools.Models;

/// <summary>
/// Kết quả kiểm tra kết nối TCP tới một cổng trên máy đích.
/// </summary>
public sealed class TcpPortTestResult
{
    public string Target { get; init; } = string.Empty;
    public int Port { get; init; }
    public string Status { get; init; } = string.Empty;
    public bool IsOpen { get; init; }
    public long DurationMs { get; init; }
    public string Details { get; init; } = string.Empty;
    public DateTime TestedAt { get; init; } = DateTime.Now;
}
