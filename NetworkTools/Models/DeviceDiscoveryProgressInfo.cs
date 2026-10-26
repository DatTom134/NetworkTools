namespace NetworkTools.Models;

/// <summary>
/// Tiến độ nhận diện bổ sung cho từng thiết bị trong lượt quét mạng.
/// </summary>
public sealed class DeviceDiscoveryProgressInfo
{
    public int CompletedCount { get; init; }
    public int TotalCount { get; init; }
    public DeviceDiscoveryResult Result { get; init; } = new();
}
