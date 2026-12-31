using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class DeviceTypeServiceTests
{
    [TestMethod]
    public void Normalize_LocksSystemTypesAndDeduplicates()
    {
        List<string> result = DeviceTypeService.Normalize(new[] { "PLC", "plc", "  ", "Khác", "Chưa phân loại", "Biến tần" });

        Assert.AreEqual(DeviceTypeService.UnclassifiedType, result[0]);
        Assert.AreEqual(DeviceTypeService.OtherType, result[^1]);
        Assert.HasCount(4, result);
        Assert.AreEqual("PLC", result[1]);
        Assert.AreEqual("Biến tần", result[2]);
    }

    [TestMethod]
    public void MergeWithExtra_PreservesUnknownImportedTypeBeforeOther()
    {
        List<string> merged = DeviceTypeService.MergeWithExtra(new[] { "Máy tính", "Switch" }, "Thiết bị y tế");

        Assert.AreEqual(DeviceTypeService.UnclassifiedType, merged[0]);
        Assert.AreEqual("Thiết bị y tế", merged[^2]);
        Assert.AreEqual(DeviceTypeService.OtherType, merged[^1]);
    }

    [TestMethod]
    public void RenameAndReplaceInInventory_UpdatesDevicesAndProtectsLockedTypes()
    {
        var devices = new List<InventoryDevice>
        {
            new() { DeviceId = Guid.NewGuid(), DeviceType = "PLC" },
            new() { DeviceId = Guid.NewGuid(), DeviceType = "plc" },
            new() { DeviceId = Guid.NewGuid(), DeviceType = DeviceTypeService.UnclassifiedType }
        };

        int renamed = DeviceTypeService.RenameInInventory(devices, "PLC", "Bộ điều khiển PLC");
        Assert.AreEqual(2, renamed);
        Assert.AreEqual("Bộ điều khiển PLC", devices[0].DeviceType);
        Assert.AreEqual("Bộ điều khiển PLC", devices[1].DeviceType);

        // Không được phép đổi tên loại hệ thống
        Assert.AreEqual(0, DeviceTypeService.RenameInInventory(devices, DeviceTypeService.UnclassifiedType, "Mới"));

        int replaced = DeviceTypeService.ReplaceInInventory(devices, "Bộ điều khiển PLC", DeviceTypeService.UnclassifiedType);
        Assert.AreEqual(2, replaced);
        Assert.AreEqual(DeviceTypeService.UnclassifiedType, devices[0].DeviceType);
    }

    [TestMethod]
    public void SaveAndLoad_PersistsCustomDeviceTypes()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"nt-devtypes-{Guid.NewGuid():N}.json");
        try
        {
            var svc = new DeviceTypeService(tempPath);
            svc.Save(new[] { "PLC", "Máy POS", "IPTV" }, notify: false);

            List<string> loaded = svc.Load();
            Assert.Contains("PLC", loaded);
            Assert.Contains("Máy POS", loaded);
            Assert.Contains("IPTV", loaded);
            Assert.AreEqual(DeviceTypeService.UnclassifiedType, loaded[0]);
            Assert.AreEqual(DeviceTypeService.OtherType, loaded[^1]);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [TestMethod]
    public void DepartmentAndDeviceTypeDefaults_ProtectAndMigrateCleanly()
    {
        string prevDept = DepartmentService.DefaultLabel;
        string prevType = DeviceTypeService.ActiveUnclassifiedLabel;
        try
        {
            DepartmentService.DefaultLabel = DepartmentService.BuiltInDefaultDepartment;
            Assert.AreEqual("Chưa có bộ phận", DepartmentService.ResolveEffective(null));
            Assert.AreEqual("Chưa có bộ phận", DepartmentService.ResolveEffective("   "));
            Assert.AreEqual("IT", DepartmentService.ResolveEffective("IT"));
            Assert.IsTrue(DepartmentService.IsSystemDefault("Chưa có bộ phận"));
            Assert.IsFalse(DepartmentService.IsSystemDefault("Kế toán"));

            var devices = new List<InventoryDevice>
            {
                new() { DeviceId = Guid.NewGuid(), Department = "" },
                new() { DeviceId = Guid.NewGuid(), Department = "Chưa có bộ phận" },
                new() { DeviceId = Guid.NewGuid(), Department = "Kế toán" }
            };
            int migrated = DepartmentService.RenameDefaultInInventory(devices, "Chưa có bộ phận", "Chưa phân bổ");
            Assert.AreEqual(2, migrated);
            Assert.AreEqual("Chưa phân bổ", devices[0].Department);
            Assert.AreEqual("Chưa phân bổ", devices[1].Department);
            Assert.AreEqual("Kế toán", devices[2].Department);

            DeviceTypeService.SetActiveUnclassifiedLabel("Chưa gán loại");
            Assert.IsTrue(DeviceTypeService.IsSystemLocked("Chưa gán loại"));
            Assert.IsTrue(DeviceTypeService.IsSystemLocked(DeviceTypeService.OtherType));
            Assert.IsFalse(DeviceTypeService.IsSystemLocked("Laptop"));
        }
        finally
        {
            DepartmentService.DefaultLabel = prevDept;
            DeviceTypeService.SetActiveUnclassifiedLabel(prevType);
        }
    }
}
