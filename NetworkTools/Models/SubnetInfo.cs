namespace NetworkTools.Models;

/// <summary>
/// Lưu trữ kết quả tính toán Subnet IPv4.
/// </summary>
public class SubnetInfo
{
    public string IpAddress { get; set; } = string.Empty;
    public int Cidr { get; set; }
    public string SubnetMask { get; set; } = string.Empty;
    public string WildcardMask { get; set; } = string.Empty;
    public string NetworkAddress { get; set; } = string.Empty;
    public string BroadcastAddress { get; set; } = string.Empty;
    public string FirstHost { get; set; } = string.Empty;
    public string LastHost { get; set; } = string.Empty;
    public ulong TotalAddresses { get; set; }
    public ulong UsableHosts { get; set; }
}
