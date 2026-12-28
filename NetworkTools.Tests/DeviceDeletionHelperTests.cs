using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class DeviceDeletionHelperTests
{
    [TestMethod]
    public void Analyze_NoIps_ReturnsEmptyPlan()
    {
        var target = new InventoryDevice { IpAddress = "—", Hostname = "PC-NO-IP" };
        var plan = DeviceDeletionHelper.Analyze(target, new[] { target });

        Assert.IsFalse(plan.HasAnyIp);
        Assert.IsFalse(plan.HasSharedConflicts);
        Assert.IsEmpty(plan.ExclusiveIps);
    }

    [TestMethod]
    public void ApplyDelete_ExclusiveIps_ReleasesToAvailableWithCidrAndNoIdentity()
    {
        var target = new InventoryDevice
        {
            IpAddress = "192.168.110.50",
            AdditionalIps = new List<string> { "192.168.110.51" },
            NetworkCidr = "192.168.110.0/24",
            Hostname = "KTD-PC050",
            AssetTag = "TS-050",
            Owner = "Nguyen Van A",
            Department = "IT",
            DeviceType = "Máy tính",
            AllocationState = "Đang sử dụng"
        };
        var devices = new List<InventoryDevice> { target };

        var plan = DeviceDeletionHelper.Analyze(target, devices);
        Assert.HasCount(2, plan.ExclusiveIps);
        Assert.IsFalse(plan.HasSharedConflicts);

        var released = DeviceDeletionHelper.ApplyDelete(devices, plan, releaseSharedIps: false);
        Assert.HasCount(2, released);

        foreach (string ip in new[] { "192.168.110.50", "192.168.110.51" })
        {
            InventoryDevice rec = devices.Single(d => d.IpAddress == ip);
            Assert.AreEqual(DeviceDeletionHelper.AvailableState, rec.AllocationState);
            Assert.AreEqual("192.168.110.0/24", rec.NetworkCidr);
            Assert.IsFalse(rec.HasDeviceIdentity, "Released IP must have no device identity.");
            Assert.IsFalse(rec.IsManagedDevice, "Released IP must not show as a managed device card.");
        }
    }

    [TestMethod]
    public void ApplyDelete_SharedIps_KeepOnOtherCard_ReleasesOnlyExclusive()
    {
        var target = new InventoryDevice
        {
            IpAddress = "192.168.110.229",
            AdditionalIps = new List<string> { "192.168.110.235" },
            NetworkCidr = "192.168.110.0/24",
            Hostname = "OLD-LAP",
            AllocationState = "Đang sử dụng"
        };
        var other = new InventoryDevice
        {
            IpAddress = "192.168.110.235",
            NetworkCidr = "192.168.110.0/24",
            Hostname = "NEW-LAP",
            AllocationState = "Đang sử dụng"
        };
        var devices = new List<InventoryDevice> { target, other };

        var plan = DeviceDeletionHelper.Analyze(target, devices);
        Assert.HasCount(1, plan.ExclusiveIps);
        Assert.HasCount(1, plan.SharedConflicts);

        var released = DeviceDeletionHelper.ApplyDelete(devices, plan, releaseSharedIps: false);
        CollectionAssert.AreEqual(new[] { "192.168.110.229" }, released);
        Assert.AreEqual("192.168.110.235", other.IpAddress);
        Assert.IsTrue(other.IsManagedDevice);

        InventoryDevice free229 = devices.Single(d => d.IpAddress == "192.168.110.229");
        Assert.AreEqual(DeviceDeletionHelper.AvailableState, free229.AllocationState);
        Assert.IsFalse(free229.IsManagedDevice);
    }

    [TestMethod]
    public void ApplyDelete_SharedIps_ReleaseAll_StripsFromOtherAndPromotesSecondary()
    {
        var target = new InventoryDevice
        {
            IpAddress = "192.168.110.10",
            NetworkCidr = "192.168.110.0/24",
            Hostname = "CARD-A",
            AllocationState = "Đang sử dụng"
        };
        var other = new InventoryDevice
        {
            IpAddress = "192.168.110.10",
            AdditionalIps = new List<string> { "192.168.110.20" },
            NetworkCidr = "192.168.110.0/24",
            Hostname = "CARD-B",
            AllocationState = "Đang sử dụng"
        };
        var devices = new List<InventoryDevice> { target, other };

        var plan = DeviceDeletionHelper.Analyze(target, devices);
        var released = DeviceDeletionHelper.ApplyDelete(devices, plan, releaseSharedIps: true);

        CollectionAssert.AreEqual(new[] { "192.168.110.10" }, released);
        Assert.AreEqual("192.168.110.20", other.IpAddress);
        Assert.IsEmpty(other.AdditionalIps);

        InventoryDevice free10 = devices.Single(d => d.IpAddress == "192.168.110.10");
        Assert.AreEqual(DeviceDeletionHelper.AvailableState, free10.AllocationState);
        Assert.AreEqual("192.168.110.0/24", free10.NetworkCidr);
        Assert.IsFalse(free10.IsManagedDevice);
    }

    [TestMethod]
    public void ReleaseLanIpsAndMoveToVpn_DynamicVpn_ReleasesLanIpsAndPreservesProfile()
    {
        var laptop = new InventoryDevice
        {
            IpAddress = "192.168.110.42",
            AdditionalIps = new List<string> { "192.168.110.43" },
            NetworkCidr = "192.168.110.0/24",
            Hostname = "SALE-LAP01",
            AssetTag = "TS-900",
            Owner = "Tran Thi B",
            Department = "Kinh doanh",
            DeviceType = "Laptop",
            MacAddress = "AA:BB:CC:11:22:33",
            AllocationState = "Đang sử dụng",
            IsWatchlisted = true
        };
        var devices = new List<InventoryDevice> { laptop };

        var released = DeviceDeletionHelper.ReleaseLanIpsAndMoveToVpn(
            devices, laptop, vpnIpAddress: null, vpnCidr: null, reasonNote: "Làm việc từ xa");

        Assert.HasCount(2, released);
        Assert.AreEqual(DeviceDeletionHelper.RemoteVpnState, laptop.AllocationState);
        Assert.AreEqual("—", laptop.IpAddress);
        Assert.AreEqual("VPN / Từ xa", laptop.NetworkCidr);
        Assert.IsEmpty(laptop.AdditionalIps);
        Assert.IsFalse(laptop.IsWatchlisted);
        Assert.AreEqual("TS-900", laptop.AssetTag);
        Assert.AreEqual("Tran Thi B", laptop.Owner);
        Assert.AreEqual("Kinh doanh", laptop.Department);
        Assert.AreEqual("AA:BB:CC:11:22:33", laptop.MacAddress);
        Assert.Contains("Làm việc từ xa", laptop.Notes);

        foreach (string ip in new[] { "192.168.110.42", "192.168.110.43" })
        {
            var free = devices.Single(d => d.IpAddress == ip);
            Assert.AreEqual(DeviceDeletionHelper.AvailableState, free.AllocationState);
            Assert.AreEqual("192.168.110.0/24", free.NetworkCidr);
            Assert.IsFalse(free.IsManagedDevice);
        }
    }

    [TestMethod]
    public void ReleaseLanIpsAndMoveToVpn_StaticVpn_SetsVpnIpAndCidrAndDisablesWatchlist()
    {
        var laptop = new InventoryDevice
        {
            IpAddress = "192.168.110.88",
            NetworkCidr = "192.168.110.0/24",
            Hostname = "DEV-LAP02",
            DeviceType = "Laptop",
            AllocationState = "Đang sử dụng",
            IsWatchlisted = true
        };
        var devices = new List<InventoryDevice> { laptop };

        var released = DeviceDeletionHelper.ReleaseLanIpsAndMoveToVpn(
            devices, laptop, vpnIpAddress: "10.8.0.25", vpnCidr: "10.8.0.0/24", reasonNote: null);

        CollectionAssert.AreEqual(new[] { "192.168.110.88" }, released);
        Assert.AreEqual(DeviceDeletionHelper.RemoteVpnState, laptop.AllocationState);
        Assert.AreEqual("10.8.0.25", laptop.IpAddress);
        Assert.AreEqual("10.8.0.0/24", laptop.NetworkCidr);
        Assert.IsFalse(laptop.IsWatchlisted);

        var free = devices.Single(d => d.IpAddress == "192.168.110.88");
        Assert.AreEqual(DeviceDeletionHelper.AvailableState, free.AllocationState);
        Assert.AreEqual("192.168.110.0/24", free.NetworkCidr);
    }
}
