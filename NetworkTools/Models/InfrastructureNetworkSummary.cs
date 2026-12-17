namespace NetworkTools.Models;

/// <summary>Tổng hợp thiết bị theo dải mạng đã được ghi nhận từ lần quét hoặc nhập tay.</summary>
public sealed class InfrastructureNetworkSummary
{
    public string NetworkCidr { get; init; } = string.Empty;
    public int DeviceCount { get; init; }
    public int RespondingCount { get; init; }
    public int TcpRefusedCount { get; init; }
    public int NoResponseCount { get; init; }
    public int UnverifiedCount { get; init; }
    public int OmittedFromTopologyCount { get; init; }
    public string OmittedText { get; init; } = string.Empty;
    public IReadOnlyList<InventoryDevice> Devices { get; init; } = Array.Empty<InventoryDevice>();
}
