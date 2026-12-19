using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class DeviceAuditLogServiceTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NetworkTools_AuditTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void DiffDevices_TracksCreatedUpdatedDeletedAndCustomAttributes()
    {
        var existingId = Guid.NewGuid();
        var deletedId = Guid.NewGuid();
        var createdId = Guid.NewGuid();

        var before = new List<InventoryDevice>
        {
            new()
            {
                DeviceId = existingId,
                IpAddress = "192.168.1.50",
                DeviceType = "Camera",
                Location = "Cổng chính",
                CustomAttributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NVR_IP"] = "192.168.1.200"
                }
            },
            new()
            {
                DeviceId = deletedId,
                IpAddress = "192.168.1.99",
                Hostname = "OLD-PC",
                DeviceType = "Máy tính"
            }
        };

        var after = new List<InventoryDevice>
        {
            new()
            {
                DeviceId = existingId,
                IpAddress = "192.168.1.50",
                AdditionalIps = new List<string> { "10.0.0.50" },
                DeviceType = "Camera",
                Location = "Xưởng B",
                AssetTag = "CAM-01",
                CustomAttributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NVR_IP"] = "192.168.1.201"
                }
            },
            new()
            {
                DeviceId = createdId,
                IpAddress = "192.168.1.60",
                DeviceType = "Máy tính nhỏ (Mini PC)"
            }
        };

        List<DeviceAuditLogEntry> entries = DeviceAuditLogService.DiffDevices(before, after, "ManualEdit", "admin");

        Assert.IsTrue(entries.Any(e => e.DeviceId == existingId && e.Action == "Updated" && e.FieldName == "Vị trí" && e.OldValue == "Cổng chính" && e.NewValue == "Xưởng B"));
        Assert.IsTrue(entries.Any(e => e.DeviceId == existingId && e.Action == "Updated" && e.FieldName == "IP phụ" && e.NewValue == "10.0.0.50"));
        Assert.IsTrue(entries.Any(e => e.DeviceId == existingId && e.Action == "Updated" && e.FieldName == "Mã tài sản" && e.NewValue == "CAM-01"));
        Assert.IsTrue(entries.Any(e => e.DeviceId == existingId && e.Action == "Updated" && e.FieldName == "Thuộc tính [NVR_IP]" && e.OldValue == "192.168.1.200" && e.NewValue == "192.168.1.201"));
        Assert.IsTrue(entries.Any(e => e.DeviceId == createdId && e.Action == "Created"));
        Assert.IsTrue(entries.Any(e => e.DeviceId == deletedId && e.Action == "Deleted"));
    }

    [TestMethod]
    public void AppendAndLoadForDevice_PersistsMonthlyJsonlAndFiltersByDeviceId()
    {
        var service = new DeviceAuditLogService(_tempDir);
        Guid targetId = Guid.NewGuid();
        Guid otherId = Guid.NewGuid();

        service.AppendEntries(new[]
        {
            new DeviceAuditLogEntry
            {
                Timestamp = new DateTime(2026, 12, 18, 10, 0, 0),
                DeviceId = targetId,
                IpAddress = "10.0.0.15",
                Action = "Created",
                NewValue = "10.0.0.15 (Mini PC)"
            },
            new DeviceAuditLogEntry
            {
                Timestamp = new DateTime(2026, 12, 18, 10, 5, 0),
                DeviceId = otherId,
                IpAddress = "10.0.0.20",
                Action = "Created",
                NewValue = "10.0.0.20 (Switch)"
            }
        });

        List<DeviceAuditLogEntry> loaded = service.LoadForDevice(targetId);
        Assert.AreEqual(1, loaded.Count);
        Assert.AreEqual("10.0.0.15", loaded[0].IpAddress);
    }
}
