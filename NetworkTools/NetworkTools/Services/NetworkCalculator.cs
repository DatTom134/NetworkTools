using System;
using System.Net;
using System.Net.Sockets;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Thực hiện các phép tính mạng IPv4 độc lập với giao diện WPF.
/// </summary>
public class NetworkCalculator
{
    public const int MAX_CIDR = 32;
    public const int MIN_CIDR = 0;

    /// <summary>
    /// Tính các thông số Subnet từ địa chỉ IPv4 và độ dài CIDR.
    /// </summary>
    /// <param name="ipAddress">Địa chỉ IPv4, ví dụ 192.168.1.10.</param>
    /// <param name="cidr">Độ dài tiền tố mạng từ 0 đến 32.</param>
    /// <returns>Đối tượng chứa các thông số Subnet.</returns>
    /// <exception cref="ArgumentException">Địa chỉ đầu vào không phải IPv4 hợp lệ.</exception>
    /// <exception cref="ArgumentOutOfRangeException">CIDR nằm ngoài khoảng 0–32.</exception>
    public SubnetInfo CalculateSubnet(string ipAddress, int cidr)
    {
        // Cụm 1: Kiểm tra địa chỉ IPv4 và phạm vi CIDR.
        if (string.IsNullOrWhiteSpace(ipAddress) ||
            !IPAddress.TryParse(ipAddress.Trim(), out IPAddress? parsedIp) ||
            parsedIp.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("Địa chỉ IPv4 không hợp lệ.", nameof(ipAddress));
        }

        if (cidr < MIN_CIDR || cidr > MAX_CIDR)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cidr), "CIDR phải nằm trong khoảng từ 0 đến 32.");
        }

        // Cụm 2: Chuyển bốn octet IPv4 thành số nguyên 32-bit theo thứ tự mạng.
        byte[] bytes = parsedIp.GetAddressBytes();
        uint ipValue =
            ((uint)bytes[0] << 24) |
            ((uint)bytes[1] << 16) |
            ((uint)bytes[2] << 8) |
            bytes[3];

        // Cụm 3: Tính Subnet Mask và Wildcard bằng phép toán bitwise.
        // Xử lý riêng /0 để tránh dịch uint.MaxValue 32 bit.
        uint mask = cidr == MIN_CIDR
            ? 0u
            : uint.MaxValue << (MAX_CIDR - cidr);
        uint wildcard = ~mask;

        // Cụm 4: Tính địa chỉ Network và Broadcast.
        uint network = ipValue & mask;
        uint broadcast = network | wildcard;

        // Cụm 5: Tính tổng số địa chỉ và số địa chỉ host theo quy ước IPv4.
        ulong totalAddresses = 1UL << (MAX_CIDR - cidr);
        ulong usableHosts = cidr <= 30
            ? totalAddresses - 2
            : cidr == 31 ? 2UL : 1UL;

        // Cụm 6: Xác định Host Range; /31 và /32 có quy tắc riêng.
        string firstHost;
        string lastHost;

        if (cidr <= 30)
        {
            firstHost = ConvertUintToIp(network + 1);
            lastHost = ConvertUintToIp(broadcast - 1);
        }
        else if (cidr == 31)
        {
            // Theo RFC 3021, cả hai địa chỉ /31 đều có thể dùng trên liên kết point-to-point.
            firstHost = ConvertUintToIp(network);
            lastHost = ConvertUintToIp(broadcast);
        }
        else
        {
            // /32 biểu diễn một địa chỉ duy nhất.
            firstHost = ConvertUintToIp(network);
            lastHost = ConvertUintToIp(network);
        }

        // Cụm 7: Trả dữ liệu đã tính về cho tầng giao diện.
        return new SubnetInfo
        {
            IpAddress = ConvertUintToIp(ipValue),
            Cidr = cidr,
            SubnetMask = ConvertUintToIp(mask),
            WildcardMask = ConvertUintToIp(wildcard),
            NetworkAddress = ConvertUintToIp(network),
            BroadcastAddress = ConvertUintToIp(broadcast),
            FirstHost = firstHost,
            LastHost = lastHost,
            TotalAddresses = totalAddresses,
            UsableHosts = usableHosts
        };
    }

    /// <summary>
    /// Chuyển số nguyên IPv4 32-bit thành chuỗi địa chỉ IPv4.
    /// </summary>
    /// <param name="ipValue">Giá trị IPv4 dạng uint.</param>
    /// <returns>Địa chỉ IPv4 dạng chuỗi.</returns>
    public string ConvertUintToIp(uint ipValue)
    {
        // Cụm 1: Tách các octet theo thứ tự mạng.
        byte[] bytes =
        {
            (byte)(ipValue >> 24),
            (byte)(ipValue >> 16),
            (byte)(ipValue >> 8),
            (byte)ipValue
        };

        // Cụm 2: Tạo chuỗi IPv4 từ bốn octet.
        return new IPAddress(bytes).ToString();
    }
}
