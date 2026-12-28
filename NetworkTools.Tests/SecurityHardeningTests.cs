using System;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Services;

namespace NetworkTools.Tests;

[TestClass]
public sealed class SecurityHardeningTests
{
    [TestMethod]
    public void CsvEscapeField_NeutralizesFormulaPrefixes()
    {
        Assert.AreEqual("'=CMD|' /C calc'!A0", CsvExportService.EscapeField("=CMD|' /C calc'!A0"));
        Assert.AreEqual("'+1+1", CsvExportService.EscapeField("+1+1"));
        Assert.AreEqual("'-2+3", CsvExportService.EscapeField("-2+3"));
        Assert.AreEqual("\"'@SUM(1,1)\"", CsvExportService.EscapeField("@SUM(1,1)"));
        Assert.AreEqual("\"'=1,2\"", CsvExportService.EscapeField("=1,2"));
        Assert.AreEqual("normal-host", CsvExportService.EscapeField("normal-host"));
    }

    [TestMethod]
    public void RestoreBackupZip_RejectsZipSlipTraversalEntry()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"NetworkTools_SecTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string dataDir = Path.Combine(tempRoot, "data");
        string zipPath = Path.Combine(tempRoot, "malicious.zip");

        try
        {
            using (FileStream fs = File.Create(zipPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                ZipArchiveEntry valid = archive.CreateEntry("settings.json");
                using (var w = new StreamWriter(valid.Open())) w.Write("{}");

                ZipArchiveEntry traversal = archive.CreateEntry("../evil.json");
                using (var w = new StreamWriter(traversal.Open())) w.Write("{\"bad\":true}");
            }

            var service = new DataBackupService(dataDir);
            Assert.ThrowsExactly<InvalidDataException>(() => service.RestoreBackupZip(zipPath));
            Assert.IsFalse(File.Exists(Path.Combine(tempRoot, "evil.json")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    [TestMethod]
    public void RestoreBackupZip_SkipsDisallowedFileExtensions()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"NetworkTools_SecExt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string dataDir = Path.Combine(tempRoot, "data");
        string zipPath = Path.Combine(tempRoot, "mixed.zip");

        try
        {
            using (FileStream fs = File.Create(zipPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                ZipArchiveEntry valid = archive.CreateEntry("settings.json");
                using (var w = new StreamWriter(valid.Open())) w.Write("{}");

                ZipArchiveEntry exe = archive.CreateEntry("payload.exe");
                using (var w = new StreamWriter(exe.Open())) w.Write("not-allowed");
            }

            var service = new DataBackupService(dataDir);
            int restored = service.RestoreBackupZip(zipPath);

            Assert.AreEqual(1, restored);
            Assert.IsTrue(File.Exists(Path.Combine(dataDir, "settings.json")));
            Assert.IsFalse(File.Exists(Path.Combine(dataDir, "payload.exe")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }
}
