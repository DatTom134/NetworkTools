using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Ping lại một nhóm IP do người dùng chọn. Chỉ kiểm tra các địa chỉ được truyền vào,
/// không mở rộng thành quét toàn bộ CIDR.
/// </summary>
public sealed class SelectedIpPingService
{
    public const int MAX_SELECTED_IPS = 4096;
    public const int MAX_CONCURRENCY = 64;

    // Một giới hạn process-wide để các trang khác nhau không khởi chạy quá nhiều Ping đồng thời.
    private static readonly SemaphoreSlim GlobalPingSlots = new(MAX_CONCURRENCY, MAX_CONCURRENCY);
    private readonly NetworkScanner _networkScanner = new();

    /// <summary>
    /// Ping độc lập từng địa chỉ IP trong nhóm, giới hạn concurrency và trả cả kết quả đã hoàn thành nếu bị hủy.
    /// </summary>
    public async Task<IReadOnlyList<HostScanResult>> PingSelectedAsync(
        IEnumerable<string> ipAddresses,
        int timeoutMs,
        int maxConcurrency,
        CancellationToken cancellationToken,
        IProgress<ScanProgressInfo>? progress = null)
    {
        if (timeoutMs is < 1 or > NetworkScanner.MAX_TIMEOUT_MS)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), $"Timeout phải từ 1 đến {NetworkScanner.MAX_TIMEOUT_MS} ms.");
        }

        if (maxConcurrency is < 1 or > MAX_CONCURRENCY)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrency), $"Số Ping đồng thời phải từ 1 đến {MAX_CONCURRENCY}.");
        }

        string[] targets = ipAddresses
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value =>
            {
                if (!IPAddress.TryParse(value.Trim(), out IPAddress? parsed) ||
                    parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                {
                    throw new ArgumentException($"Địa chỉ '{value}' không phải IPv4 hợp lệ.", nameof(ipAddresses));
                }

                return parsed.ToString();
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (targets.Length == 0)
        {
            throw new ArgumentException("Chưa có địa chỉ IP nào được chọn.", nameof(ipAddresses));
        }

        if (targets.Length > MAX_SELECTED_IPS)
        {
            throw new ArgumentException($"Một nhóm tối đa {MAX_SELECTED_IPS:N0} địa chỉ IP.", nameof(ipAddresses));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var completedResults = new ConcurrentDictionary<string, HostScanResult>(StringComparer.OrdinalIgnoreCase);
        int nextIndex = -1;
        int completedCount = 0;

        async Task WorkerAsync()
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                int index = Interlocked.Increment(ref nextIndex);
                if (index >= targets.Length)
                {
                    return;
                }

                string target = targets[index];
                HostScanResult result;
                bool slotAcquired = false;
                try
                {
                    await GlobalPingSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
                    slotAcquired = true;
                    PingReply reply = await _networkScanner.PingHostAsync(target, timeoutMs, cancellationToken)
                        .ConfigureAwait(false);

                    bool isAlive = reply.Status == IPStatus.Success;
                    result = new HostScanResult
                    {
                        IpAddress = target,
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
                    return;
                }
                catch (Exception ex)
                {
                    result = new HostScanResult
                    {
                        IpAddress = target,
                        IsAlive = false,
                        Status = "Error",
                        Details = ex.Message
                    };
                }
                finally
                {
                    if (slotAcquired) GlobalPingSlots.Release();
                }

                completedResults[target] = result;
                int completed = Interlocked.Increment(ref completedCount);
                progress?.Report(new ScanProgressInfo
                {
                    CompletedCount = completed,
                    TotalCount = targets.Length,
                    Result = result
                });
            }
        }

        int workerCount = Math.Min(maxConcurrency, targets.Length);
        Task[] workers = Enumerable.Range(0, workerCount).Select(_ => WorkerAsync()).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);

        return targets
            .Where(completedResults.ContainsKey)
            .Select(address => completedResults[address])
            .ToArray();
    }
}
