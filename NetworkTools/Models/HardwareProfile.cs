using System;
using System.Text.Json.Serialization;

namespace NetworkTools.Models;

/// <summary>
/// Hồ sơ cấu hình phần cứng tùy chọn cho Máy tính, Laptop, Mini PC, Máy tính công nghiệp và Server.
/// Được lưu dạng nullable trên InventoryDevice để tương thích ngược 100% với tệp dữ liệu cũ.
/// </summary>
public sealed class HardwareProfile
{
    public static readonly string[] StorageTypeOptions =
    {
        "Chưa rõ",
        "NVMe SSD",
        "SATA SSD",
        "HDD",
        "Hỗn hợp (SSD + HDD)"
    };

    public static readonly string[] ComputerDeviceTypes =
    {
        "Máy tính",
        "Máy tính nhỏ (Mini PC)",
        "Máy tính công nghiệp",
        "Laptop",
        "Server"
    };

    public string Model { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public DateTime? PurchaseDate { get; set; }
    public DateTime? WarrantyUntil { get; set; }
    public string OperatingSystem { get; set; } = string.Empty;

    public string Cpu { get; set; } = string.Empty;
    public int? RamGb { get; set; }
    public string RamDetail { get; set; } = string.Empty;

    public static readonly string[] CommonDriveCapacityOptions =
    {
        "128 GB",
        "256 GB",
        "512 GB",
        "1 TB",
        "2 TB",
        "4 TB",
        "8 TB"
    };

    public string StorageType { get; set; } = string.Empty;
    public int SsdNvmeCount { get; set; }
    public int? SsdNvmePerDriveGb { get; set; }
    public int SsdSataCount { get; set; }
    public int? SsdSataPerDriveGb { get; set; }
    public int HddCount { get; set; }
    public int? HddPerDriveGb { get; set; }
    public int? StorageGb { get; set; }
    public string StorageDetail { get; set; } = string.Empty;

    public string Gpu { get; set; } = string.Empty;
    public string Mainboard { get; set; } = string.Empty;
    public string DisplaySpec { get; set; } = string.Empty;
    public int? BatteryHealthPercent { get; set; }
    public string UpgradeNotes { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasAnyData =>
        !string.IsNullOrWhiteSpace(Model) ||
        !string.IsNullOrWhiteSpace(SerialNumber) ||
        PurchaseDate.HasValue ||
        WarrantyUntil.HasValue ||
        !string.IsNullOrWhiteSpace(OperatingSystem) ||
        !string.IsNullOrWhiteSpace(Cpu) ||
        RamGb.HasValue ||
        !string.IsNullOrWhiteSpace(RamDetail) ||
        (!string.IsNullOrWhiteSpace(StorageType) && StorageType != "Chưa rõ") ||
        SsdNvmeCount > 0 ||
        SsdSataCount > 0 ||
        HddCount > 0 ||
        StorageGb.HasValue ||
        !string.IsNullOrWhiteSpace(StorageDetail) ||
        !string.IsNullOrWhiteSpace(Gpu) ||
        !string.IsNullOrWhiteSpace(Mainboard) ||
        !string.IsNullOrWhiteSpace(DisplaySpec) ||
        BatteryHealthPercent.HasValue ||
        !string.IsNullOrWhiteSpace(UpgradeNotes);

    [JsonIgnore]
    public bool NeedsRamUpgrade => RamGb.HasValue && RamGb.Value > 0 && RamGb.Value <= 8;

    [JsonIgnore]
    public bool HasDriveCounts => SsdNvmeCount > 0 || SsdSataCount > 0 || HddCount > 0;

    [JsonIgnore]
    public bool UsesHdd =>
        HddCount > 0 ||
        (!HasDriveCounts &&
         !string.IsNullOrWhiteSpace(StorageType) &&
         StorageType.Contains("HDD", StringComparison.OrdinalIgnoreCase));

    public (int Nvme, int Sata, int Hdd) GetEffectiveDriveCounts()
    {
        if (HasDriveCounts)
        {
            return (Math.Max(0, SsdNvmeCount), Math.Max(0, SsdSataCount), Math.Max(0, HddCount));
        }

        string t = StorageType?.Trim() ?? string.Empty;
        if (string.Equals(t, "NVMe SSD", StringComparison.OrdinalIgnoreCase)) return (1, 0, 0);
        if (string.Equals(t, "SATA SSD", StringComparison.OrdinalIgnoreCase)) return (0, 1, 0);
        if (string.Equals(t, "HDD", StringComparison.OrdinalIgnoreCase)) return (0, 0, 1);
        return (0, 0, 0);
    }

    public static string DeriveStorageType(int nvmeCount, int sataCount, int hddCount)
    {
        bool hasSsd = nvmeCount > 0 || sataCount > 0;
        if (hasSsd && hddCount > 0) return "Hỗn hợp (SSD + HDD)";
        if (nvmeCount > 0 && sataCount > 0) return "Hỗn hợp (NVMe + SATA)";
        if (nvmeCount > 0) return "NVMe SSD";
        if (sataCount > 0) return "SATA SSD";
        if (hddCount > 0) return "HDD";
        return "Chưa rõ";
    }

    [JsonIgnore]
    public string RamSummary => RamGb.HasValue && RamGb.Value > 0
        ? (string.IsNullOrWhiteSpace(RamDetail) ? $"{RamGb.Value} GB" : $"{RamGb.Value} GB ({RamDetail.Trim()})")
        : (string.IsNullOrWhiteSpace(RamDetail) ? "—" : RamDetail.Trim());

    public static int? ParseCapacityToGb(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw.Trim().ToUpperInvariant().Replace(",", ".");
        bool isTb = text.EndsWith("TB", StringComparison.Ordinal);
        string numPart = text
            .Replace("TB", string.Empty, StringComparison.Ordinal)
            .Replace("GB", string.Empty, StringComparison.Ordinal)
            .Trim();

        if (!double.TryParse(numPart, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) || value <= 0)
        {
            return null;
        }

        double gb = isTb ? value * 1000.0 : value;
        if (gb > 1000000) return null;
        return (int)Math.Round(gb);
    }

    public static string FormatCapacityLabel(int? gb)
    {
        if (!gb.HasValue || gb.Value <= 0) return string.Empty;
        if (gb.Value >= 1000 && gb.Value % 1000 == 0)
        {
            return $"{gb.Value / 1000} TB";
        }
        return $"{gb.Value} GB";
    }

    public static int? ComputeTotalStorageGb(int nvme, int? nvmeGb, int sata, int? sataGb, int hdd, int? hddGb)
    {
        int total = 0;
        bool hasAny = false;
        if (nvme > 0 && nvmeGb.HasValue && nvmeGb.Value > 0) { total += nvme * nvmeGb.Value; hasAny = true; }
        if (sata > 0 && sataGb.HasValue && sataGb.Value > 0) { total += sata * sataGb.Value; hasAny = true; }
        if (hdd > 0 && hddGb.HasValue && hddGb.Value > 0) { total += hdd * hddGb.Value; hasAny = true; }
        return hasAny ? total : null;
    }

    [JsonIgnore]
    public string StorageSummary
    {
        get
        {
            var (nvme, sata, hdd) = GetEffectiveDriveCounts();
            var driveParts = new System.Collections.Generic.List<string>(3);
            if (nvme > 0)
                driveParts.Add(SsdNvmePerDriveGb > 0 ? $"{nvme}× NVMe ({FormatCapacityLabel(SsdNvmePerDriveGb)})" : $"{nvme}× NVMe");
            if (sata > 0)
                driveParts.Add(SsdSataPerDriveGb > 0 ? $"{sata}× SSD SATA ({FormatCapacityLabel(SsdSataPerDriveGb)})" : $"{sata}× SATA");
            if (hdd > 0)
                driveParts.Add(HddPerDriveGb > 0 ? $"{hdd}× HDD ({FormatCapacityLabel(HddPerDriveGb)})" : $"{hdd}× HDD");

            string type = driveParts.Count > 0
                ? string.Join(" + ", driveParts)
                : (string.IsNullOrWhiteSpace(StorageType) || StorageType == "Chưa rõ" ? string.Empty : StorageType.Trim());
            int? computed = ComputeTotalStorageGb(nvme, SsdNvmePerDriveGb, sata, SsdSataPerDriveGb, hdd, HddPerDriveGb);
            int? totalGb = computed ?? StorageGb;
            string cap = totalGb.HasValue && totalGb.Value > 0 ? $"{totalGb.Value:N0} GB" : string.Empty;
            string detail = StorageDetail?.Trim() ?? string.Empty;

            if (cap.Length > 0 && type.Length > 0)
                return detail.Length > 0 ? $"{type} · {cap} ({detail})" : $"{type} · {cap}";
            if (cap.Length > 0)
                return detail.Length > 0 ? $"{cap} ({detail})" : cap;
            if (type.Length > 0)
                return detail.Length > 0 ? $"{type} ({detail})" : type;
            return detail.Length > 0 ? detail : "—";
        }
    }

    public string GetWarrantyStatus(DateTime now)
    {
        if (!WarrantyUntil.HasValue) return "Chưa nhập";
        double daysLeft = (WarrantyUntil.Value.Date - now.Date).TotalDays;
        if (daysLeft < 0) return "Đã hết hạn";
        if (daysLeft <= 30) return $"Sắp hết ({(int)daysLeft} ngày)";
        return "Còn hạn";
    }

    public bool IsWarrantyExpired(DateTime now) =>
        WarrantyUntil.HasValue && WarrantyUntil.Value.Date < now.Date;

    public bool IsWarrantyExpiringSoon(DateTime now, int thresholdDays = 30)
    {
        if (!WarrantyUntil.HasValue) return false;
        double daysLeft = (WarrantyUntil.Value.Date - now.Date).TotalDays;
        return daysLeft >= 0 && daysLeft <= thresholdDays;
    }

    public HardwareProfile Clone() => new()
    {
        Model = Model,
        SerialNumber = SerialNumber,
        PurchaseDate = PurchaseDate,
        WarrantyUntil = WarrantyUntil,
        OperatingSystem = OperatingSystem,
        Cpu = Cpu,
        RamGb = RamGb,
        RamDetail = RamDetail,
        StorageType = StorageType,
        SsdNvmeCount = SsdNvmeCount,
        SsdNvmePerDriveGb = SsdNvmePerDriveGb,
        SsdSataCount = SsdSataCount,
        SsdSataPerDriveGb = SsdSataPerDriveGb,
        HddCount = HddCount,
        HddPerDriveGb = HddPerDriveGb,
        StorageGb = StorageGb,
        StorageDetail = StorageDetail,
        Gpu = Gpu,
        Mainboard = Mainboard,
        DisplaySpec = DisplaySpec,
        BatteryHealthPercent = BatteryHealthPercent,
        UpgradeNotes = UpgradeNotes
    };

    public static bool AreEqual(HardwareProfile? a, HardwareProfile? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null && b is null) return true;
        if (a is null) return !b!.HasAnyData;
        if (b is null) return !a.HasAnyData;

        return string.Equals(a.Model, b.Model, StringComparison.Ordinal) &&
               string.Equals(a.SerialNumber, b.SerialNumber, StringComparison.Ordinal) &&
               a.PurchaseDate == b.PurchaseDate &&
               a.WarrantyUntil == b.WarrantyUntil &&
               string.Equals(a.OperatingSystem, b.OperatingSystem, StringComparison.Ordinal) &&
               string.Equals(a.Cpu, b.Cpu, StringComparison.Ordinal) &&
               a.RamGb == b.RamGb &&
               string.Equals(a.RamDetail, b.RamDetail, StringComparison.Ordinal) &&
               string.Equals(a.StorageType, b.StorageType, StringComparison.Ordinal) &&
               a.SsdNvmeCount == b.SsdNvmeCount &&
               a.SsdNvmePerDriveGb == b.SsdNvmePerDriveGb &&
               a.SsdSataCount == b.SsdSataCount &&
               a.SsdSataPerDriveGb == b.SsdSataPerDriveGb &&
               a.HddCount == b.HddCount &&
               a.HddPerDriveGb == b.HddPerDriveGb &&
               a.StorageGb == b.StorageGb &&
               string.Equals(a.StorageDetail, b.StorageDetail, StringComparison.Ordinal) &&
               string.Equals(a.Gpu, b.Gpu, StringComparison.Ordinal) &&
               string.Equals(a.Mainboard, b.Mainboard, StringComparison.Ordinal) &&
               string.Equals(a.DisplaySpec, b.DisplaySpec, StringComparison.Ordinal) &&
               a.BatteryHealthPercent == b.BatteryHealthPercent &&
               string.Equals(a.UpgradeNotes, b.UpgradeNotes, StringComparison.Ordinal);
    }

    public static bool IsComputerDeviceType(string? deviceType)
    {
        if (string.IsNullOrWhiteSpace(deviceType)) return false;
        string trimmed = deviceType.Trim();
        foreach (string candidate in ComputerDeviceTypes)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Áp dụng cấu hình mẫu dùng chung lên một thiết bị đích theo quy tắc an toàn:
    /// - Tuyệt đối giữ nguyên SerialNumber và BatteryHealthPercent của từng máy.
    /// - Tôn trọng loại máy (Mainboard chỉ áp cho Desktop "Máy tính"; DisplaySpec chỉ áp cho "Laptop").
    /// - Nếu overwriteExisting = false, chỉ điền vào các ô còn trống trên máy đích.
    /// </summary>
    public static HardwareProfile ApplySharedTemplate(
        HardwareProfile? existing,
        HardwareProfile template,
        string? targetDeviceType,
        bool overwriteExisting)
    {
        ArgumentNullException.ThrowIfNull(template);

        HardwareProfile result = existing?.Clone() ?? new HardwareProfile();
        string preservedSerial = result.SerialNumber;
        int? preservedBattery = result.BatteryHealthPercent;

        static string MergeText(string current, string source, bool overwrite)
        {
            if (overwrite) return string.IsNullOrWhiteSpace(source) ? current : source;
            return string.IsNullOrWhiteSpace(current) ? source : current;
        }

        static string MergeStorageType(string current, string source, bool overwrite)
        {
            bool sourceEmpty = string.IsNullOrWhiteSpace(source) || source == "Chưa rõ";
            bool currentEmpty = string.IsNullOrWhiteSpace(current) || current == "Chưa rõ";
            if (overwrite) return sourceEmpty ? current : source;
            return currentEmpty ? source : current;
        }

        result.Cpu = MergeText(result.Cpu, template.Cpu, overwriteExisting);
        result.OperatingSystem = MergeText(result.OperatingSystem, template.OperatingSystem, overwriteExisting);
        result.RamGb = overwriteExisting ? (template.RamGb ?? result.RamGb) : (result.RamGb ?? template.RamGb);
        result.RamDetail = MergeText(result.RamDetail, template.RamDetail, overwriteExisting);
        result.Gpu = MergeText(result.Gpu, template.Gpu, overwriteExisting);
        // Bugfix: PHẢI kiểm tra targetHasNoDrives TRƯỚC khi gọi MergeStorageType,
        // nếu không StorageType bị gán trước sẽ làm targetHasNoDrives luôn = false khi chọn "Chỉ điền ô trống" (Yes).
        bool targetHasNoDrives = !result.HasDriveCounts &&
                                 (string.IsNullOrWhiteSpace(result.StorageType) || result.StorageType == "Chưa rõ");
        if (template.HasDriveCounts && (overwriteExisting || targetHasNoDrives))
        {
            result.SsdNvmeCount = Math.Max(0, template.SsdNvmeCount);
            result.SsdNvmePerDriveGb = template.SsdNvmePerDriveGb;
            result.SsdSataCount = Math.Max(0, template.SsdSataCount);
            result.SsdSataPerDriveGb = template.SsdSataPerDriveGb;
            result.HddCount = Math.Max(0, template.HddCount);
            result.HddPerDriveGb = template.HddPerDriveGb;
            result.StorageType = DeriveStorageType(result.SsdNvmeCount, result.SsdSataCount, result.HddCount);
            result.StorageGb = ComputeTotalStorageGb(
                result.SsdNvmeCount, result.SsdNvmePerDriveGb,
                result.SsdSataCount, result.SsdSataPerDriveGb,
                result.HddCount, result.HddPerDriveGb) ?? template.StorageGb ?? result.StorageGb;
        }
        else
        {
            // Hỗ trợ cả dữ liệu cũ (chỉ có StorageType, chưa có *Count) bằng GetEffectiveDriveCounts().
            if (!result.HasDriveCounts)
            {
                var (effNvme, effSata, effHdd) = result.GetEffectiveDriveCounts();
                if (effNvme > 0 || effSata > 0 || effHdd > 0)
                {
                    result.SsdNvmeCount = effNvme;
                    result.SsdSataCount = effSata;
                    result.HddCount = effHdd;
                }
            }

            // Bù dung lượng/ổ còn trống cho ĐÚNG loại ổ mà máy đích đang có (giữ nguyên số lượng ổ riêng của máy đích).
            if (result.SsdNvmeCount > 0 && !result.SsdNvmePerDriveGb.HasValue && template.SsdNvmePerDriveGb.HasValue)
            {
                result.SsdNvmePerDriveGb = template.SsdNvmePerDriveGb;
            }
            if (result.SsdSataCount > 0 && !result.SsdSataPerDriveGb.HasValue && template.SsdSataPerDriveGb.HasValue)
            {
                result.SsdSataPerDriveGb = template.SsdSataPerDriveGb;
            }
            if (result.HddCount > 0 && !result.HddPerDriveGb.HasValue && template.HddPerDriveGb.HasValue)
            {
                result.HddPerDriveGb = template.HddPerDriveGb;
            }

            result.StorageType = MergeStorageType(result.StorageType, template.StorageType, overwriteExisting);
            int? recomputed = ComputeTotalStorageGb(
                result.SsdNvmeCount, result.SsdNvmePerDriveGb,
                result.SsdSataCount, result.SsdSataPerDriveGb,
                result.HddCount, result.HddPerDriveGb);
            result.StorageGb = overwriteExisting
                ? (recomputed ?? template.StorageGb ?? result.StorageGb)
                : (result.StorageGb ?? recomputed ?? template.StorageGb);
        }
        result.StorageDetail = MergeText(result.StorageDetail, template.StorageDetail, overwriteExisting);
        result.Model = MergeText(result.Model, template.Model, overwriteExisting);
        result.PurchaseDate = overwriteExisting ? (template.PurchaseDate ?? result.PurchaseDate) : (result.PurchaseDate ?? template.PurchaseDate);
        result.WarrantyUntil = overwriteExisting ? (template.WarrantyUntil ?? result.WarrantyUntil) : (result.WarrantyUntil ?? template.WarrantyUntil);
        result.UpgradeNotes = MergeText(result.UpgradeNotes, template.UpgradeNotes, overwriteExisting);

        string type = targetDeviceType?.Trim() ?? string.Empty;
        if (string.Equals(type, "Máy tính", StringComparison.OrdinalIgnoreCase))
        {
            result.Mainboard = MergeText(result.Mainboard, template.Mainboard, overwriteExisting);
        }
        else if (string.Equals(type, "Laptop", StringComparison.OrdinalIgnoreCase))
        {
            result.DisplaySpec = MergeText(result.DisplaySpec, template.DisplaySpec, overwriteExisting);
        }

        // Khóa bảo vệ tuyệt đối 2 trường định danh riêng của từng máy.
        result.SerialNumber = preservedSerial;
        result.BatteryHealthPercent = preservedBattery;
        return result;
    }
}
