using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Thực hiện kiểm tra kết nối IPv4 bằng ICMP Ping.
/// </summary>
public class NetworkScanner
{
    public const int DEFAULT_TIMEOUT_MS = 1000;
    public const int MAX_TIMEOUT_MS = 60000;
    public const int MAX_CONCURRENT_PINGS = 256;

    private const int IPV4_BIT_LENGTH = 32;
    private const int MIN_CIDR = 0;
    private const int MAX_CIDR = 32;
    private const ulong MAX_SCAN_HOSTS = 65536;

    /// <summary>
    /// Gửi một gói ICMP Ping đến một địa chỉ IPv4.
    /// </summary>
    public async Task<PingReply> PingHostAsync(
        string ipAddress,
        int timeoutMs = DEFAULT_TIMEOUT_MS,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ipAddress) ||
            !IPAddress.TryParse(ipAddress.Trim(), out IPAddress? parsedAddress) ||
            parsedAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("Địa chỉ IPv4 không hợp lệ.", nameof(ipAddress));
        }

        if (timeoutMs < 1 || timeoutMs > MAX_TIMEOUT_MS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutMs),
                $"Timeout phải từ 1 đến {MAX_TIMEOUT_MS} ms.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var ping = new Ping();
        return await ping.SendPingAsync(
                parsedAddress,
                TimeSpan.FromMilliseconds(timeoutMs),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Phân tích CIDR IPv4 và tạo danh sách địa chỉ host cần quét.
    /// </summary>
    /// <param name="cidrInput">Dải IPv4/CIDR, ví dụ 192.168.110.0/24.</param>
    /// <returns>Danh sách địa chỉ theo thứ tự IPv4 tăng dần.</returns>
    public IReadOnlyList<IPAddress> GetTargetAddress(string cidrInput)
    {
        if (string.IsNullOrWhiteSpace(cidrInput))
        {
            throw new ArgumentException("Dải mạng không được để trống.", nameof(cidrInput));
        }

        string[] cidrParts = cidrInput.Trim().Split('/');
        if (cidrParts.Length != 2 ||
            !IPAddress.TryParse(cidrParts[0].Trim(), out IPAddress? parsedAddress) ||
            parsedAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException(
                "Dải mạng không hợp lệ. Ví dụ: 192.168.110.0/24.",
                nameof(cidrInput));
        }

        if (!int.TryParse(cidrParts[1].Trim(), out int cidr) ||
            cidr < MIN_CIDR || cidr > MAX_CIDR)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cidrInput),
                cidrParts[1],
                "CIDR phải là số nguyên từ 0 đến 32.");
        }

        uint ipValue = ConvertIpToUInt32(parsedAddress);
        uint subnetMask = cidr == MIN_CIDR
            ? 0u
            : uint.MaxValue << (IPV4_BIT_LENGTH - cidr);

        uint networkAddress = ipValue & subnetMask;
        uint broadcastAddress = networkAddress | ~subnetMask;

        // Với /0–/30 bỏ network/broadcast; /31 và /32 giữ quy tắc riêng.
        uint firstAddress = cidr <= 30 ? networkAddress + 1 : networkAddress;
        uint lastAddress = cidr <= 30 ? broadcastAddress - 1 : broadcastAddress;
        ulong hostCount = (ulong)lastAddress - firstAddress + 1;

        if (hostCount > MAX_SCAN_HOSTS)
        {
            throw new ArgumentException(
                $"Dải mạng có {hostCount:N0} địa chỉ cần quét, vượt giới hạn {MAX_SCAN_HOSTS:N0} địa chỉ/lần.",
                nameof(cidrInput));
        }

        var targetAddresses = new List<IPAddress>((int)hostCount);
        for (ulong index = 0; index < hostCount; index++)
        {
            uint currentAddress = (uint)((ulong)firstAddress + index);
            targetAddresses.Add(ConvertUInt32ToIp(currentAddress));
        }

        return targetAddresses;
    }

    /// <summary>
    /// Quét địa chỉ IPv4 bằng một nhóm worker có giới hạn; không tạo một Task cho từng host.
    /// </summary>
    /// <param name="cidrInput">Dải mạng IPv4/CIDR cần quét.</param>
    /// <param name="timeoutMs">Timeout cho từng Ping, từ 1 đến 60000 ms.</param>
    /// <param name="maxConcurrency">Số Ping đồng thời, từ 1 đến 256.</param>
    /// <param name="cancellationToken">Token hủy lượt quét.</param>
    /// <param name="progress">Callback nhận kết quả và tiến độ từng host hoàn thành.</param>
    /// <returns>Kết quả đầy đủ theo thứ tự IPv4 khi hoàn tất.</returns>
    /// <exception cref="OperationCanceledException">Lượt quét bị hủy.</exception>
    public async Task<IReadOnlyList<HostScanResult>> ScanNetworkAsync(
        string cidrInput,
        int timeoutMs,
        int maxConcurrency,
        CancellationToken cancellationToken,
        IProgress<ScanProgressInfo>? progress = null)
    {
        if (timeoutMs < 1 || timeoutMs > MAX_TIMEOUT_MS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeoutMs),
                $"Timeout phải từ 1 đến {MAX_TIMEOUT_MS} ms.");
        }

        if (maxConcurrency < 1 || maxConcurrency > MAX_CONCURRENT_PINGS)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConcurrency),
                $"Số tác vụ đồng thời phải từ 1 đến {MAX_CONCURRENT_PINGS}.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<IPAddress> targetAddresses = GetTargetAddress(cidrInput);
        if (targetAddresses.Count == 0)
        {
            return Array.Empty<HostScanResult>();
        }

        var scanResults = new HostScanResult[targetAddresses.Count];
        int nextIndex = -1;
        int completedCount = 0;

        async Task ScanWorkerAsync()
        {
            while (true)
            {
                int index = Interlocked.Increment(ref nextIndex);
                if (index >= targetAddresses.Count)
                {
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                string targetIp = targetAddresses[index].ToString();
                HostScanResult scanResult;

                try
                {
                    PingReply reply = await PingHostAsync(
                            targetIp,
                            timeoutMs,
                            cancellationToken)
                        .ConfigureAwait(false);

                    bool isAlive = reply.Status == IPStatus.Success;
                    scanResult = new HostScanResult
                    {
                        IpAddress = targetIp,
                        IsAlive = isAlive,
                        Status = reply.Status switch
                        {
                            IPStatus.Success => "Online",
                            IPStatus.TimedOut => "Timed out",
                            _ => "No reply"
                        },
                        RoundtripTimeMs = isAlive ? reply.RoundtripTime : null,
                        Details = reply.Status.ToString()
                    };
                }
                catch (OperationCanceledException)
                {
                    // Hủy không được ghi nhầm thành trạng thái offline hoặc Error.
                    throw;
                }
                catch (Exception ex)
                {
                    // Một lỗi riêng lẻ được ghi nhận nhưng không làm dừng cả lượt quét.
                    scanResult = new HostScanResult
                    {
                        IpAddress = targetIp,
                        IsAlive = false,
                        Status = "Error",
                        RoundtripTimeMs = null,
                        Details = ex.Message
                    };
                }

                scanResults[index] = scanResult;
                int currentCompleted = Interlocked.Increment(ref completedCount);
                progress?.Report(new ScanProgressInfo
                {
                    CompletedCount = currentCompleted,
                    TotalCount = targetAddresses.Count,
                    Result = scanResult
                });
            }
        }

        // Số worker không vượt concurrency hoặc số địa chỉ; bộ nhớ không tăng theo số host ở Task.
        int workerCount = Math.Min(maxConcurrency, targetAddresses.Count);
        var workers = new Task[workerCount];
        for (int index = 0; index < workerCount; index++)
        {
            workers[index] = ScanWorkerAsync();
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return scanResults;
    }

    private static uint ConvertIpToUInt32(IPAddress ipAddress)
    {
        byte[] bytes = ipAddress.GetAddressBytes();
        return ((uint)bytes[0] << 24) |
               ((uint)bytes[1] << 16) |
               ((uint)bytes[2] << 8) |
               bytes[3];
    }

    private static IPAddress ConvertUInt32ToIp(uint ipValue)
    {
        byte[] bytes =
        {
            (byte)(ipValue >> 24),
            (byte)(ipValue >> 16),
            (byte)(ipValue >> 8),
            (byte)ipValue
        };

        return new IPAddress(bytes);
    }
}
