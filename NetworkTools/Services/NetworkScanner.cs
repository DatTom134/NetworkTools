using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Data.SqlTypes;
using NetworkTools.Models;
using System.Linq.Expressions;

namespace NetworkTools.Services;

/// <summary>
/// Thực hiện kiểm tra kết nối IPv4 bằng ICMP Ping.
/// </summary>
public class NetworkScanner
{
    // Cụm 1: Khai báo timeout Ping mặc định là 1000ms
    public const int DEFAULT_TIMEOUT_MS = 1000;
    // Giới hạn cấu hình để bảo vệ tài nguyên ứng dụng
    public const int MAX_TIMEOUT_MS = 60000;
    public const int MAX_CONCURRENT_PINGS = 256;

    // Khai báo giới hạn cho thuận toán IPv4 và phạm vi quét
    private const int IPV4_BIT_LENGTH = 32;
    private const int MIN_CIDR = 0;
    private const int MAX_CIDR = 32;

    // Giới hạn quy mô để tránh vô tình tạo danh sách quét quá lớn.
    private const ulong MAX_SCAN_HOSTS = 65536;

    public async Task<PingReply> PingHostAsync(
        string ipAddress,
        int timeoutMs = DEFAULT_TIMEOUT_MS,
        CancellationToken cancellationToken = default)
    {
        // Cụm 2: kiểm tra địa chỉ đầu vào có phải IPv4 hợp lệ hay không
        if (string.IsNullOrWhiteSpace(ipAddress) ||
            !IPAddress.TryParse(ipAddress.Trim(), out IPAddress? parsedAddress) ||
            parsedAddress is null ||
            parsedAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException(
                "Địa chỉ IPv4 không hợp lệ", nameof(ipAddress)
            );
        }

        // Cụm 3: Kiểm tra timeout phải lớn hơn 0
        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutMs),
                "Timeout phải lớn hơn 0ms."
            );
        }

        // Cụm 4: Tạo đối tượng và gửi gói ICMP thực tế
        using var ping = new Ping();

        PingReply reply = await ping
            .SendPingAsync(
                parsedAddress,
                TimeSpan.FromMilliseconds(timeoutMs),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // Cụm 5: Trả phản hồi về tầng gọi Service
        return reply;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="cidrInput"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="ArgumentOutOfRangeException"></exception>
    public IReadOnlyList<IPAddress> GetTargetAddress(string cidrInput)
    {
        // - kiểm tra định dạng IPv4/CIDR
        if (string.IsNullOrWhiteSpace(cidrInput))
        {
            throw new ArgumentException("Dải mạng không được để trống", nameof(cidrInput));
        }

        string[] cidrParts = cidrInput.Trim().Split('/');

        if (cidrParts.Length != 2 ||
            !IPAddress.TryParse(
                cidrParts[0].Trim(), out IPAddress? parsedAddress) ||
            parsedAddress is null ||
            parsedAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException(
                "Dải mạng không hợp lệ. Ví dụ: 192.168.110.0/24",
                nameof(cidrInput)
            );
        }

        // - Kiểm tra độ dài tiền tố CIDR từ 0 đến 32
        if (!int.TryParse(cidrParts[1].Trim(), out int cidr) ||
            cidr < MIN_CIDR || cidr > MAX_CIDR)
        {
            throw new ArgumentOutOfRangeException(
                "CIDR phải là số nguyên từ 0 đến 32",
                nameof(cidrInput)
            );
        }

        // - Chuyển địa chỉ đầu vào sang số nguyên 32-bit
        uint ipValue = ConvertIpToUInt32(parsedAddress);

        // - Tính Subnet Mask, Network và Broadcast
        uint subnetmask = cidr == MIN_CIDR
            ? 0u
            : uint.MaxValue << (IPV4_BIT_LENGTH - cidr);

        uint networkAddress = ipValue & subnetmask;
        uint broadcastAddress = networkAddress | ~subnetmask;

        // - Xác định số địa chỉ sẽ đưa vào danh sách
        ulong totalAddress = 1UL << (IPV4_BIT_LENGTH - cidr);

        // - Xác định địa chỉ bắt đầu của dải cần quét
        uint firstAddress = cidr <= 30
            ? networkAddress + 1
            : networkAddress;

        // - Xác định địa chỉ bắt đầu của dải cần quét
        uint lastAddress = cidr <= 30
            ? broadcastAddress - 1
            : broadcastAddress;

        ulong hostCount = (ulong)lastAddress - firstAddress + 1;

        // - chặn dải quá lớn trước khi cấp phát bộ nhớ
        if (hostCount > MAX_SCAN_HOSTS)
        {
            throw new ArgumentException(
                $"Dải mạng có {hostCount:N0} địa chỉ cần quét, " +
                $"vượt giới hạn {MAX_SCAN_HOSTS:N0} địa chỉ/lần.",
                nameof(cidrInput)
            );
        }

        // - Sinh danh sách địa chỉ IPv4 thực tế.
        var targetAddress = new List<IPAddress>((int)hostCount);

        for (ulong index = 0; index < hostCount; index++)
        {
            uint currentAddress = (uint)((ulong)firstAddress + index);

            targetAddress.Add(ConvertUInt32ToIp(currentAddress));
        }

        return targetAddress;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="ipAddress"></param>
    /// <returns></returns>
    private static uint ConvertIpToUInt32(IPAddress ipAddress)
    {
        // - Lấy bốn octet theo thứ tự mạng
        byte[] bytes = ipAddress.GetAddressBytes();

        // - Ghép bốn octet thành một giá trị unit
        return ((uint)bytes[0] << 24) |
               ((uint)bytes[1] << 16) |
               ((uint)bytes[2] << 8) |
               bytes[3];
    }

    private static IPAddress ConvertUInt32ToIp(uint ipValue)
    {
        // - Tách giá trị uint thành bốn octet
        byte[] bytes =
        {
            (byte)(ipValue >> 24),
            (byte)(ipValue >> 16),
            (byte)(ipValue >> 8),
            (byte)ipValue
        };

        // - Tạo đối tượng địa chỉ IPv4 từ bốn byte
        return new IPAddress(bytes);
    }

    /// <summary>
    /// Quét các địa chỉ IPv4 trong dải CIDR bằng ICMP Ping bất đồng bộ.
    /// </summary>
    /// <param name="cidrInput">Dải mạng IPv4/CIDR cần quét.</param>
    /// <param name="timeoutMs">Timeout cho mỗi lần Ping.</param>
    /// <param name="maxConcurrency">Số Ping tối đa chạy đồng thời.</param>
    /// <param name="cancellationToken">Token yêu cầu hủy quá trình quét.</param>
    /// <param name="progress">Nơi nhận kết quả và cập nhật tiến trình.</param>
    /// <returns>Danh sách kết quả sau khi quét hoàn tất.</returns>
    public async Task<IReadOnlyList<HostScanResult>> ScanNetworkAsync(
        string cidrInput,
        int timeoutMs,
        int maxConcurrency,
        CancellationToken cancellationToken,
        IProgress<ScanProgressInfo>? progress = null)
    {
        // - Kiểm tra cấu hình quét trước khi bắt đầu.
        if (timeoutMs < 1 || timeoutMs > MAX_TIMEOUT_MS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutMs),
                $"Timeout phải từ 1 đến {MAX_TIMEOUT_MS} ms."
            );
        }

        if (maxConcurrency < 1 ||
            maxConcurrency > MAX_CONCURRENT_PINGS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConcurrency),
                $"Số tác vụ đồng thời từ 1 đến {MAX_CONCURRENT_PINGS}."
            );
        }

        cancellationToken.ThrowIfCancellationRequested();

        // - Tạo danh sách mục tiêu từ CIDR bằng hàm đã viết.
        IReadOnlyList<IPAddress> targetAddresses = GetTargetAddress(cidrInput);

        if (targetAddresses.Count == 0)
        {
            return Array.Empty<HostScanResult>();
        }

        // - Chuẩn bị nơi lưu kết quả và giới hạn số Ping đồng thời.
        var scanResults = new HostScanResult[targetAddresses.Count];

        using var semaphore = new SemaphoreSlim(maxConcurrency, maxConcurrency);

        int completedCount = 0;

        // - Xử lý một địa chỉ; mỗi tác vụ phải xin quyền từ Semaphore.
        async Task ScanSingleAddressAsync(int index)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await semaphore.WaitAsync(cancellationToken);

            try
            {
                HostScanResult scanResult;

                // - Ping thật và chuyển phản hồi thành Model.
                try
                {
                    PingReply reply = await PingHostAsync(
                        targetAddresses[index].ToString(),
                        timeoutMs,
                        cancellationToken
                    );

                    bool isAlive = reply.Status == IPStatus.Success;

                    scanResult = new HostScanResult
                    {
                        IpAddress = targetAddresses[index].ToString(),
                        IsAlive = isAlive,
                        Status = reply.Status switch
                        {
                            IPStatus.Success => "Online",
                            IPStatus.TimedOut => "Timed out",
                            _ => "No reply"
                        },
                        RoundtripTimeMs = isAlive
                            ? reply.RoundtripTime
                            : null,
                        Details = reply.Status.ToString()
                    };
                }
                catch (OperationCanceledException)
                {
                    // Hủy quét không được ghi nhầm thành thiết bị ngoại tuyến
                    throw;
                }
                catch (Exception ex)
                {
                    // Một lỗi riêng lẻ không làm dừng cả dải mạng.
                    scanResult = new HostScanResult
                    {
                        IpAddress = targetAddresses[index].ToString(),
                        IsAlive = false,
                        Status = "Error",
                        RoundtripTimeMs = null,
                        Details = ex.Message
                    };
                }

                // - Lưu kết quả và báo tiến trình cho giao diện.
                scanResults[index] = scanResult;

                int currentCompleted = Interlocked.Increment(ref completedCount);

                progress?.Report(new ScanProgressInfo
                {
                    CompletedCount = currentCompleted,
                    TotalCount = targetAddresses.Count,
                    Result = scanResult
                });
            }
            finally
            {
                // - Trả quyền Semaphore ngay cả khi có lỗi hoặc hủy.
                semaphore.Release();
            }
        }

        // - Khởi chạy các tác vụ và chờ hoàn thành toàn bộ dải.
        Task[] scanTasks = new Task[targetAddresses.Count];

        for (int index = 0; index < targetAddresses.Count; index++)
        {
            int targetIndex = index;
            scanTasks[index] = ScanSingleAddressAsync(targetIndex);
        }

        await Task.WhenAll(scanTasks);

        // - Trả danh sách kết quả theo thứ tự địa chỉ danh mục
        return scanResults;
    }
}