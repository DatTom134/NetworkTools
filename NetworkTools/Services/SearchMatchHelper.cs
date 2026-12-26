using System;

namespace NetworkTools.Services;

public static class SearchMatchHelper
{
    /// <summary>
    /// So khớp địa chỉ MAC không phân biệt hoa/thường và hỗ trợ cả dấu ':' lẫn '-'.
    /// </summary>
    public static bool MatchesMac(string? macAddress, string query)
    {
        if (string.IsNullOrWhiteSpace(macAddress) || string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        if (macAddress.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string normMac = macAddress.Replace('-', ':');
        string normQuery = query.Replace('-', ':');
        return normMac.Contains(normQuery, StringComparison.OrdinalIgnoreCase);
    }
}
