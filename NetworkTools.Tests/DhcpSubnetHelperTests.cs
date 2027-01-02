using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public class DhcpSubnetHelperTests
{
    [TestMethod]
    public void ParseCidrs_NormalizesValidAndSeparatesInvalid()
    {
        List<string> valid = DhcpSubnetHelper.ParseCidrs(
            "192.168.111.5/24, 192.168.111.0/24; 10.20.0.10/16\nbad-cidr\n192.168.1.0/4",
            out List<string> invalid);

        CollectionAssert.AreEqual(
            new[] { "192.168.111.0/24", "10.20.0.0/16" },
            valid);
        CollectionAssert.AreEqual(
            new[] { "bad-cidr", "192.168.1.0/4" },
            invalid);
    }

    [TestMethod]
    public void ParseStaticExceptionRanges_SupportsSingleRangeAndCidr()
    {
        List<string> valid = DhcpSubnetHelper.ParseStaticExceptionRanges(
            "192.168.111.10, 192.168.111.200-250, 192.168.111.240/28, bad-entry",
            out List<string> invalid);

        CollectionAssert.AreEqual(
            new[] { "192.168.111.10", "192.168.111.200-192.168.111.250", "192.168.111.240/28" },
            valid);
        CollectionAssert.AreEqual(new[] { "bad-entry" }, invalid);
    }

    [TestMethod]
    public void IsIpInCidr_MatchesExpectedSubnets()
    {
        Assert.IsTrue(DhcpSubnetHelper.IsIpInCidr("192.168.111.42", "192.168.111.0/24"));
        Assert.IsFalse(DhcpSubnetHelper.IsIpInCidr("192.168.112.42", "192.168.111.0/24"));
        Assert.IsFalse(DhcpSubnetHelper.IsIpInCidr("—", "192.168.111.0/24"));
        Assert.IsFalse(DhcpSubnetHelper.IsIpInCidr("192.168.111.42", "not-a-cidr"));
    }

    [TestMethod]
    public void IsStaleEmptyDhcpDevice_ProtectsStaticPinnedAndExceptionRanges()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0);
        var dhcpCidrs = new List<string> { "192.168.111.0/24" };
        var exceptions = new List<string> { "192.168.111.200-250" };

        var staleEmpty = new InventoryDevice
        {
            IpAddress = "192.168.111.101",
            Hostname = "—",
            DeviceType = DeviceTypeService.UnclassifiedType,
            Department = DepartmentService.BuiltInDefaultDepartment,
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddHours(-48)
        };

        var pinnedPrinterInDhcp = new InventoryDevice
        {
            IpAddress = "192.168.111.105",
            Hostname = "—",
            DeviceType = DeviceTypeService.UnclassifiedType,
            Department = DepartmentService.BuiltInDefaultDepartment,
            AllocationState = "Đang sử dụng",
            IpAssignmentMode = DhcpSubnetHelper.ModeStatic,
            LastSeen = now.AddHours(-72)
        };

        var exceptionRangeDevice = new InventoryDevice
        {
            IpAddress = "192.168.111.220",
            Hostname = "—",
            DeviceType = DeviceTypeService.UnclassifiedType,
            Department = DepartmentService.BuiltInDefaultDepartment,
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddHours(-72)
        };

        Assert.IsTrue(DhcpSubnetHelper.IsStaleEmptyDhcpDevice(staleEmpty, dhcpCidrs, now, staticExceptionRanges: exceptions));
        Assert.IsFalse(DhcpSubnetHelper.IsStaleEmptyDhcpDevice(pinnedPrinterInDhcp, dhcpCidrs, now, staticExceptionRanges: exceptions));
        Assert.IsFalse(DhcpSubnetHelper.IsStaleEmptyDhcpDevice(exceptionRangeDevice, dhcpCidrs, now, staticExceptionRanges: exceptions));
    }

    [TestMethod]
    public void IsNeedsVerification_And_IsDeadEmptyNonDhcp_ClassifyCorrectly()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0);
        var dhcpCidrs = new List<string> { "192.168.111.0/24" };

        var activeUnknownInStatic = new InventoryDevice
        {
            IpAddress = "192.168.110.55",
            Hostname = "—",
            DeviceType = DeviceTypeService.UnclassifiedType,
            Department = DepartmentService.BuiltInDefaultDepartment,
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddMinutes(-10)
        };

        var deadEmptyInStatic = new InventoryDevice
        {
            IpAddress = "192.168.110.56",
            Hostname = "—",
            DeviceType = DeviceTypeService.UnclassifiedType,
            Department = DepartmentService.BuiltInDefaultDepartment,
            AllocationState = "Đang sử dụng",
            LastSeen = now.AddHours(-72)
        };

        Assert.IsTrue(DhcpSubnetHelper.IsNeedsVerification(activeUnknownInStatic, dhcpCidrs, null, now));
        Assert.IsFalse(DhcpSubnetHelper.IsDeadEmptyNonDhcp(activeUnknownInStatic, dhcpCidrs, null, now));
        Assert.IsTrue(DhcpSubnetHelper.IsDeadEmptyNonDhcp(deadEmptyInStatic, dhcpCidrs, null, now));
        Assert.IsFalse(DhcpSubnetHelper.IsNeedsVerification(deadEmptyInStatic, dhcpCidrs, null, now));
    }

    [TestMethod]
    public void HasPrinterOrScannerPorts_DetectsStandardPorts()
    {
        Assert.IsTrue(DhcpSubnetHelper.HasPrinterOrScannerPorts("80, 443, 9100"));
        Assert.IsTrue(DhcpSubnetHelper.HasPrinterOrScannerPorts("515/LPD"));
        Assert.IsTrue(DhcpSubnetHelper.HasPrinterOrScannerPorts("631"));
        Assert.IsFalse(DhcpSubnetHelper.HasPrinterOrScannerPorts("22, 80, 443, 3389"));
        Assert.IsFalse(DhcpSubnetHelper.HasPrinterOrScannerPorts("Not scanned"));

        var dhcpPrinter = new InventoryDevice
        {
            IpAddress = "192.168.111.88",
            OpenTcpPorts = "80, 9100",
            IpAssignmentMode = DhcpSubnetHelper.ModeAuto
        };
        Assert.IsTrue(DhcpSubnetHelper.IsPrinterCandidateInDhcp(dhcpPrinter, new[] { "192.168.111.0/24" }, null));
        dhcpPrinter.IpAssignmentMode = DhcpSubnetHelper.ModeStatic;
        Assert.IsFalse(DhcpSubnetHelper.IsPrinterCandidateInDhcp(dhcpPrinter, new[] { "192.168.111.0/24" }, null));
    }

    [TestMethod]
    public void DashboardAnalytics_ExcludesStaleEmptyDhcpFromMissingAndUnknownAlerts()
    {
        var now = new DateTime(2027, 1, 2, 12, 0, 0);
        var devices = new List<InventoryDevice>
        {
            new()
            {
                IpAddress = "192.168.111.101",
                Hostname = "—",
                DeviceType = DeviceTypeService.UnclassifiedType,
                Department = DepartmentService.BuiltInDefaultDepartment,
                AllocationState = "Đang sử dụng",
                FirstSeen = now.AddHours(-12),
                LastSeen = DateTime.MinValue,
                MacAddress = "00-11-22-33-44-55"
            },
            new()
            {
                IpAddress = "192.168.10.20",
                Hostname = "—",
                DeviceType = DeviceTypeService.UnclassifiedType,
                Department = DepartmentService.BuiltInDefaultDepartment,
                AllocationState = "Đang sử dụng",
                FirstSeen = now.AddHours(-6),
                LastSeen = now.AddMinutes(-10),
                MacAddress = "00-AA-BB-CC-DD-EE"
            }
        };

        var settings = new AppSettings { DhcpCidrs = new List<string> { "192.168.111.0/24" } };
        DashboardSnapshot snapshot = DashboardAnalyticsService.BuildSnapshot(
            devices,
            bindingState: null,
            watchlistStates: Array.Empty<WatchlistStateSnapshot>(),
            settings,
            now);

        Assert.AreEqual(1, snapshot.MissingProfileCount);
        Assert.AreEqual(1, snapshot.UnknownRecentCount);
        Assert.AreEqual("192.168.10.20", snapshot.UnknownRecentDevices[0].IpAddress);
    }
}
