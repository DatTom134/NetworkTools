using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Đọc và lưu cấu hình ứng dụng trong thư mục LocalApplicationData của người dùng.
/// </summary>
public static class AppSettingsService
{
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetworkTools");

    private static readonly string SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Tải cấu hình. Nếu chưa có tệp hoặc tệp không hợp lệ, sử dụng giá trị mặc định an toàn.
    /// </summary>
    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

            if (settings is null || !IsValid(settings))
            {
                return new AppSettings();
            }

            settings.RecentScanCidrs = (settings.RecentScanCidrs ?? new List<string>())
                .Where(cidr => !string.IsNullOrWhiteSpace(cidr))
                .Select(cidr => cidr.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();

            var mergedShortcuts = AppSettings.CreateDefaultShortcuts();
            if (settings.Shortcuts is not null)
            {
                foreach (var kv in settings.Shortcuts)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                    {
                        mergedShortcuts[kv.Key] = kv.Value;
                    }
                }
            }
            settings.Shortcuts = mergedShortcuts;
            if (string.IsNullOrWhiteSpace(settings.ThemeMode)) settings.ThemeMode = "Light";

            return settings;
        }
        catch (Exception ex) when (
            ex is IOException ||
            ex is UnauthorizedAccessException ||
            ex is JsonException ||
            ex is NotSupportedException)
        {
            // Lỗi đọc cấu hình không được ngăn ứng dụng khởi động.
            return new AppSettings();
        }
    }

    /// <summary>
    /// Lưu cấu hình sau khi xác thực các giá trị số.
    /// </summary>
    public static void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!IsValid(settings))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                "Timeout phải từ 1 đến 60000 ms và concurrency phải từ 1 đến 256.");
        }

        Directory.CreateDirectory(SettingsDirectory);
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsFilePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static bool IsValid(AppSettings settings)
    {
        return settings.DefaultTimeoutMs is >= 1 and <= NetworkScanner.MAX_TIMEOUT_MS &&
               settings.DefaultConcurrency is >= 1 and <= NetworkScanner.MAX_CONCURRENT_PINGS &&
               settings.WatchlistIntervalSeconds is >= 5 and <= 3600 &&
               settings.WatchlistFailureThreshold is >= 1 and <= 10;
    }
}
