using System.Net;
using System.Net.Sockets;

namespace NetworkTools.Models;

public static class Ipv4AddressSortKey
{
    public static ulong Invalid => 1UL << 32;

    public static ulong Calculate(string? ipAddress)
    {
        if (!IPAddress.TryParse(ipAddress, out IPAddress? parsedAddress) ||
            parsedAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            return Invalid;
        }

        byte[] bytes = parsedAddress.GetAddressBytes();
        return ((ulong)bytes[0] << 24) |
               ((ulong)bytes[1] << 16) |
               ((ulong)bytes[2] << 8) |
               bytes[3];
    }
}
