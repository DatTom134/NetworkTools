using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace NetworkTools.Services;

/// <summary>
/// Sao lưu và khôi phục toàn bộ dữ liệu cục bộ của NetworkTools (inventory, bindings, audit-logs, settings) dưới dạng tệp .zip.
/// </summary>
public sealed class DataBackupService
{
    private readonly string _dataDirectory;

    public DataBackupService(string? dataDirectory = null)
    {
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NetworkTools")
            : dataDirectory;
    }

    public string DataDirectory => _dataDirectory;

    public int ExportBackupZip(string destinationZipPath)
    {
        if (string.IsNullOrWhiteSpace(destinationZipPath))
        {
            throw new ArgumentException("Đường dẫn tệp sao lưu không hợp lệ.", nameof(destinationZipPath));
        }

        Directory.CreateDirectory(_dataDirectory);
        string? parentDir = Path.GetDirectoryName(destinationZipPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        if (File.Exists(destinationZipPath))
        {
            File.Delete(destinationZipPath);
        }

        int fileCount = 0;
        using FileStream zipStream = new(destinationZipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using ZipArchive archive = new(zipStream, ZipArchiveMode.Create, leaveOpen: false);

        foreach (string filePath in Directory.EnumerateFiles(_dataDirectory, "*", SearchOption.AllDirectories))
        {
            string fileName = Path.GetFileName(filePath);
            if (string.Equals(fileName, "startup-error.log", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(_dataDirectory, filePath);
            archive.CreateEntryFromFile(filePath, relativePath, CompressionLevel.Optimal);
            fileCount++;
        }

        return fileCount;
    }

    public int RestoreBackupZip(string sourceZipPath)
    {
        if (string.IsNullOrWhiteSpace(sourceZipPath) || !File.Exists(sourceZipPath))
        {
            throw new FileNotFoundException("Không tìm thấy tệp sao lưu.", sourceZipPath);
        }

        string tempExtractDir = Path.Combine(Path.GetTempPath(), $"NetworkTools_Restore_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(tempExtractDir);
            ZipFile.ExtractToDirectory(sourceZipPath, tempExtractDir, overwriteFiles: true);

            string[] extractedFiles = Directory.GetFiles(tempExtractDir, "*", SearchOption.AllDirectories);
            bool looksValid = extractedFiles.Any(f =>
            {
                string name = Path.GetFileName(f);
                return string.Equals(name, "device-inventory.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "inventory.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "settings.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "ip-mac-bindings.json", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith("audit-", StringComparison.OrdinalIgnoreCase);
            });

            if (!looksValid)
            {
                throw new InvalidDataException("Tệp .zip không chứa dữ liệu sao lưu hợp lệ của NetworkTools.");
            }

            Directory.CreateDirectory(_dataDirectory);
            int restoredCount = 0;
            foreach (string sourceFile in extractedFiles)
            {
                string relative = Path.GetRelativePath(tempExtractDir, sourceFile);
                string targetFile = Path.GetFullPath(Path.Combine(_dataDirectory, relative));
                if (!targetFile.StartsWith(Path.GetFullPath(_dataDirectory), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? targetDir = Path.GetDirectoryName(targetFile);
                if (!string.IsNullOrWhiteSpace(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                File.Copy(sourceFile, targetFile, overwrite: true);
                restoredCount++;
            }

            return restoredCount;
        }
        finally
        {
            if (Directory.Exists(tempExtractDir))
            {
                try { Directory.Delete(tempExtractDir, recursive: true); } catch { }
            }
        }
    }
}
