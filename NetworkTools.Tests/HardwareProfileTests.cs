using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;

namespace NetworkTools.Tests;

[TestClass]
public sealed class HardwareProfileTests
{
    [TestMethod]
    public void LegacyJsonWithoutHardware_DeserializesWithNullHardware()
    {
        const string legacyJson = """
            {"IpAddress":"192.168.110.10","Hostname":"PC-OLD","DeviceType":"Máy tính","AllocationState":"Đang sử dụng"}
            """;

        InventoryDevice? dev = JsonSerializer.Deserialize<InventoryDevice>(legacyJson);
        Assert.IsNotNull(dev);
        Assert.IsNull(dev.Hardware);
        Assert.IsTrue(HardwareProfile.IsComputerDeviceType(dev.DeviceType));
    }

    [TestMethod]
    public void Clone_DeepCopiesHardwareProfileIndependently()
    {
        var original = new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            IpAddress = "192.168.110.20",
            Hostname = "LAPTOP-01",
            DeviceType = "Laptop",
            Hardware = new HardwareProfile
            {
                Model = "ThinkPad T14",
                Cpu = "i7-1355U",
                RamGb = 16,
                StorageType = "NVMe SSD",
                StorageGb = 512
            }
        };

        InventoryDevice copy = original.Clone();
        Assert.IsNotNull(copy.Hardware);
        Assert.IsTrue(HardwareProfile.AreEqual(original.Hardware, copy.Hardware));

        copy.Hardware.RamGb = 32;
        Assert.AreEqual(16, original.Hardware.RamGb);
        Assert.IsFalse(HardwareProfile.AreEqual(original.Hardware, copy.Hardware));
    }

    [TestMethod]
    public void FlagsAndWarrantyStatus_ComputeCorrectly()
    {
        DateTime now = new(2026, 12, 30);
        var lowSpec = new HardwareProfile
        {
            RamGb = 8,
            StorageType = "HDD",
            WarrantyUntil = now.AddDays(15)
        };

        Assert.IsTrue(lowSpec.HasAnyData);
        Assert.IsTrue(lowSpec.NeedsRamUpgrade);
        Assert.IsTrue(lowSpec.UsesHdd);
        Assert.IsTrue(lowSpec.IsWarrantyExpiringSoon(now));
        Assert.IsFalse(lowSpec.IsWarrantyExpired(now));
        Assert.AreEqual("Sắp hết (15 ngày)", lowSpec.GetWarrantyStatus(now));

        var expired = new HardwareProfile
        {
            RamGb = 16,
            StorageType = "NVMe SSD",
            WarrantyUntil = now.AddDays(-5)
        };
        Assert.IsFalse(expired.NeedsRamUpgrade);
        Assert.IsFalse(expired.UsesHdd);
        Assert.IsTrue(expired.IsWarrantyExpired(now));
        Assert.AreEqual("Đã hết hạn", expired.GetWarrantyStatus(now));
    }

    [TestMethod]
    public void AreEqual_TreatsNullAndEmptyProfileAsEqual()
    {
        Assert.IsTrue(HardwareProfile.AreEqual(null, new HardwareProfile()));
        Assert.IsFalse(HardwareProfile.AreEqual(null, new HardwareProfile { Model = "OptiPlex 7010" }));
    }

    [TestMethod]
    public void ApplySharedTemplate_RespectsEmptyOnlyOverwriteAndFormFactor_AndPreservesSerialAndBattery()
    {
        var template = new HardwareProfile
        {
            Cpu = "i5-12400",
            RamGb = 16,
            StorageType = "NVMe SSD",
            StorageGb = 512,
            Mainboard = "ASUS B760M",
            DisplaySpec = "14\" FHD",
            SerialNumber = "SHOULD-NOT-COPY",
            BatteryHealthPercent = 99
        };

        // Case 1: Desktop (Chỉ điền vào ô trống)
        var desktopExisting = new HardwareProfile
        {
            Cpu = "i3-10100",
            SerialNumber = "DESK-SERIAL",
            BatteryHealthPercent = null
        };
        HardwareProfile desktopMerged = HardwareProfile.ApplySharedTemplate(
            desktopExisting, template, "Máy tính", overwriteExisting: false);
        Assert.AreEqual("i3-10100", desktopMerged.Cpu); // giữ ô đã nhập
        Assert.AreEqual(16, desktopMerged.RamGb); // điền ô trống
        Assert.AreEqual("ASUS B760M", desktopMerged.Mainboard); // đúng Desktop
        Assert.AreEqual(string.Empty, desktopMerged.DisplaySpec); // không copy màn Laptop vào Desktop
        Assert.AreEqual("DESK-SERIAL", desktopMerged.SerialNumber); // bảo toàn Serial
        Assert.IsNull(desktopMerged.BatteryHealthPercent); // bảo toàn Pin

        // Case 2: Laptop (Ghi đè thông số dùng chung)
        var laptopExisting = new HardwareProfile
        {
            Cpu = "i5-1135G7",
            RamGb = 8,
            SerialNumber = "LAP-TAG-999",
            BatteryHealthPercent = 82
        };
        HardwareProfile laptopOverwritten = HardwareProfile.ApplySharedTemplate(
            laptopExisting, template, "Laptop", overwriteExisting: true);
        Assert.AreEqual("i5-12400", laptopOverwritten.Cpu); // đã ghi đè
        Assert.AreEqual(16, laptopOverwritten.RamGb); // đã ghi đè
        Assert.AreEqual("14\" FHD", laptopOverwritten.DisplaySpec); // đúng Laptop
        Assert.AreEqual(string.Empty, laptopOverwritten.Mainboard); // không copy Mainboard Desktop vào Laptop
        Assert.AreEqual("LAP-TAG-999", laptopOverwritten.SerialNumber); // bảo toàn Serial
        Assert.AreEqual(82, laptopOverwritten.BatteryHealthPercent); // bảo toàn Pin
    }

    [TestMethod]
    public void MultiDriveStorage_ComputesTypeFallbackSummaryAndUsesHdd()
    {
        // Legacy record (no counts yet) falls back cleanly
        var legacy = new HardwareProfile { StorageType = "NVMe SSD" };
        Assert.AreEqual((1, 0, 0), legacy.GetEffectiveDriveCounts());
        Assert.IsFalse(legacy.UsesHdd);

        // Legacy hybrid string still triggers UsesHdd
        var legacyHybrid = new HardwareProfile { StorageType = "Hỗn hợp (SSD + HDD)" };
        Assert.IsTrue(legacyHybrid.UsesHdd);

        // New multi-drive counts
        var multi = new HardwareProfile
        {
            SsdNvmeCount = 1,
            SsdSataCount = 0,
            HddCount = 2,
            StorageGb = 2512
        };
        Assert.IsTrue(multi.HasAnyData);
        Assert.IsTrue(multi.UsesHdd);
        Assert.AreEqual("Hỗn hợp (SSD + HDD)", HardwareProfile.DeriveStorageType(1, 0, 2));
        Assert.AreEqual("Hỗn hợp (NVMe + SATA)", HardwareProfile.DeriveStorageType(1, 1, 0));
        Assert.AreEqual("1× NVMe + 2× HDD · 2,512 GB", multi.StorageSummary);

        // ApplySharedTemplate preserves existing drives when overwriteExisting = false
        var existing = new HardwareProfile { SsdSataCount = 1, StorageType = "SATA SSD" };
        HardwareProfile merged = HardwareProfile.ApplySharedTemplate(existing, multi, "Máy tính", overwriteExisting: false);
        Assert.AreEqual(1, merged.SsdSataCount);
        Assert.AreEqual(0, merged.HddCount);

        // Overwrite replaces drive counts and recomputes StorageType
        HardwareProfile overwritten = HardwareProfile.ApplySharedTemplate(existing, multi, "Máy tính", overwriteExisting: true);
        Assert.AreEqual(1, overwritten.SsdNvmeCount);
        Assert.AreEqual(2, overwritten.HddCount);
        Assert.AreEqual("Hỗn hợp (SSD + HDD)", overwritten.StorageType);
    }

    [TestMethod]
    public void PerDriveCapacity_ParsesFormatsAndComputesTotalGb()
    {
        Assert.AreEqual(512, HardwareProfile.ParseCapacityToGb("512 GB"));
        Assert.AreEqual(512, HardwareProfile.ParseCapacityToGb("512"));
        Assert.AreEqual(1000, HardwareProfile.ParseCapacityToGb("1 TB"));
        Assert.AreEqual(1500, HardwareProfile.ParseCapacityToGb("1.5TB"));
        Assert.IsNull(HardwareProfile.ParseCapacityToGb("abc"));

        Assert.AreEqual("512 GB", HardwareProfile.FormatCapacityLabel(512));
        Assert.AreEqual("2 TB", HardwareProfile.FormatCapacityLabel(2000));

        int? total = HardwareProfile.ComputeTotalStorageGb(1, 512, 1, 256, 2, 1000);
        Assert.AreEqual(2768, total);

        var profile = new HardwareProfile
        {
            SsdNvmeCount = 1,
            SsdNvmePerDriveGb = 512,
            HddCount = 2,
            HddPerDriveGb = 1000
        };
        Assert.AreEqual("1× NVMe (512 GB) + 2× HDD (1 TB) · 2,512 GB", profile.StorageSummary);
    }

    [TestMethod]
    public void ApplySharedTemplate_EmptyTarget_CopiesDriveCountsAndPerDriveSizes_WhenOverwriteFalse()
    {
        var template = new HardwareProfile
        {
            Cpu = "i5-12400",
            RamGb = 16,
            SsdNvmeCount = 1,
            SsdNvmePerDriveGb = 512,
            HddCount = 2,
            HddPerDriveGb = 1000,
            StorageType = "Hỗn hợp (SSD + HDD)",
            StorageGb = 2512
        };

        HardwareProfile merged = HardwareProfile.ApplySharedTemplate(
            existing: null,
            template: template,
            targetDeviceType: "Máy tính",
            overwriteExisting: false);

        Assert.AreEqual(1, merged.SsdNvmeCount);
        Assert.AreEqual(512, merged.SsdNvmePerDriveGb);
        Assert.AreEqual(2, merged.HddCount);
        Assert.AreEqual(1000, merged.HddPerDriveGb);
        Assert.AreEqual("Hỗn hợp (SSD + HDD)", merged.StorageType);
        Assert.AreEqual(2512, merged.StorageGb);
    }

    [TestMethod]
    public void ApplySharedTemplate_ExistingDrivesMissingCapacity_FillsMatchingPerDriveSizeOnly()
    {
        var template = new HardwareProfile
        {
            SsdNvmeCount = 1,
            SsdNvmePerDriveGb = 512,
            HddCount = 1,
            HddPerDriveGb = 1000,
            StorageType = "Hỗn hợp (SSD + HDD)"
        };

        var target = new HardwareProfile
        {
            SsdNvmeCount = 1,
            SsdNvmePerDriveGb = null, // chưa nhập dung lượng NVMe
            HddCount = 2,
            HddPerDriveGb = null, // chưa nhập dung lượng HDD (có 2 ổ riêng)
            StorageType = "Hỗn hợp (SSD + HDD)"
        };

        HardwareProfile merged = HardwareProfile.ApplySharedTemplate(target, template, "Máy tính", overwriteExisting: false);
        Assert.AreEqual(1, merged.SsdNvmeCount);
        Assert.AreEqual(512, merged.SsdNvmePerDriveGb);
        Assert.AreEqual(2, merged.HddCount); // giữ nguyên 2 ổ HDD riêng của máy đích
        Assert.AreEqual(1000, merged.HddPerDriveGb); // bù dung lượng/ổ từ mẫu
        Assert.AreEqual(2512, merged.StorageGb); // tự tính lại: 1×512 + 2×1000

        // Legacy target: chỉ có StorageType = "NVMe SSD", Count = 0
        var legacyTarget = new HardwareProfile { StorageType = "NVMe SSD" };
        HardwareProfile legacyMerged = HardwareProfile.ApplySharedTemplate(legacyTarget, template, "Máy tính", overwriteExisting: false);
        Assert.AreEqual(1, legacyMerged.SsdNvmeCount);
        Assert.AreEqual(512, legacyMerged.SsdNvmePerDriveGb);
        Assert.AreEqual(512, legacyMerged.StorageGb);
    }
}
