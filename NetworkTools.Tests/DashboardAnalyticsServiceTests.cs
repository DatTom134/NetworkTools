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

    [TestMethod]
    public void BuildSnapshot_InStorageDirectLastSeenWithinRetention_TriggersDismissibleAlert()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.88",
            MacAddress = "AA:BB:CC:DD:EE:01",
            Hostname = "LAP-KHO-01",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddHours(-12)
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);

        DashboardIncident inc = snap.Incidents.Single(i => i.Category == "Lưu kho hoạt động");
        Assert.AreEqual("LAP-KHO-01", inc.Title);
        Assert.AreEqual(IncidentSeverity.Warning, inc.Severity);
        Assert.IsTrue(inc.CanDismiss);
        Assert.AreEqual(stock.LastSeen, inc.DetectedAt);
        Assert.AreEqual(stock.DeviceId, inc.PrimaryDeviceId);
        Assert.AreEqual("192.168.110.88", inc.IpAddress);
        Assert.AreEqual(1, snap.TransmissionIssueCount);
    }

    [TestMethod]
    public void BuildSnapshot_InStorageDhcpIpChangeMatchedByNormalizedMac_ReportsNewIp()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.40",
            MacAddress = "aa:bb:cc:dd:ee:99",
            Hostname = "PC-DU-PHONG",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddDays(-30)
        };
        var dhcpLease = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.177",
            MacAddress = "AA-BB-CC-DD-EE-99",
            Hostname = "—",
            AllocationState = DeviceDeletionHelper.AvailableState,
            LastSeen = now.AddHours(-2)
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock, dhcpLease },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);

        DashboardIncident inc = snap.Incidents.Single(i => i.Category == "Lưu kho hoạt động");
        Assert.AreEqual("PC-DU-PHONG", inc.Title);
        Assert.AreEqual("192.168.110.177", inc.IpAddress);
        Assert.Contains("192.168.110.177", inc.Detail);
        Assert.AreEqual(dhcpLease.LastSeen, inc.DetectedAt);
        Assert.IsTrue(inc.CanDismiss);
    }

    [TestMethod]
    public void BuildSnapshot_InStorageAlertExpiresOutsideConfiguredRetentionHours()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.89",
            MacAddress = "AA:BB:CC:DD:EE:02",
            Hostname = "LAP-KHO-02",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddHours(-36)
        };

        DashboardSnapshot shortWindow = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 24 },
            now: now);
        Assert.IsFalse(shortWindow.Incidents.Any(i => i.Category == "Lưu kho hoạt động"));

        DashboardSnapshot longWindow = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);
        Assert.IsTrue(longWindow.Incidents.Any(i => i.Category == "Lưu kho hoạt động"));
    }

    [TestMethod]
    public void BuildSnapshot_InStorageAlertDismissedForCurrentSeenAt_ReAlertsOnNewerSeenAt()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        DateTime dismissedSeen = now.AddHours(-5);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.90",
            MacAddress = "AA:BB:CC:DD:EE:03",
            Hostname = "LAP-KHO-03",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = dismissedSeen,
            StorageAlertDismissedForSeenAt = dismissedSeen
        };

        DashboardSnapshot suppressed = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);
        Assert.IsFalse(suppressed.Incidents.Any(i => i.Category == "Lưu kho hoạt động"));

        stock.LastSeen = dismissedSeen.AddHours(2);
        DashboardSnapshot reAlert = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);
        DashboardIncident inc = reAlert.Incidents.Single(i => i.Category == "Lưu kho hoạt động");
        Assert.AreEqual(stock.LastSeen, inc.DetectedAt);
    }

    [TestMethod]
    public void BuildSnapshot_ZeroOrBroadcastMac_DoesNotCrossMatchInStorageDevice()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.55",
            MacAddress = "00:00:00:00:00:00",
            Hostname = "PC-KHO-ZERO-MAC",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddDays(-10)
        };
        var otherOnlineWithoutMac = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.120",
            MacAddress = "00-00-00-00-00-00",
            Hostname = "PRINTER-SUBNET-KHAC",
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddMinutes(-15)
        };
        var stockBroadcast = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.56",
            MacAddress = "FF:FF:FF:FF:FF:FF",
            Hostname = "PC-KHO-FF-MAC",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddDays(-10)
        };
        var otherBroadcast = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.121",
            MacAddress = "ffff.ffff.ffff",
            Hostname = "OTHER-FF",
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddMinutes(-10)
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock, otherOnlineWithoutMac, stockBroadcast, otherBroadcast },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);

        Assert.IsFalse(snap.Incidents.Any(i => i.Category == "Lưu kho hoạt động"));
    }

    [TestMethod]
    public void BuildSnapshot_InStorageWithZeroMacRespondingDirectly_StillAlerts()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var stock = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.60",
            MacAddress = "00:00:00:00:00:00",
            Hostname = "PC-KHO-DIRECT",
            AllocationState = DeviceDeletionHelper.InStorageState,
            LastSeen = now.AddHours(-1)
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { stock },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings { InStorageAlertRetentionHours = 72 },
            now: now);

        DashboardIncident inc = snap.Incidents.Single(i => i.Category == "Lưu kho hoạt động");
        Assert.AreEqual("PC-KHO-DIRECT", inc.Title);
        Assert.AreEqual("192.168.110.60", inc.IpAddress);
    }

    [TestMethod]
    public void BuildSnapshot_UnknownRecentIgnoresZeroMacWhenNeverSeen()
    {
        var now = new DateTime(2026, 12, 31, 12, 0, 0);
        var ghost = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.200",
            MacAddress = "00:00:00:00:00:00",
            Hostname = "—",
            AllocationState = "Đang sử dụng",
            FirstSeen = now.AddHours(-1),
            LastSeen = DateTime.MinValue
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            new[] { ghost },
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings: new AppSettings(),
            now: now);

        Assert.AreEqual(0, snap.UnknownRecentCount);
    }
}
