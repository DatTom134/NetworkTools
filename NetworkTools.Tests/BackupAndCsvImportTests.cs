using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class BackupAndCsvImportTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NetworkTools_BackupCsv_{Guid.NewGuid():N}");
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
    public void CsvImport_MapsNonStandardColumnsMultiIpAndCustomAttributes()
    {
        string csv =
            "Mã TS;Tên máy;IP nội bộ;Loại;Dây chuyền;Màn hình đi kèm;Trạng thái cấp phát\n" +
            "TS-01;PC-XUONG-1;\"192.168.1.50, 10.0.0.50\";IPC;Line A;\"Dell 24, HP 22\";Giữ chỗ\n" +
            "TS-02;CAM-CONG;192.168.1.80;CCTV;Cổng chính;;Đang dùng\n";

        var service = new CsvDeviceImportService();
        CsvImportTable table = service.ParseContent(csv);

        Assert.AreEqual(7, table.Headers.Count);
        Assert.AreEqual(2, table.Rows.Count);

        var mappings = new Dictionary<int, string>();
        for (int i = 0; i < table.Headers.Count; i++)
        {
            mappings[i] = CsvDeviceImportService.SuggestTargetField(table.Headers[i]);
        }

        // Cột "Dây chuyền" không thuộc trường chuẩn -> tự động ánh xạ vào CustomAttribute
        Assert.AreEqual("Thuộc tính mở rộng (CustomAttribute)", mappings[4]);

        CsvImportResult result = service.ImportAndMerge(table, mappings, Array.Empty<InventoryDevice>());
        Assert.AreEqual(2, result.AddedCount);
        Assert.AreEqual(0, result.SkippedCount);

        InventoryDevice pc = result.MergedDevices.First(d => d.AssetTag == "TS-01");
        Assert.AreEqual("192.168.1.50", pc.IpAddress);
        Assert.IsTrue(pc.AdditionalIps.Contains("10.0.0.50"));
        Assert.AreEqual("Máy tính công nghiệp", pc.DeviceType);
        Assert.AreEqual("Giữ chỗ / Tạm vắng", pc.AllocationState);
        Assert.AreEqual(2, pc.AttachedComponents.Count);
        Assert.AreEqual("Line A", pc.CustomAttributes["Dây chuyền"]);
    }

    [TestMethod]
    public void DataBackupService_ExportsAndRestoresZipRoundTrip()
    {
        string sourceDataDir = Path.Combine(_tempDir, "source");
        string restoreDataDir = Path.Combine(_tempDir, "restored");
        string zipPath = Path.Combine(_tempDir, "backup.zip");
        Directory.CreateDirectory(sourceDataDir);
        File.WriteAllText(Path.Combine(sourceDataDir, "device-inventory.json"), "[{\"IpAddress\":\"192.168.1.10\"}]");
        Directory.CreateDirectory(Path.Combine(sourceDataDir, "audit-logs"));
        File.WriteAllText(Path.Combine(sourceDataDir, "audit-logs", "audit-2026-12.jsonl"), "{\"Action\":\"Created\"}");

        var exportService = new DataBackupService(sourceDataDir);
        int exportedCount = exportService.ExportBackupZip(zipPath);
        Assert.AreEqual(2, exportedCount);
        Assert.IsTrue(File.Exists(zipPath));

        var restoreService = new DataBackupService(restoreDataDir);
        int restoredCount = restoreService.RestoreBackupZip(zipPath);
        Assert.AreEqual(2, restoredCount);
        Assert.IsTrue(File.Exists(Path.Combine(restoreDataDir, "device-inventory.json")));
        Assert.IsTrue(File.Exists(Path.Combine(restoreDataDir, "audit-logs", "audit-2026-12.jsonl")));
    }
}
