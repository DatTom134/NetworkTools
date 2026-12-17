namespace NetworkTools.Models;

/// <summary>Số lượng thiết bị được phân loại theo từng dải mạng và loại thiết bị.</summary>
public sealed class InfrastructureDeviceTypeSummary
{
    public string NetworkCidr { get; init; } = string.Empty;
    public string DeviceType { get; init; } = string.Empty;
    public int Count { get; init; }
}
