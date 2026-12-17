using System.Collections.Generic;
using System.Linq;

namespace NetworkTools.Models;

/// <summary>
/// Cấu hình người dùng của NetworkTools được lưu cục bộ trong hồ sơ người dùng Windows.
/// </summary>
public sealed class AppSettings
{
    public int DefaultTimeoutMs { get; set; } = 1000;
    public int DefaultConcurrency { get; set; } = 64;
    public bool CompactDataGrid { get; set; }
    public bool OpenCsvAfterExport { get; set; }
    public List<string> RecentScanCidrs { get; set; } = new();

    public AppSettings Clone()
    {
        return new AppSettings
        {
            DefaultTimeoutMs = DefaultTimeoutMs,
            DefaultConcurrency = DefaultConcurrency,
            CompactDataGrid = CompactDataGrid,
            OpenCsvAfterExport = OpenCsvAfterExport,
            RecentScanCidrs = RecentScanCidrs?.ToList() ?? new List<string>()
        };
    }
}
