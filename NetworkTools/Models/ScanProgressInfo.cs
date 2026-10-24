namespace NetworkTools.Models;

/// <summary>
/// Chứa thông tin tiến trình quét và kết quả vừa hoàn thành.
/// </summary>
public sealed class ScanProgressInfo
{
    /// <summary>Số địa chỉ đã hoàn thành kiểm tra.</summary>
    public int CompletedCount { get; init; }

    /// <summary>Tổng số địa chỉ trong dải quét.</summary>
    public int TotalCount { get; init; }

    /// <summary>Kết quả Ping của địa chỉ vừa được kiểm tra.</summary>
    public HostScanResult Result { get; init; } = new();
}