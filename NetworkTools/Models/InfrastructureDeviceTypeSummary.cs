namespace NetworkTools.Models;

/// <summary>Số lượng thiết bị được phân loại theo loại thiết bị.</summary>
public sealed class InfrastructureDeviceTypeSummary
{
    public string DeviceType { get; init; } = string.Empty;
    public int Count { get; init; }
}
