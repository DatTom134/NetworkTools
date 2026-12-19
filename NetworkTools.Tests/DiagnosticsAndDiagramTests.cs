using System;
using System.IO;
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
}
