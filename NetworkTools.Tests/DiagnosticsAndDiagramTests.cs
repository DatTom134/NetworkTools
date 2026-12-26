using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public class DiagnosticsAndDiagramTests
{
    [TestMethod]
    public void BuildMagicPacket_ValidMac_Returns102BytePayload()
    {
        var packet = NetworkDiagnosticsService.BuildMagicPacket("AA:BB:CC:11:22:33");

        Assert.HasCount(102, packet);
        for (int i = 0; i < 6; i++)
        {
            Assert.AreEqual(0xFF, packet[i]);
        }

        byte[] expectedMac = { 0xAA, 0xBB, 0xCC, 0x11, 0x22, 0x33 };
        for (int rep = 0; rep < 16; rep++)
        {
            for (int j = 0; j < 6; j++)
            {
                Assert.AreEqual(expectedMac[j], packet[6 + (rep * 6) + j]);
            }
        }
    }

    [TestMethod]
    public void BuildMagicPacket_InvalidMac_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => NetworkDiagnosticsService.BuildMagicPacket("INVALID-MAC"));
    }

    [TestMethod]
    public void TryGetBroadcastAddress_ValidCidr_ReturnsDirectedBroadcast()
    {
        Assert.AreEqual("192.168.1.255", NetworkDiagnosticsService.TryGetBroadcastAddress("192.168.1.0/24"));
        Assert.AreEqual("10.0.1.255", NetworkDiagnosticsService.TryGetBroadcastAddress("10.0.0.0/23"));
        Assert.IsNull(NetworkDiagnosticsService.TryGetBroadcastAddress("not-a-cidr"));
    }

    [TestMethod]
    public void DiagramLayoutService_SaveAndLoad_RoundTripsNodesAndLinks()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "NetworkToolsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string layoutPath = Path.Combine(tempDir, "diagram-layout.json");

        try
        {
            var service = new DiagramLayoutService(layoutPath);
            var idA = Guid.NewGuid();
            var idB = Guid.NewGuid();

            var state = new DiagramLayoutState();
            state.Nodes.Add(new DiagramNodePosition { DeviceId = idA, X = 120.5, Y = 80.25 });
            state.Nodes.Add(new DiagramNodePosition { DeviceId = idB, X = 420.0, Y = 210.75 });
            state.Links.Add(new DiagramLink
            {
                FromDeviceId = idA,
                ToDeviceId = idB,
                FromPort = "LAN1",
                ToPort = "Port 24",
                LinkType = "Ethernet",
                Notes = "Core uplink"
            });

            service.Save(state);
            var loaded = service.Load();

            Assert.HasCount(2, loaded.Nodes);
            Assert.HasCount(1, loaded.Links);
            Assert.AreEqual(idA, loaded.Nodes[0].DeviceId);
            Assert.AreEqual(120.5, loaded.Nodes[0].X, 0.001);
            Assert.AreEqual("LAN1", loaded.Links[0].FromPort);
            Assert.AreEqual("Port 24", loaded.Links[0].ToPort);
            Assert.AreEqual("Core uplink", loaded.Links[0].Notes);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [TestMethod]
    public void BuildNetBiosNodeStatusQuery_Creates50ByteNbstatRequest()
    {
        byte[] packet = DeviceDiscoveryService.BuildNetBiosNodeStatusQuery(0x1234);

        Assert.HasCount(50, packet);
        Assert.AreEqual(0x12, packet[0]);
        Assert.AreEqual(0x34, packet[1]);
        Assert.AreEqual((byte)'C', packet[13]);
        Assert.AreEqual((byte)'K', packet[14]);
        Assert.AreEqual(0x00, packet[46]);
        Assert.AreEqual(0x21, packet[47]);
    }

    [TestMethod]
    public void TryParseNetBiosNodeStatusResponse_ReturnsUniqueWorkstationName()
    {
        // Minimal NBSTAT response with pointer name (0xC0 0x0C), 2 names:
        // 1) Group name "WORKGROUP" (0x00, flags 0x8400)
        // 2) Unique workstation name "KHV108" (0x00, flags 0x0400)
        byte[] response = new byte[12 + 2 + 10 + 1 + 36];
        response[0] = 0xAB;
        response[1] = 0xCD;
        response[2] = 0x84; // QR=1
        response[7] = 0x01; // ANCOUNT=1

        int offset = 12;
        response[offset++] = 0xC0;
        response[offset++] = 0x0C;
        response[offset++] = 0x00;
        response[offset++] = 0x21; // NBSTAT
        response[offset++] = 0x00;
        response[offset++] = 0x01; // IN
        offset += 4; // TTL
        ushort rdLength = 1 + 36;
        response[offset++] = (byte)(rdLength >> 8);
        response[offset++] = (byte)(rdLength & 0xFF);

        response[offset++] = 2; // Number of names

        // Entry 1: WORKGROUP (Group)
        Encoding.ASCII.GetBytes("WORKGROUP      ").CopyTo(response, offset);
        response[offset + 15] = 0x00;
        response[offset + 16] = 0x84;
        response[offset + 17] = 0x00;
        offset += 18;

        // Entry 2: KHV108 (Unique workstation)
        Encoding.ASCII.GetBytes("KHV108         ").CopyTo(response, offset);
        response[offset + 15] = 0x00;
        response[offset + 16] = 0x04;
        response[offset + 17] = 0x00;

        string parsed = DeviceDiscoveryService.TryParseNetBiosNodeStatusResponse(response, 0xABCD);
        Assert.AreEqual("KHV108", parsed);
        Assert.AreEqual(string.Empty, DeviceDiscoveryService.TryParseNetBiosNodeStatusResponse(response, 0x9999));
    }

    [TestMethod]
    public void SelectBestHostname_PrefersRealTimeNetBiosOverStalePtr()
    {
        Assert.AreEqual("KHV108", DeviceDiscoveryService.SelectBestHostname("KHV108", "KHV113.khv.com"));
        Assert.AreEqual("KHV113.khv.com", DeviceDiscoveryService.SelectBestHostname("KHV113", "KHV113.khv.com"));
        Assert.AreEqual("KHV113.khv.com", DeviceDiscoveryService.SelectBestHostname(string.Empty, "KHV113.khv.com"));
        Assert.AreEqual("KHV108.khv.com", DeviceDiscoveryService.SelectBestHostname("KHV108.khv.com", "KHV108", "KHV113.khv.com"));
    }

    [TestMethod]
    public void TryExtractHostnameFromNtlmChallenge_ExtractsDnsComputerName()
    {
        byte[] nbBytes = Encoding.Unicode.GetBytes("KHV108");
        byte[] dnsBytes = Encoding.Unicode.GetBytes("KHV108.khv.com");

        int avLenTotal = (4 + nbBytes.Length) + (4 + dnsBytes.Length) + 4;
        byte[] buf = new byte[16 + 48 + avLenTotal]; // 16-byte prefix (simulating SMB2/SPNEGO) + NTLM Type 2
        int ntlm = 16;

        Encoding.ASCII.GetBytes("NTLMSSP\0").CopyTo(buf, ntlm);
        BitConverter.GetBytes((uint)2).CopyTo(buf, ntlm + 8); // MessageType = 2
        BitConverter.GetBytes((ushort)avLenTotal).CopyTo(buf, ntlm + 40); // TargetInfoLen
        BitConverter.GetBytes((uint)48).CopyTo(buf, ntlm + 44); // TargetInfoOffset

        int c = ntlm + 48;
        BitConverter.GetBytes((ushort)1).CopyTo(buf, c); // MsvAvNbComputerName
        BitConverter.GetBytes((ushort)nbBytes.Length).CopyTo(buf, c + 2);
        nbBytes.CopyTo(buf, c + 4);
        c += 4 + nbBytes.Length;

        BitConverter.GetBytes((ushort)3).CopyTo(buf, c); // MsvAvDnsComputerName
        BitConverter.GetBytes((ushort)dnsBytes.Length).CopyTo(buf, c + 2);
        dnsBytes.CopyTo(buf, c + 4);
        c += 4 + dnsBytes.Length;

        BitConverter.GetBytes((ushort)0).CopyTo(buf, c); // MsvAvEOL

        string extracted = DeviceDiscoveryService.TryExtractHostnameFromNtlmChallenge(buf);
        Assert.AreEqual("KHV108.khv.com", extracted);
    }

    [TestMethod]
    public void MergeScanResults_PreservesReclaimedStateAndSkipsDeadUnassignedIps()
    {
        var reclaimed = new InventoryDevice
        {
            IpAddress = "192.168.110.50",
            Hostname = "OLD-PC",
            AllocationState = "Rảnh (Available)"
        };
        var multiIp = new InventoryDevice
        {
            IpAddress = "192.168.110.60",
            AdditionalIps = new List<string> { "192.168.110.61" },
            Hostname = "SRV-01",
            AllocationState = "Đang sử dụng"
        };

        var inventory = new List<InventoryDevice> { reclaimed, multiIp };
        var scanResults = new[]
        {
            new HostScanResult { IpAddress = "192.168.110.50", IsAlive = false, Status = "TimedOut", Hostname = "—", MacAddress = "—" },
            new HostScanResult { IpAddress = "192.168.110.61", IsAlive = true, Status = "Success", Hostname = "SRV-01", MacAddress = "AA:BB:CC:11:22:33" },
            new HostScanResult { IpAddress = "192.168.110.99", IsAlive = false, Status = "TimedOut", Hostname = "—", MacAddress = "—" },
            new HostScanResult { IpAddress = "192.168.110.88", IsAlive = true, Status = "Success", Hostname = "NEW-PC", MacAddress = "11:22:33:44:55:66" }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.110.0/24");

        Assert.AreEqual("Rảnh (Available)", reclaimed.AllocationState);
        Assert.HasCount(3, inventory); // reclaimed + multiIp + NEW-PC (no duplicate for .61, no junk for .99)
        Assert.IsNull(inventory.Find(d => d.IpAddress == "192.168.110.99"));
        InventoryDevice newLive = inventory.Find(d => d.IpAddress == "192.168.110.88")!;
        Assert.AreEqual("Đang sử dụng", newLive.AllocationState);
        Assert.IsTrue(newLive.IsManagedDevice);
    }

    [TestMethod]
    public void WatchlistMonitorService_RequiresConsecutiveFailuresBeforeAlertAndRecovers()
    {
        using var monitor = new WatchlistMonitorService();
        Guid id = Guid.NewGuid();

        // Lần rớt 1 (ngưỡng = 2): chưa báo động giả
        Assert.IsNull(monitor.EvaluatePingResult(id, "192.168.1.10", "CORE-SW", "Switch", false, null, overrideThreshold: 2));
        // Lần rớt 2: kích hoạt OfflineAlert
        WatchlistAlertEvent? alert = monitor.EvaluatePingResult(id, "192.168.1.10", "CORE-SW", "Switch", false, null, overrideThreshold: 2);
        Assert.IsNotNull(alert);
        Assert.AreEqual(WatchlistEventKind.OfflineAlert, alert.Kind);
        Assert.AreEqual(2, alert.ConsecutiveFailures);

        // Rớt lần 3 khi đang báo động: không spam lặp lại
        Assert.IsNull(monitor.EvaluatePingResult(id, "192.168.1.10", "CORE-SW", "Switch", false, null, overrideThreshold: 2));

        // Có mạng lại: kích hoạt Recovered
        WatchlistAlertEvent? recovered = monitor.EvaluatePingResult(id, "192.168.1.10", "CORE-SW", "Switch", true, 3, overrideThreshold: 2);
        Assert.IsNotNull(recovered);
        Assert.AreEqual(WatchlistEventKind.Recovered, recovered.Kind);
        Assert.AreEqual(3, recovered.RttMs);
    }
}
