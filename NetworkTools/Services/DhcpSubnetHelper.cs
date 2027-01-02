using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed record IpAssignmentOption(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Nhận diện chính sách dải mạng DHCP động, dải IP tĩnh ngoại lệ (VD: máy in/scan trong dải DHCP),
/// chế độ cấp IP ghi đè trên từng thiết bị (Auto / Static / Dhcp), và phân loại thiết bị cần xác minh.
/// </summary>
public static class DhcpSubnetHelper
{
    public const int DefaultStaleHours = 24;
    public const string ModeAuto = "Auto";
    public const string ModeStatic = "Static";
    public const string ModeDhcp = "Dhcp";

    public static readonly IReadOnlyList<IpAssignmentOption> AssignmentOptions = new[]
    {
        new IpAssignmentOption(ModeAuto, "Theo dải mạng"),
        new IpAssignmentOption(ModeStatic, "IP tĩnh (Cố định)"),
        new IpAssignmentOption(ModeDhcp, "DHCP (Động)")
    };

    private static readonly int[] PrinterScannerPorts = { 9100, 515, 631 };

    public static string NormalizeAssignmentMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "static" => ModeStatic,
            "dhcp" => ModeDhcp,
            _ => ModeAuto
        };

    public static List<string> ParseCidrs(string? raw, out List<string> invalidEntries)
    {
        var valid = new List<string>();
        invalidEntries = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return valid;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] tokens = raw.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string token in tokens)
        {
            if (TryNormalizeCidr(token, out string normalized))
            {
                if (seen.Add(normalized)) valid.Add(normalized);
            }
            else
            {
                invalidEntries.Add(token);
            }
        }
        return valid;
    }

    /// <summary>
    /// Hỗ trợ 4 định dạng cho dải IP tĩnh ngoại lệ:
    /// - IP đơn: 192.168.111.210
    /// - Dải octet cuối: 192.168.111.200-250
    /// - Dải IPv4 đầy đủ: 192.168.111.200-192.168.111.250
    /// - CIDR: 192.168.111.240/28
    /// </summary>
    public static List<string> ParseStaticExceptionRanges(string? raw, out List<string> invalidEntries)
    {
        var valid = new List<string>();
        invalidEntries = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return valid;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] tokens = raw.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string token in tokens)
        {
            if (TryNormalizeStaticRange(token, out string normalized))
            {
                if (seen.Add(normalized)) valid.Add(normalized);
            }
            else
            {
                invalidEntries.Add(token);
            }
        }
        return valid;
    }

    public static bool TryNormalizeCidr(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string[] parts = raw.Trim().Split('/');
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0].Trim(), out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        if (!int.TryParse(parts[1].Trim(), out int prefix) || prefix < 8 || prefix > 32)
            return false;

        uint ipVal = IpToUInt32(ip);
        uint mask = uint.MaxValue << (32 - prefix);
        uint network = ipVal & mask;
        normalized = $"{UInt32ToIp(network)}/{prefix}";
        return true;
    }

    public static bool TryNormalizeStaticRange(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string trimmed = raw.Trim();

        if (trimmed.Contains('/'))
        {
            return TryNormalizeCidr(trimmed, out normalized);
        }

        if (trimmed.Contains('-'))
        {
            string[] parts = trimmed.Split('-', 2, StringSplitOptions.TrimEntries);
            if (!TryParseIpv4(parts[0], out uint startIp)) return false;

            if (TryParseIpv4(parts[1], out uint endIp))
            {
                if (endIp < startIp) (startIp, endIp) = (endIp, startIp);
                normalized = $"{UInt32ToIp(startIp)}-{UInt32ToIp(endIp)}";
                return true;
            }

            if (int.TryParse(parts[1], out int endOctet) && endOctet is >= 0 and <= 255)
            {
                uint prefix = startIp & 0xFFFFFF00u;
                uint candidateEnd = prefix | (uint)endOctet;
                if (candidateEnd < startIp) (startIp, candidateEnd) = (candidateEnd, startIp);
                normalized = $"{UInt32ToIp(startIp)}-{UInt32ToIp(candidateEnd)}";
                return true;
            }

            return false;
        }

        if (TryParseIpv4(trimmed, out uint singleIp))
        {
            normalized = UInt32ToIp(singleIp);
            return true;
        }

        return false;
    }

    public static bool IsIpInCidr(string? ipText, string? cidrText)
    {
        if (!TryParseIpv4(ipText, out uint ipVal) || string.IsNullOrWhiteSpace(cidrText)) return false;

        string[] parts = cidrText.Trim().Split('/');
        if (parts.Length != 2) return false;
        if (!TryParseIpv4(parts[0], out uint netVal)) return false;
        if (!int.TryParse(parts[1].Trim(), out int prefix) || prefix < 8 || prefix > 32) return false;

        uint mask = uint.MaxValue << (32 - prefix);
        return (ipVal & mask) == (netVal & mask);
    }

    public static bool IsIpInStaticException(string? ipText, IReadOnlyList<string>? exceptionRanges)
    {
        if (exceptionRanges is null || exceptionRanges.Count == 0) return false;
        if (!TryParseIpv4(ipText, out uint ipVal)) return false;

        foreach (string rawRange in exceptionRanges)
        {
            if (string.IsNullOrWhiteSpace(rawRange)) continue;
            string range = rawRange.Trim();
            if (range.Contains('/'))
            {
                if (IsIpInCidr(ipText, range)) return true;
                continue;
            }

            if (range.Contains('-'))
            {
                string[] parts = range.Split('-', 2, StringSplitOptions.TrimEntries);
                if (!TryParseIpv4(parts[0], out uint start)) continue;
                uint end;
                if (TryParseIpv4(parts[1], out uint parsedEnd))
                {
                    end = parsedEnd;
                }
                else if (int.TryParse(parts[1], out int endOctet) && endOctet is >= 0 and <= 255)
                {
                    end = (start & 0xFFFFFF00u) | (uint)endOctet;
                }
                else
                {
                    continue;
                }
                if (end < start) (start, end) = (end, start);
                if (ipVal >= start && ipVal <= end) return true;
                continue;
            }

            if (TryParseIpv4(range, out uint single) && ipVal == single)
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsDeviceInStaticException(InventoryDevice device, IReadOnlyList<string>? exceptionRanges)
    {
        if (exceptionRanges is null || exceptionRanges.Count == 0) return false;
        foreach (string ip in device.AllAssignedIps)
        {
            if (IsIpInStaticException(ip, exceptionRanges)) return true;
        }
        return false;
    }

    public static bool IsDeviceEffectivelyStatic(InventoryDevice device, IReadOnlyList<string>? staticExceptionRanges = null)
    {
        string mode = NormalizeAssignmentMode(device.IpAssignmentMode);
        if (mode == ModeStatic) return true;
        if (mode == ModeDhcp) return false;
        return IsDeviceInStaticException(device, staticExceptionRanges);
    }

    public static bool IsDeviceInDhcpPool(InventoryDevice device, IReadOnlyList<string>? dhcpCidrs)
    {
        if (NormalizeAssignmentMode(device.IpAssignmentMode) == ModeDhcp) return true;
        if (dhcpCidrs is null || dhcpCidrs.Count == 0) return false;

        foreach (string cidr in dhcpCidrs)
        {
            if (string.IsNullOrWhiteSpace(cidr)) continue;
            if (!string.IsNullOrWhiteSpace(device.NetworkCidr) &&
                string.Equals(device.NetworkCidr.Trim(), cidr.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (string ip in device.AllAssignedIps)
            {
                if (IsIpInCidr(ip, cidr)) return true;
            }
        }
        return false;
    }

    public static bool HasMeaningfulProfile(InventoryDevice device) =>
        (!string.IsNullOrWhiteSpace(device.Hostname) && device.Hostname.Trim() != "—") ||
        !string.IsNullOrWhiteSpace(device.AssetTag) ||
        !string.IsNullOrWhiteSpace(device.Owner) ||
        !DepartmentService.IsSystemDefault(device.Department) ||
        !DeviceTypeService.IsUnclassified(device.DeviceType);

    public static bool IsResponding(InventoryDevice device, DateTime now, int staleHours = DefaultStaleHours) =>
        device.LastSeen != DateTime.MinValue &&
        (now - device.LastSeen).TotalHours <= staleHours &&
        !string.Equals(device.CurrentStatus, "Không phản hồi", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True khi bản ghi nằm trong dải DHCP (và không phải IP tĩnh / ngoại lệ tĩnh),
    /// chưa được đặt tên/gán hồ sơ thật, và hiện không còn hoạt động.
    /// </summary>
    public static bool IsStaleEmptyDhcpDevice(
        InventoryDevice device,
        IReadOnlyList<string>? dhcpCidrs,
        DateTime now,
        int staleHours = DefaultStaleHours,
        IReadOnlyList<string>? staticExceptionRanges = null)
    {
        if (IsDeviceEffectivelyStatic(device, staticExceptionRanges)) return false;
        if (!IsDeviceInDhcpPool(device, dhcpCidrs)) return false;
        if (HasMeaningfulProfile(device)) return false;

        return !IsResponding(device, now, staleHours);
    }

    /// <summary>
    /// Thiết bị đang phản hồi nhưng chưa có hồ sơ và chưa được ghim tĩnh -> cần IT xác minh.
    /// </summary>
    public static bool IsNeedsVerification(
        InventoryDevice device,
        IReadOnlyList<string>? dhcpCidrs,
        IReadOnlyList<string>? staticExceptionRanges,
        DateTime now,
        int staleHours = DefaultStaleHours)
    {
        if (HasMeaningfulProfile(device)) return false;
        if (IsDeviceEffectivelyStatic(device, staticExceptionRanges)) return false;
        if (!IsResponding(device, now, staleHours)) return false;
        _ = dhcpCidrs;
        return true;
    }

    /// <summary>
    /// Bản ghi ở dải tĩnh (hoặc chưa thuộc DHCP), chưa có hồ sơ và không phản hồi -> IP thừa / thẻ chết.
    /// </summary>
    public static bool IsDeadEmptyNonDhcp(
        InventoryDevice device,
        IReadOnlyList<string>? dhcpCidrs,
        IReadOnlyList<string>? staticExceptionRanges,
        DateTime now,
        int staleHours = DefaultStaleHours)
    {
        if (!device.IsIpAllocated && !device.IsManagedDevice) return false;
        if (HasMeaningfulProfile(device)) return false;
        if (IsResponding(device, now, staleHours)) return false;
        if (!IsDeviceEffectivelyStatic(device, staticExceptionRanges) && IsDeviceInDhcpPool(device, dhcpCidrs))
            return false;
        return true;
    }

    public static bool HasUnknownMacOrVendor(InventoryDevice device)
    {
        bool macUnknown = string.IsNullOrWhiteSpace(device.MacAddress) ||
                          device.MacAddress.Trim() == "—" ||
                          !MacAddressHelper.IsRealMac(device.MacAddress);
        bool vendorUnknown = string.IsNullOrWhiteSpace(device.Manufacturer) ||
                             device.Manufacturer.Trim() == "—" ||
                             device.Manufacturer.Contains("Unknown", StringComparison.OrdinalIgnoreCase) ||
                             device.Manufacturer.Contains("Không rõ", StringComparison.OrdinalIgnoreCase);
        return macUnknown || vendorUnknown;
    }

    /// <summary>
    /// Phát hiện cổng in/scan phổ biến (RAW 9100, LPD 515, IPP 631) từ kết quả quét TCP.
    /// </summary>
    public static bool HasPrinterOrScannerPorts(string? openTcpPorts)
    {
        if (string.IsNullOrWhiteSpace(openTcpPorts) ||
            string.Equals(openTcpPorts, "Not scanned", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] tokens = openTcpPorts.Split(new[] { ',', ';', ' ', '/', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string token in tokens)
        {
            string digits = token.Split(':')[0];
            if (int.TryParse(digits, out int port) && PrinterScannerPorts.Contains(port))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsPrinterCandidateInDhcp(
        InventoryDevice device,
        IReadOnlyList<string>? dhcpCidrs,
        IReadOnlyList<string>? staticExceptionRanges)
    {
        if (IsDeviceEffectivelyStatic(device, staticExceptionRanges)) return false;
        if (!IsDeviceInDhcpPool(device, dhcpCidrs)) return false;
        return HasPrinterOrScannerPorts(device.OpenTcpPorts);
    }

    private static bool TryParseIpv4(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim();
        // Yêu cầu đủ 4 octet (a.b.c.d) vì IPAddress.TryParse("250") trong .NET hiểu là 0.0.0.250.
        if (trimmed.Count(c => c == '.') != 3) return false;
        if (!IPAddress.TryParse(trimmed, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        value = IpToUInt32(ip);
        return true;
    }

    private static uint IpToUInt32(IPAddress ip)
    {
        byte[] bytes = ip.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static string UInt32ToIp(uint val) =>
        $"{(val >> 24) & 0xFF}.{(val >> 16) & 0xFF}.{(val >> 8) & 0xFF}.{val & 0xFF}";
}
