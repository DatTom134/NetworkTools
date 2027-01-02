using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public class MacAddressSyncTests
{
    [TestMethod]
    public void MergeScanResults_OfflineZeroMac_PreservesExistingRealMac()
    {
        var device = new InventoryDevice
        {
            IpAddress = "192.168.110.20",
            Hostname = "PC-IT-01",
            MacAddress = "AA-BB-CC-11-22-33",
            AllocationState = "Đang sử dụng"
        };
        var inventory = new List<InventoryDevice> { device };
        var scanResults = new List<HostScanResult>
        {
            new()
            {
                IpAddress = "192.168.110.20",
                IsAlive = false,
                MacAddress = "00:00:00:00:00:00",
                Status = "No response"
            }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.110.0/24");

        Assert.AreEqual("AA-BB-CC-11-22-33", device.MacAddress);
    }

    [TestMethod]
    public void MergeScanResults_UnknownIpWithOnlyZeroMac_DoesNotCreateGhostRecord()
    {
        var inventory = new List<InventoryDevice>();
        var scanResults = new List<HostScanResult>
        {
            new()
            {
                IpAddress = "192.168.111.150",
                IsAlive = false,
                MacAddress = "00:00:00:00:00:00",
                Status = "No response"
            }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.111.0/24");

        Assert.IsEmpty(inventory);
    }

    [TestMethod]
    public void MergeScanResults_MultiIpDevice_PrimaryIpMacWinsAndSecondaryDoesNotOverwrite()
    {
        var device = new InventoryDevice
        {
            IpAddress = "192.168.110.50",
            AdditionalIps = new List<string> { "192.168.111.50" },
            Hostname = "LAPTOP-01",
            MacAddress = "10-20-30-40-50-60",
            AllocationState = "Đang sử dụng"
        };
        var inventory = new List<InventoryDevice> { device };
        var scanResults = new List<HostScanResult>
        {
            new()
            {
                IpAddress = "192.168.111.50",
                IsAlive = true,
                MacAddress = "AA-11-22-33-44-55",
                Status = "Online"
            }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.111.0/24");

        Assert.AreEqual("10-20-30-40-50-60", device.MacAddress);
    }

    [TestMethod]
    public void MergeScanResults_MultiIpDevice_SecondaryIpFillsMacWhenDeviceHasNoRealMac()
    {
        var device = new InventoryDevice
        {
            IpAddress = "192.168.110.50",
            AdditionalIps = new List<string> { "192.168.111.50" },
            Hostname = "LAPTOP-02",
            MacAddress = "00:00:00:00:00:00",
            AllocationState = "Đang sử dụng"
        };
        var inventory = new List<InventoryDevice> { device };
        var scanResults = new List<HostScanResult>
        {
            new()
            {
                IpAddress = "192.168.111.50",
                IsAlive = true,
                MacAddress = "AA-11-22-33-44-55",
                Status = "Online"
            }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.111.0/24");

        Assert.AreEqual("AA-11-22-33-44-55", device.MacAddress);
    }

    [TestMethod]
    public void MergeScanResults_AvailableIpOffline_ClearsStaleMacAndManufacturer()
    {
        var freeIp = new InventoryDevice
        {
            IpAddress = "192.168.110.32",
            Hostname = "—",
            MacAddress = "30-C5-99-17-25-C3",
            Manufacturer = "HP",
            AllocationState = DeviceDeletionHelper.AvailableState
        };
        var inventory = new List<InventoryDevice> { freeIp };
        var scanResults = new List<HostScanResult>
        {
            new()
            {
                IpAddress = "192.168.110.32",
                IsAlive = false,
                MacAddress = "—",
                Status = "No response"
            }
        };

        DeviceInventoryService.MergeScanResults(inventory, scanResults, "192.168.110.0/24");

        Assert.AreEqual("—", freeIp.MacAddress);
        Assert.AreEqual("—", freeIp.Manufacturer);
    }
}
