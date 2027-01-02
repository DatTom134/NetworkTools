using System;
using System.Globalization;
using System.Linq;

namespace NetworkTools.Services;

/// <summary>
/// Chuẩn hóa và kiểm tra địa chỉ MAC thật (loại trừ rỗng, "—", "Not scanned", 00:00:00:00:00:00, FF:FF:FF:FF:FF:FF và MAC multicast).
/// </summary>
public static class MacAddressHelper
{
    public static string Normalize(string? mac) =>
        (mac ?? string.Empty).Trim()
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();

    public static bool IsRealMac(string? mac)
    {
        string compact = Normalize(mac);
        if (compact.Length != 12 || compact.Any(ch => !Uri.IsHexDigit(ch)))
        {
            return false;
        }

        if (compact.All(ch => ch == '0') || compact.All(ch => ch == 'F'))
        {
            return false;
        }

        byte firstOctet = byte.Parse(compact[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (firstOctet & 1) == 0;
    }
}
