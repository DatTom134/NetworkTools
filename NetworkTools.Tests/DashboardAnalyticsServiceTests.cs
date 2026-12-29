using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class DashboardAnalyticsServiceTests
{
    [TestMethod]
    public void WatchlistDeviceState_CapsSamplesAt15_AndGuardsLowSampleCount()
    {
        var state = new WatchlistDeviceState
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.10",
            Hostname = "SW-01"
        };

        var now = DateTime.Now;
        state.RecordSample(true, 1, now);
        state.RecordSample(false, null, now.AddSeconds(5));
        WatchlistStateSnapshot early = state.ToSnapshot();
        Assert.AreEqual("Đang thu thập mẫu", early.HealthStatus);

        for (int i = 0; i < 20; i++)
        {
            state.RecordSample(true, 2, now.AddSeconds(i * 10));
        }

        WatchlistStateSnapshot capped = state.ToSnapshot();
        Assert.HasCount(WatchlistDeviceState.MaxSamples, capped.RecentSamples);
        Assert.AreEqual("Ổn định", capped.HealthStatus);
    }

    [TestMethod]
    public void WatchlistDeviceState_DetectsFlappingAndDegradation()
    {
        var flap = new WatchlistDeviceState { DeviceId = Guid.NewGuid(), IpAddress = "10.0.0.1", Hostname = "CAM-01" };
        var now = DateTime.Now;
        flap.RecordSample(true, 2, now);
        flap.RecordSample(false, null, now.AddSeconds(10));
        flap.RecordSample(true, 3, now.AddSeconds(20));
        flap.RecordSample(false, null, now.AddSeconds(30));
        flap.RecordSample(true, 4, now.AddSeconds(40));

        WatchlistStateSnapshot snap = flap.ToSnapshot();
        Assert.AreEqual("Chập chờn", snap.HealthStatus);
        Assert.AreEqual(4, snap.FlapCount);
    }

    [TestMethod]
    public void BuildSnapshot_DetectsDuplicateIpsAndNamesBothDevices_IgnoresSelfAndAvailable()
    {
        var devA = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.50",
            AdditionalIps = new List<string> { "192.168.110.50" }, // self-duplicate must be ignored
            NetworkCidr = "192.168.110.0/24",
            Hostname = "KTD-PC01",
            Department = "Kế toán",
            AllocationState = "Đang sử dụng"
        };
        var devB = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.50",
            NetworkCidr = "192.168.110.0/24",
            Hostname = "MAY-IN-02",
            Department = "Kho",
            AllocationState = "Đang sử dụng"
        };
        var released = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.50",
            NetworkCidr = "192.168.110.0/24",
            Hostname = "—",
            AllocationState = DeviceDeletionHelper.AvailableState,
            FirstSeen = DateTime.Now // must NOT show as unknown 24h device!
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { devA, devB, released },
            bindingState: new IpMacBindingState(),
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings(),
            now: DateTime.Now);

        Assert.AreEqual(1, snap.DuplicateIpCount);
        DashboardIncident inc = snap.Incidents.Single(i => i.Category == "Trùng IP (Hồ sơ)");
        Assert.Contains("KTD-PC01", inc.Detail);
        Assert.Contains("MAY-IN-02", inc.Detail);
        Assert.AreEqual(0, snap.UnknownRecentCount, "Released Available IP must not be flagged as unknown 24h device.");
        Assert.HasCount(1, snap.Subnets);
    }

    [TestMethod]
    public void BuildSnapshot_SkipsNonCidrLabelsInSubnetHealth()
    {
        var vpn = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "—",
            NetworkCidr = "VPN / Từ xa",
            Hostname = "LAP-VPN",
            AllocationState = DeviceDeletionHelper.RemoteVpnState
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { vpn },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings(),
            now: DateTime.Now);

        Assert.AreEqual(1, snap.RemoteVpnCount);
        Assert.IsEmpty(snap.Subnets);
    }
}
