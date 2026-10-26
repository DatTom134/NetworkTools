using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed class DeviceInventoryService
{
    private readonly string _filePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetworkTools", "device-inventory.json");

    public List<InventoryDevice> Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return new List<InventoryDevice>();
            return JsonSerializer.Deserialize<List<InventoryDevice>>(File.ReadAllText(_filePath)) ?? new();
        }
        catch { return new List<InventoryDevice>(); }
    }

    public void Save(IEnumerable<InventoryDevice> devices)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        string json = JsonSerializer.Serialize(devices.OrderBy(x => x.IpAddress).ToList(), new JsonSerializerOptions { WriteIndented = true });
        string tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, true);
    }

    public static void MergeScanResults(IList<InventoryDevice> inventory, IEnumerable<HostScanResult> scanResults)
    {
        foreach (HostScanResult result in scanResults)
        {
            InventoryDevice? existing = inventory.FirstOrDefault(x =>
                string.Equals(x.IpAddress, result.IpAddress, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                inventory.Add(new InventoryDevice
                {
                    IpAddress = result.IpAddress,
                    Hostname = Clean(result.Hostname),
                    MacAddress = Clean(result.MacAddress),
                    Manufacturer = Clean(result.Manufacturer),
                    OpenTcpPorts = Clean(result.OpenTcpPorts),
                    Status = result.IsAlive ? "Online" : result.PortsScanned && result.OpenPortCount > 0 ? "Có TCP mở" : result.Status,
                    PingMs = result.RoundtripTimeMs,
                    FirstSeen = DateTime.Now,
                    LastSeen = DateTime.Now
                });
                continue;
            }
            existing.Hostname = Prefer(result.Hostname, existing.Hostname);
            existing.MacAddress = Prefer(result.MacAddress, existing.MacAddress);
            existing.Manufacturer = Prefer(result.Manufacturer, existing.Manufacturer);
            existing.OpenTcpPorts = Prefer(result.OpenTcpPorts, existing.OpenTcpPorts);
            existing.Status = result.IsAlive ? "Online" : result.PortsScanned && result.OpenPortCount > 0 ? "Có TCP mở" : result.Status;
            existing.PingMs = result.RoundtripTimeMs;
            existing.LastSeen = DateTime.Now;
        }
    }

    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value) || value is "Not scanned" ? "—" : value;
    private static string Prefer(string? incoming, string existing) => string.IsNullOrWhiteSpace(incoming) || incoming is "—" or "Not scanned" ? existing : incoming;
}
