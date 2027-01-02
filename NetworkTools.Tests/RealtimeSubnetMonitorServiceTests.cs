using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class RealtimeSubnetMonitorServiceTests
{
    private static InventoryDevice MakeDevice(
        string ip,
        string cidr,
        string hostname,
        bool isWatchlisted = false,
        string allocationState = "Đã gán (Assigned)",
        bool isManaged = true) => new()
    {
        DeviceId = Guid.NewGuid(),
        IpAddress = ip,
        NetworkCidr = cidr,
        Hostname = hostname,
        IsWatchlisted = isWatchlisted,
        AllocationState = allocationState,
        DeviceType = "PC",
        Department = "IT",
        Owner = isManaged ? "Admin" : string.Empty
    };

    [TestMethod]
    public void BuildTargets_FiltersSingleAndMultipleSubnets()
    {
        var devices = new List<InventoryDevice>
        {
            MakeDevice("192.168.110.10", "192.168.110.0/24", "PC-110-10"),
            MakeDevice("192.168.120.20", "192.168.120.0/24", "PC-120-20"),
            MakeDevice("192.168.130.30", "192.168.130.0/24", "PC-130-30"),
            MakeDevice("192.168.110.40", "192.168.110.0/24", "VPN-User", allocationState: DeviceDeletionHelper.RemoteVpnState)
        };

        var single = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24" },
            RealtimeScope.AllIpsInSubnets);
        Assert.HasCount(1, single.Targets);
        Assert.AreEqual("192.168.110.10", single.Targets[0].IpAddress);

        var multi = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24", "192.168.130.0/24" },
            RealtimeScope.AllIpsInSubnets);
        Assert.HasCount(2, multi.Targets);
        Assert.IsFalse(multi.IsTruncated);
    }

    [TestMethod]
    public void BuildTargets_WatchlistOnly_FiltersAndPrioritizes()
    {
        var devices = new List<InventoryDevice>
        {
            MakeDevice("192.168.110.10", "192.168.110.0/24", "PC-Normal", isWatchlisted: false),
            MakeDevice("192.168.110.1", "192.168.110.0/24", "Core-GW", isWatchlisted: true),
            MakeDevice("192.168.120.1", "192.168.120.0/24", "SW-Floor2", isWatchlisted: true)
        };

        var watchOnly = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24" },
            RealtimeScope.WatchlistOnly);

        Assert.HasCount(1, watchOnly.Targets);
        Assert.AreEqual("192.168.110.1", watchOnly.Targets[0].IpAddress);
    }

    [TestMethod]
    public void BuildTargets_RespectsMaxTargetsCapAndPrioritizesWatchlist()
    {
        var devices = new List<InventoryDevice>();
        for (int i = 1; i <= 10; i++)
        {
            devices.Add(MakeDevice($"192.168.110.{i}", "192.168.110.0/24", $"PC-{i}", isWatchlisted: i == 10));
        }

        var result = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24" },
            RealtimeScope.AllIpsInSubnets,
            maxTargets: 3);

        Assert.IsTrue(result.IsTruncated);
        Assert.AreEqual(10, result.TotalMatchingCount);
        Assert.HasCount(3, result.Targets);
        Assert.AreEqual("192.168.110.10", result.Targets[0].IpAddress);
    }

    [TestMethod]
    public void TryRecordSample_RejectsStaleSessionVersion()
    {
        using var monitor = new RealtimeSubnetMonitorService();
        var targets = new[]
        {
            new RealtimeTarget("192.168.110.10", "192.168.110.0/24", "PC-1", "PC", "IT", false, Guid.NewGuid(), true)
        };

        monitor.ConfigureAndStart(targets, intervalSeconds: 30, paused: true);
        long oldVersion = monitor.SessionVersion;

        monitor.ConfigureAndStart(targets, intervalSeconds: 30, paused: true);
        long newVersion = monitor.SessionVersion;

        Assert.AreNotEqual(oldVersion, newVersion);
        Assert.IsFalse(monitor.TryRecordSample(oldVersion, "192.168.110.10", true, 5, DateTime.Now));
        Assert.IsTrue(monitor.TryRecordSample(newVersion, "192.168.110.10", true, 5, DateTime.Now));
    }

    [TestMethod]
    public void Snapshot_GuardsMinimumSamplesAndDetectsFlapping()
    {
        using var monitor = new RealtimeSubnetMonitorService();
        var targets = new[]
        {
            new RealtimeTarget("192.168.110.10", "192.168.110.0/24", "PC-1", "PC", "IT", true, Guid.NewGuid(), true)
        };

        monitor.ConfigureAndStart(targets, intervalSeconds: 30, paused: true);
        long ver = monitor.SessionVersion;
        DateTime t0 = DateTime.Now;

        // 2 mẫu đầu: chưa đủ 4 mẫu nên không được báo Chập chờn giả
        monitor.TryRecordSample(ver, "192.168.110.10", true, 10, t0);
        monitor.TryRecordSample(ver, "192.168.110.10", false, null, t0.AddSeconds(5));
        RealtimeTargetSnapshot early = monitor.GetAllSnapshots().Single();
        Assert.AreNotEqual("Chập chờn", early.HealthStatus);

        // Thêm mẫu thứ 3 và 4 luân phiên Online/Offline -> đủ 4 mẫu, flap >= 2
        monitor.TryRecordSample(ver, "192.168.110.10", true, 12, t0.AddSeconds(10));
        monitor.TryRecordSample(ver, "192.168.110.10", true, 15, t0.AddSeconds(15));
        RealtimeTargetSnapshot later = monitor.GetAllSnapshots().Single();
        Assert.AreEqual("Chập chờn", later.HealthStatus);
        Assert.IsGreaterThanOrEqualTo(2, later.FlapCount);

        // Đẩy thêm 20 mẫu để xác nhận giới hạn trần MaxSamples = 12
        for (int i = 0; i < 20; i++)
        {
            monitor.TryRecordSample(ver, "192.168.110.10", true, 8, t0.AddSeconds(20 + i));
        }
        RealtimeTargetSnapshot capped = monitor.GetAllSnapshots().Single();
        Assert.HasCount(RealtimeSubnetMonitorService.MaxSamples, capped.RecentSamples);
        Assert.AreEqual("Ổn định", capped.HealthStatus);
    }

    [TestMethod]
    public void BuildTargets_ClassifiesAvailableUnassignedAndManaged_AndDeprioritizesAvailable()
    {
        var devices = new List<InventoryDevice>
        {
            new()
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = "192.168.110.5",
                NetworkCidr = "192.168.110.0/24",
                AllocationState = DeviceDeletionHelper.AvailableState,
                DeviceType = "Chưa phân loại"
            },
            new()
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = "192.168.110.6",
                NetworkCidr = "192.168.110.0/24",
                AllocationState = "Đang sử dụng",
                DeviceType = "Chưa phân loại"
            },
            MakeDevice("192.168.110.7", "192.168.110.0/24", "PC-07")
        };

        var result = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24" },
            RealtimeScope.AllIpsInSubnets,
            maxTargets: 2);

        Assert.IsTrue(result.IsTruncated);
        Assert.AreEqual(RealtimeTargetKind.ManagedDevice, result.Targets[0].TargetKind);
        Assert.AreEqual(RealtimeTargetKind.Unassigned, result.Targets[1].TargetKind);

        var full = RealtimeSubnetMonitorService.BuildTargets(
            devices,
            new HashSet<string> { "192.168.110.0/24" },
            RealtimeScope.AllIpsInSubnets);
        Assert.AreEqual(RealtimeTargetKind.AvailableIp, full.Targets[2].TargetKind);
        Assert.AreEqual("Địa chỉ IP trống", full.Targets[2].Hostname);
    }

    [TestMethod]
    public void Snapshot_AvailableIp_CalmWhenOffline_AlertsWhenOnline()
    {
        using var monitor = new RealtimeSubnetMonitorService();
        var targets = new[]
        {
            new RealtimeTarget(
                "192.168.110.200",
                "192.168.110.0/24",
                "Địa chỉ IP trống",
                "Chưa phân loại",
                string.Empty,
                false,
                Guid.NewGuid(),
                false,
                RealtimeTargetKind.AvailableIp)
        };

        monitor.ConfigureAndStart(targets, intervalSeconds: 30, paused: true);
        long ver = monitor.SessionVersion;
        DateTime t0 = DateTime.Now;

        Assert.AreEqual("Rảnh · Chờ ping", monitor.GetAllSnapshots().Single().HealthStatus);

        monitor.TryRecordSample(ver, "192.168.110.200", false, null, t0);
        Assert.AreEqual("Rảnh (Tốt)", monitor.GetAllSnapshots().Single().HealthStatus);

        monitor.TryRecordSample(ver, "192.168.110.200", true, 3, t0.AddSeconds(5));
        Assert.AreEqual("IP rảnh đang có máy!", monitor.GetAllSnapshots().Single().HealthStatus);
    }

    [TestMethod]
    public void Snapshot_DirectLocalAndInStorage_CalmWhenOffline_AlertWhenOnline()
    {
        using var monitor = new RealtimeSubnetMonitorService();
        var targets = new[]
        {
            new RealtimeTarget(
                "192.168.110.210",
                "192.168.110.0/24",
                "PRN-USB-01",
                "Máy in",
                "Kế toán",
                false,
                Guid.NewGuid(),
                true,
                RealtimeTargetKind.DirectLocal),
            new RealtimeTarget(
                "192.168.110.211",
                "192.168.110.0/24",
                "LAPTOP-STOCK-01",
                "Laptop",
                string.Empty,
                false,
                Guid.NewGuid(),
                true,
                RealtimeTargetKind.InStorage)
        };

        monitor.ConfigureAndStart(targets, intervalSeconds: 30, paused: true);
        long ver = monitor.SessionVersion;
        DateTime t0 = DateTime.Now;

        monitor.TryRecordSample(ver, "192.168.110.210", false, null, t0);
        monitor.TryRecordSample(ver, "192.168.110.211", false, null, t0);
        var offlineSnaps = monitor.GetAllSnapshots().ToDictionary(s => s.IpAddress);
        Assert.AreEqual("USB / Local (Tốt)", offlineSnaps["192.168.110.210"].HealthStatus);
        Assert.AreEqual("Lưu kho (Tốt)", offlineSnaps["192.168.110.211"].HealthStatus);

        monitor.TryRecordSample(ver, "192.168.110.210", true, 2, t0.AddSeconds(5));
        monitor.TryRecordSample(ver, "192.168.110.211", true, 4, t0.AddSeconds(5));
        var onlineSnaps = monitor.GetAllSnapshots().ToDictionary(s => s.IpAddress);
        Assert.AreEqual("USB đang Online LAN!", onlineSnaps["192.168.110.210"].HealthStatus);
        Assert.AreEqual("Lưu kho đang bật!", onlineSnaps["192.168.110.211"].HealthStatus);

        Assert.IsTrue(DeviceDeletionHelper.ShouldAutoDisableWatchlist(DeviceDeletionHelper.DirectLocalState));
        Assert.IsTrue(DeviceDeletionHelper.ShouldAutoDisableWatchlist(DeviceDeletionHelper.InStorageState));
        Assert.IsFalse(DeviceDeletionHelper.ShouldAutoDisableWatchlist("Đang sử dụng"));
    }

    [TestMethod]
    public void DashboardAnalytics_ExcludesInStorageAndDirectLocalFromUnknownAndMissingOwner()
    {
        DateTime now = DateTime.Now;
        var devices = new List<InventoryDevice>
        {
            new()
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = "192.168.110.220",
                NetworkCidr = "192.168.110.0/24",
                AllocationState = DeviceDeletionHelper.InStorageState,
                DeviceType = "Laptop",
                MacAddress = "AA-BB-CC-DD-EE-01",
                FirstSeen = now.AddHours(-2),
                LastSeen = now.AddHours(-1)
            },
            new()
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = "192.168.110.221",
                NetworkCidr = "192.168.110.0/24",
                AllocationState = DeviceDeletionHelper.DirectLocalState,
                DeviceType = "Máy in",
                Department = "Kế toán",
                Owner = "Chị Hoa",
                MacAddress = "AA-BB-CC-DD-EE-02",
                FirstSeen = now.AddHours(-2),
                LastSeen = now.AddHours(-1)
            }
        };

        DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
            devices,
            null,
            Array.Empty<WatchlistStateSnapshot>(),
            new AppSettings(),
            now);

        Assert.AreEqual(0, snap.UnknownRecentCount);
        Assert.AreEqual(0, snap.MissingProfileCount);
    }
}
