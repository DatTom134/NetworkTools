using System;

namespace NetworkTools.Models;

public sealed class InventoryDevice
{
    public string IpAddress { get; set; } = string.Empty;
    public string Hostname { get; set; } = "—";
    public string MacAddress { get; set; } = "—";
    public string Manufacturer { get; set; } = "—";
    public string DeviceType { get; set; } = "Chưa phân loại";
    public string OpenTcpPorts { get; set; } = "Not scanned";
    public string Status { get; set; } = "Chưa xác định";
    public long? PingMs { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.Now;
    public DateTime FirstSeen { get; set; } = DateTime.Now;
    public string Notes { get; set; } = string.Empty;
}
