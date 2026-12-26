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

public enum WatchlistEventKind
{
    OfflineAlert,
    Recovered
}

public sealed record WatchlistAlertEvent(
    WatchlistEventKind Kind,
    Guid DeviceId,
    string IpAddress,
    string Hostname,
    string DeviceType,
    int ConsecutiveFailures,
    long? RttMs,
    DateTime Timestamp);

public sealed record WatchlistSummary(
    bool IsEnabled,
    int TotalWatchlisted,
    int OnlineCount,
    int OfflineCount,
    DateTime? LastCheckedAt);

public sealed class WatchlistDeviceState
{
    public Guid DeviceId { get; init; }
    public string IpAddress { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string DeviceType { get; set; } = string.Empty;
    public bool? IsOnline { get; set; }
    public int ConsecutiveFailures { get; set; }
    public bool AlertActive { get; set; }
    public long? LastRttMs { get; set; }
    public DateTime? LastCheckedAt { get; set; }
}

/// <summary>
/// Giám sát ngầm theo chu kỳ các thiết bị trọng yếu (IsWatchlisted = true) bằng ICMP Ping
/// với cơ chế đếm lỗi liên tiếp để tránh cảnh báo giả khi rớt gói thoáng qua.
/// </summary>
public sealed class WatchlistMonitorService : IDisposable
{
    private readonly DeviceInventoryService _inventoryService;
    private readonly ConcurrentDictionary<Guid, WatchlistDeviceState> _states = new();
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool _enabled = true;
    private int _intervalSeconds = 30;
    private int _failureThreshold = 2;
    private DateTime? _lastCycleAt;

    public event Action<WatchlistAlertEvent>? AlertRaised;
    public event Action<WatchlistSummary>? SummaryUpdated;

    public WatchlistMonitorService(DeviceInventoryService? inventoryService = null)
    {
        _inventoryService = inventoryService ?? new DeviceInventoryService();
    }

    public void Configure(bool enabled, int intervalSeconds, int failureThreshold)
    {
        _enabled = enabled;
        _intervalSeconds = Math.Clamp(intervalSeconds, 5, 3600);
        _failureThreshold = Math.Clamp(failureThreshold, 1, 10);

        if (_enabled)
        {
            Start();
        }
        else
        {
            Stop();
            SummaryUpdated?.Invoke(GetSummary());
        }
    }

    public void Start()
    {
        if (!_enabled || _loopTask is { IsCompleted: false })
        {
            return;
        }

        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        _loopTask = Task.Run(() => RunMonitorLoopAsync(token), token);
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch
        {
            // Ignore cancellation cleanup errors.
        }
        finally
        {
            _cts = null;
            _loopTask = null;
        }
    }

    public WatchlistSummary GetSummary()
    {
        List<WatchlistDeviceState> active = _states.Values.ToList();
        int online = active.Count(s => s.IsOnline == true);
        int offline = active.Count(s => s.AlertActive);
        return new WatchlistSummary(_enabled, active.Count, online, offline, _lastCycleAt);
    }

    public IReadOnlyList<WatchlistDeviceState> GetStatesSnapshot() =>
        _states.Values.OrderBy(s => s.AlertActive ? 0 : 1).ThenBy(s => s.Hostname, StringComparer.OrdinalIgnoreCase).ToList();

    public WatchlistAlertEvent? EvaluatePingResult(
        Guid deviceId,
        string ipAddress,
        string hostname,
        string deviceType,
        bool isAlive,
        long? rttMs,
        int? overrideThreshold = null)
    {
        int threshold = Math.Clamp(overrideThreshold ?? _failureThreshold, 1, 10);
        DateTime now = DateTime.Now;

        WatchlistDeviceState state = _states.AddOrUpdate(
            deviceId,
            _ => new WatchlistDeviceState
            {
                DeviceId = deviceId,
                IpAddress = ipAddress,
                Hostname = hostname,
                DeviceType = deviceType
            },
            (_, existing) =>
            {
                existing.IpAddress = ipAddress;
                existing.Hostname = hostname;
                existing.DeviceType = deviceType;
                return existing;
            });

        state.LastCheckedAt = now;

        if (isAlive)
        {
            bool wasAlertActive = state.AlertActive;
            state.IsOnline = true;
            state.ConsecutiveFailures = 0;
            state.AlertActive = false;
            state.LastRttMs = rttMs;

            if (wasAlertActive)
            {
                return new WatchlistAlertEvent(
                    WatchlistEventKind.Recovered,
                    deviceId,
                    ipAddress,
                    hostname,
                    deviceType,
                    0,
                    rttMs,
                    now);
            }

            return null;
        }

        state.IsOnline = false;
        state.LastRttMs = null;
        state.ConsecutiveFailures++;

        if (!state.AlertActive && state.ConsecutiveFailures >= threshold)
        {
            state.AlertActive = true;
            return new WatchlistAlertEvent(
                WatchlistEventKind.OfflineAlert,
                deviceId,
                ipAddress,
                hostname,
                deviceType,
                state.ConsecutiveFailures,
                null,
                now);
        }

        return null;
    }

    public async Task RunCycleOnceAsync(CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return;
        }

        List<InventoryDevice> allDevices = await Task.Run(() => _inventoryService.Load(), cancellationToken).ConfigureAwait(false);
        List<InventoryDevice> targets = allDevices
            .Where(d => d.IsWatchlisted && IPAddress.TryParse(d.IpAddress, out _))
            .ToList();

        var activeIds = new HashSet<Guid>(targets.Select(t => t.DeviceId));
        foreach (Guid existingId in _states.Keys.ToList())
        {
            if (!activeIds.Contains(existingId))
            {
                _states.TryRemove(existingId, out _);
            }
        }

        if (targets.Count == 0)
        {
            _lastCycleAt = DateTime.Now;
            SummaryUpdated?.Invoke(GetSummary());
            return;
        }

        using var gate = new SemaphoreSlim(8, 8);
        Task[] tasks = targets.Select(async dev =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                bool isAlive = false;
                long? rtt = null;
                try
                {
                    using var ping = new Ping();
                    PingReply reply = await ping.SendPingAsync(dev.IpAddress, 1000).WaitAsync(TimeSpan.FromMilliseconds(1300), cancellationToken).ConfigureAwait(false);
                    isAlive = reply.Status == IPStatus.Success;
                    if (isAlive)
                    {
                        rtt = reply.RoundtripTime;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    isAlive = false;
                }

                WatchlistAlertEvent? evt = EvaluatePingResult(
                    dev.DeviceId,
                    dev.IpAddress,
                    string.IsNullOrWhiteSpace(dev.Hostname) || dev.Hostname == "—" ? dev.IpAddress : dev.Hostname,
                    dev.DeviceType,
                    isAlive,
                    rtt);

                if (evt is not null)
                {
                    AlertRaised?.Invoke(evt);
                }
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        _lastCycleAt = DateTime.Now;
        SummaryUpdated?.Invoke(GetSummary());
    }

    private async Task RunMonitorLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
            await RunCycleOnceAsync(cancellationToken).ConfigureAwait(false);

            while (!cancellationToken.IsCancellationRequested)
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_intervalSeconds));
                if (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    await RunCycleOnceAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
