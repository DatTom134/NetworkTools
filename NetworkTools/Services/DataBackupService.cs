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
    public string BackupsDirectory => Path.Combine(_dataDirectory, "backups");

    /// <summary>Tạo sẵn các thư mục dữ liệu chuẩn (%LOCALAPPDATA%\NetworkTools, backups, audit-logs).</summary>
    public void EnsureDataFolders()
    {
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(Path.Combine(_dataDirectory, "audit-logs"));
    }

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

    private const int MaxRestoreEntryCount = 500;
    private const long MaxSingleEntryBytes = 50L * 1024 * 1024;
    private const long MaxRestoreTotalBytes = 100L * 1024 * 1024;
    private static readonly HashSet<string> AllowedRestoreExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json",
        ".jsonl",
        ".csv"
    };

    public int RestoreBackupZip(string sourceZipPath)
    {
        if (string.IsNullOrWhiteSpace(sourceZipPath) || !File.Exists(sourceZipPath))
        {
            throw new FileNotFoundException("Không tìm thấy tệp sao lưu.", sourceZipPath);
        }

        string tempExtractDir = Path.Combine(Path.GetTempPath(), $"NetworkTools_Restore_{Guid.NewGuid():N}");
        string tempRootWithSeparator = EnsureTrailingSeparator(Path.GetFullPath(tempExtractDir));
        string dataRootWithSeparator = EnsureTrailingSeparator(Path.GetFullPath(_dataDirectory));
        try
        {
            Directory.CreateDirectory(tempExtractDir);
            ExtractValidatedZipEntries(sourceZipPath, tempRootWithSeparator);

            string[] extractedFiles = Directory.GetFiles(tempExtractDir, "*", SearchOption.AllDirectories);
            bool looksValid = extractedFiles.Any(f =>
            {
                string name = Path.GetFileName(f);
                return string.Equals(name, "device-inventory.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "inventory.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "settings.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "ip-mac-bindings.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "device-types.json", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "departments.json", StringComparison.OrdinalIgnoreCase) ||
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
                string ext = Path.GetExtension(sourceFile);
                if (!AllowedRestoreExtensions.Contains(ext))
                {
                    continue;
                }

                string relative = Path.GetRelativePath(tempExtractDir, sourceFile);
                string targetFile = Path.GetFullPath(Path.Combine(_dataDirectory, relative));
                if (!targetFile.StartsWith(dataRootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Tệp sao lưu chứa đường dẫn vượt khỏi thư mục dữ liệu.");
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

    private static void ExtractValidatedZipEntries(string sourceZipPath, string tempRootWithSeparator)
    {
        using ZipArchive archive = ZipFile.OpenRead(sourceZipPath);
        if (archive.Entries.Count > MaxRestoreEntryCount)
        {
            throw new InvalidDataException($"Tệp sao lưu có quá nhiều tệp con ({archive.Entries.Count} > {MaxRestoreEntryCount}).");
        }

        long totalBytes = 0;
        byte[] buffer = new byte[81920];
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            string destinationPath = Path.GetFullPath(Path.Combine(tempRootWithSeparator, entry.FullName));
            if (!destinationPath.StartsWith(tempRootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Phát hiện đường dẫn không an toàn trong tệp .zip: {entry.FullName}");
            }

            string ext = Path.GetExtension(destinationPath);
            if (!AllowedRestoreExtensions.Contains(ext))
            {
                continue;
            }

            string? destDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            long entryBytes = 0;
            using Stream input = entry.Open();
            using FileStream output = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                entryBytes += read;
                totalBytes += read;
                if (entryBytes > MaxSingleEntryBytes || totalBytes > MaxRestoreTotalBytes)
                {
                    throw new InvalidDataException("Dung lượng giải nén vượt giới hạn an toàn (nghi ngờ Zip Bomb).");
                }

                output.Write(buffer, 0, read);
            }
        }
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;
}
