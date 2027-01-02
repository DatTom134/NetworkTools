using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class DeviceTypeServiceTests
{
    private static string CreateTempFilePath() =>
        Path.Combine(Path.GetTempPath(), $"nt-devtypes-{Guid.NewGuid():N}.json");

    [TestMethod]
    public void LoadDefinitions_MigratesLegacyStringArray_AndInfersHardwareRoles()
    {
        string path = CreateTempFilePath();
        try
        {
            var legacy = new[] { "Chưa phân loại", "PC", "IPC", "MiniPC", "Smart Phone", "Laptop", "Server", "Khác" };
            File.WriteAllText(path, JsonSerializer.Serialize(legacy));

            var service = new DeviceTypeService(path);
            List<DeviceTypeDefinition> defs = service.LoadDefinitions();

            Assert.AreEqual(HardwareFormFactorRole.DesktopModular, defs.Single(d => d.Name == "PC").HardwareRole);
            Assert.AreEqual(HardwareFormFactorRole.PrebuiltBox, defs.Single(d => d.Name == "IPC").HardwareRole);
            Assert.AreEqual(HardwareFormFactorRole.PrebuiltBox, defs.Single(d => d.Name == "MiniPC").HardwareRole);
            Assert.AreEqual(HardwareFormFactorRole.Laptop, defs.Single(d => d.Name == "Laptop").HardwareRole);
            Assert.AreEqual(HardwareFormFactorRole.PrebuiltBox, defs.Single(d => d.Name == "Server").HardwareRole);
            Assert.AreEqual(HardwareFormFactorRole.None, defs.Single(d => d.Name == "Smart Phone").HardwareRole);
            Assert.IsTrue(defs.Single(d => d.Name == "Chưa phân loại").IsSystemLocked);
            Assert.IsTrue(defs.Single(d => d.Name == "Khác").IsSystemLocked);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void RenameInInventory_PreservesDeviceTypeIdAndHardwareRole_EvenWithCustomName()
    {
        var customDef = new DeviceTypeDefinition
        {
            Id = "custom-kiosk-01",
            Name = "Kiosk cảm ứng",
            HardwareRole = HardwareFormFactorRole.PrebuiltBox
        };
        var defs = DeviceTypeService.NormalizeDefinitions(new[] { customDef });
        var dev = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.1.50",
            DeviceTypeId = customDef.Id,
            DeviceType = customDef.Name
        };

        int renamed = DeviceTypeService.RenameInInventory(new[] { dev }, customDef.Id, customDef.Name, "Thiết bị sảnh A");
        customDef.Name = "Thiết bị sảnh A";

        Assert.AreEqual(1, renamed);
        Assert.AreEqual("custom-kiosk-01", dev.DeviceTypeId);
        Assert.AreEqual("Thiết bị sảnh A", dev.DeviceType);
        Assert.AreEqual(
            HardwareFormFactorRole.PrebuiltBox,
            DeviceTypeService.ResolveHardwareRole(defs, dev.DeviceTypeId, dev.DeviceType));
    }

    [TestMethod]
    public void ReplaceInInventory_UpdatesBothDeviceTypeIdAndName()
    {
        var dev = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.1.51",
            DeviceTypeId = "custom-old",
            DeviceType = "Loại cũ"
        };

        int count = DeviceTypeService.ReplaceInInventory(
            new[] { dev },
            removedTypeId: "custom-old",
            removedName: "Loại cũ",
            replacementTypeId: DeviceTypeService.UnclassifiedId,
            replacementName: DeviceTypeService.UnclassifiedType);

        Assert.AreEqual(1, count);
        Assert.AreEqual(DeviceTypeService.UnclassifiedId, dev.DeviceTypeId);
        Assert.AreEqual(DeviceTypeService.UnclassifiedType, dev.DeviceType);
    }

    [TestMethod]
    public void SaveByStringNames_PreservesExistingIdAndCustomHardwareRole()
    {
        string path = CreateTempFilePath();
        try
        {
            var service = new DeviceTypeService(path);
            var defs = DeviceTypeService.NormalizeDefinitions(new[]
            {
                new DeviceTypeDefinition
                {
                    Id = "custom-station-99",
                    Name = "Máy trạm Line 1",
                    HardwareRole = HardwareFormFactorRole.DesktopModular
                }
            });
            service.SaveDefinitions(defs, notify: false);

            service.Save(new[] { "Chưa phân loại", "Máy trạm Line 1", "Switch", "Khác" }, notify: false);
            List<DeviceTypeDefinition> reloaded = service.LoadDefinitions();

            DeviceTypeDefinition station = reloaded.Single(d => d.Name == "Máy trạm Line 1");
            Assert.AreEqual("custom-station-99", station.Id);
            Assert.AreEqual(HardwareFormFactorRole.DesktopModular, station.HardwareRole);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public void ResolveTypeId_ReturnsNewTypeId_PreventingStaleDesktopIdWhenChangedToSwitch()
    {
        List<DeviceTypeDefinition> defs = DeviceTypeService.NormalizeDefinitions(new[]
        {
            new DeviceTypeDefinition { Id = "builtin-desktop", Name = "PC VP", HardwareRole = HardwareFormFactorRole.DesktopModular },
            new DeviceTypeDefinition { Id = "builtin-switch", Name = "Switch", HardwareRole = HardwareFormFactorRole.None }
        });

        string? newId = DeviceTypeService.ResolveTypeId(defs, "Switch");
        Assert.AreEqual("builtin-switch", newId);
        Assert.AreEqual(
            HardwareFormFactorRole.None,
            DeviceTypeService.ResolveHardwareRole(defs, newId, "Switch"));
    }

    [TestMethod]
    public void ActiveUnclassifiedLabel_IsUsedByNormalizeAndIsUnclassified()
    {
        string previous = DeviceTypeService.ActiveUnclassifiedLabel;
        try
        {
            DeviceTypeService.SetActiveUnclassifiedLabel("Unclassified");
            Assert.IsTrue(DeviceTypeService.IsUnclassified("Unclassified"));
            Assert.IsTrue(DeviceTypeService.IsUnclassified("Chưa phân loại"));
            Assert.IsTrue(DeviceTypeService.IsUnclassified(string.Empty));
            Assert.IsFalse(DeviceTypeService.IsUnclassified("Switch"));

            List<DeviceTypeDefinition> normalized = DeviceTypeService.NormalizeDefinitions(new[]
            {
                new DeviceTypeDefinition { Id = DeviceTypeService.UnclassifiedId, Name = "Chưa phân loại" },
                new DeviceTypeDefinition { Id = "builtin-switch", Name = "Switch" }
            });

            Assert.AreEqual("Unclassified", normalized[0].Name);
            Assert.AreEqual(DeviceTypeService.UnclassifiedId, normalized[0].Id);
            Assert.AreEqual(1, normalized.Count(d => d.Id == DeviceTypeService.UnclassifiedId));
        }
        finally
        {
            DeviceTypeService.SetActiveUnclassifiedLabel(previous);
        }
    }
}
