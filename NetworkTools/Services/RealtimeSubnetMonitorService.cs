using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NetworkTools.Models;

namespace NetworkTools.Services;

public enum RealtimeScope
{
    AllIpsInSubnets,
    WatchlistOnly
}

public enum RealtimeTargetKind
{
    ManagedDevice,
    Unassigned,
    DirectLocal,
    InStorage,
    AvailableIp
}

public sealed record RealtimeTarget(
    string IpAddress,
    string NetworkCidr,
    string Hostname,
    string DeviceType,
    string Department,
    bool IsWatchlisted,
    Guid? DeviceId,
    bool IsManagedDevice,
    RealtimeTargetKind TargetKind = RealtimeTargetKind.ManagedDevice);

public sealed record RealtimeTargetSnapshot(
    string IpAddress,
    string NetworkCidr,
    string Hostname,
    string DeviceType,
    string Department,
    bool IsWatchlisted,
    Guid? DeviceId,
    bool IsManagedDevice,
    bool? IsOnline,
    long? LastRttMs,
    long? AvgRttMs,
    double PacketLossPercent,
    double JitterMs,
    int FlapCount,
    int ConsecutiveFailures,
    string HealthStatus,
    DateTime? LastCheckedAt,
    IReadOnlyList<PingSample> RecentSamples,
    RealtimeTargetKind TargetKind = RealtimeTargetKind.ManagedDevice);

public sealed record RealtimeBatchUpdate(
    long SessionVersion,
    IReadOnlyList<RealtimeTargetSnapshot> Snapshots,
    int CycleCompletedCount,
    int TotalTargetCount,
    DateTime UpdatedAt);

public sealed record RealtimeTargetBuildResult(
    IReadOnlyList<RealtimeTarget> Targets,
    int TotalMatchingCount,
    bool IsTruncated);

/// <summary>
/// Dịch vụ quan sát Real-time theo dải mạng cho trang Dashboard.
/// Thiết kế khắc phục các điểm nghẽn:
/// - Giới hạn đồng thời (SemaphoreSlim) và trần mục tiêu (MaxTargets = 512) để tránh bão ICMP.
/// - SessionVersion đơn điệu + CancellationTokenSource để triệt tiêu race condition khi đổi dải/phạm vi.
/// - Chu kỳ tuần tự (không chồng lấn) + BatchUpdated gom nhịp cập nhật (~300ms) để chống giật UI.
/// - Hỗ trợ Pause/Resume sạch sẽ khi người dùng rời trang Dashboard.
/// </summary>
public sealed class RealtimeSubnetMonitorService : IDisposable
{
    public const int MaxSamples = 12;
    public const int MaxTargets = 512;
    public const int DefaultConcurrency = 16;
    public const int DefaultTimeoutMs = 900;
    public const int MinIntervalSeconds = 2;
    public const int MaxIntervalSeconds = 120;
    private const int BatchThrottleMs = 280;

    private sealed class TargetState
    {
        public object SyncRoot { get; } = new();
        public Queue<PingSample> Samples { get; } = new(MaxSamples + 1);
        public required RealtimeTarget Target { get; set; }
        public bool? IsOnline { get; set; }
        public long? LastRttMs { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DateTime? LastCheckedAt { get; set; }
        public bool IsDirty { get; set; } = true;

        public void RecordSample(bool isAlive, long? rttMs, DateTime timestamp)
        {
            lock (SyncRoot)
            {
                Samples.Enqueue(new PingSample(isAlive, rttMs, timestamp));
                while (Samples.Count > MaxSamples)
                {
                    Samples.Dequeue();
                }

                IsOnline = isAlive;
                LastRttMs = isAlive ? rttMs : null;
                ConsecutiveFailures = isAlive ? 0 : ConsecutiveFailures + 1;
                LastCheckedAt = timestamp;
                IsDirty = true;
            }
        }

        public RealtimeTargetSnapshot ToSnapshot()
        {
            PingSample[] copy;
            bool? isOnline;
            long? lastRtt;
            int failures;
            DateTime? lastChecked;

            lock (SyncRoot)
            {
                copy = Samples.ToArray();
                isOnline = IsOnline;
                lastRtt = LastRttMs;
                failures = ConsecutiveFailures;
                lastChecked = LastCheckedAt;
                IsDirty = false;
            }

            int total = copy.Length;
            int lost = copy.Count(s => !s.IsAlive);
            double lossPct = total > 0 ? Math.Round(lost * 100.0 / total, 1) : 0;

            long[] rtts = copy.Where(s => s.IsAlive && s.RttMs.HasValue).Select(s => s.RttMs!.Value).ToArray();
            long? avgRtt = rtts.Length > 0 ? (long)Math.Round(rtts.Average()) : null;

            double jitter = 0;
            if (rtts.Length >= 2)
            {
                double diffSum = 0;
                for (int i = 1; i < rtts.Length; i++)
                {
                    diffSum += Math.Abs(rtts[i] - rtts[i - 1]);
                }
                jitter = Math.Round(diffSum / (rtts.Length - 1), 1);
            }

            int flapCount = 0;
            for (int i = 1; i < copy.Length; i++)
            {
                if (copy[i].IsAlive != copy[i - 1].IsAlive)
                {
                    flapCount++;
                }
            }

            // Guardrail: tách riêng ngữ nghĩa cho IP rảnh (AvailableIp) để tránh báo động giả khi Offline,
            // và chỉ cảnh báo mạnh khi IP rảnh bỗng nhiên có phản hồi Ping (nghi cắm lậu IP tĩnh).
            string healthStatus;
            if (Target.TargetKind == RealtimeTargetKind.AvailableIp)
            {
                if (total == 0)
                {
                    healthStatus = "Rảnh · Chờ ping";
                }
                else if (isOnline == true)
                {
                    healthStatus = "IP rảnh đang có máy!";
                }
                else
                {
                    healthStatus = "Rảnh (Tốt)";
                }
            }
            else if (Target.TargetKind == RealtimeTargetKind.DirectLocal)
            {
                if (total == 0)
                {
                    healthStatus = "USB · Chờ ping";
                }
                else if (isOnline == true)
                {
                    healthStatus = "USB đang Online LAN!";
                }
                else
                {
                    healthStatus = "USB / Local (Tốt)";
                }
            }
            else if (Target.TargetKind == RealtimeTargetKind.InStorage)
            {
                if (total == 0)
                {
                    healthStatus = "Lưu kho · Chờ ping";
                }
                else if (isOnline == true)
                {
                    healthStatus = "Lưu kho đang bật!";
                }
                else
                {
                    healthStatus = "Lưu kho (Tốt)";
                }
            }
            else if (total == 0)
            {
                healthStatus = "Chờ ping";
            }
            else if (failures >= 2)
            {
                healthStatus = "Mất kết nối";
            }
            else if (total < 4)
            {
                healthStatus = isOnline == true ? "Ổn định (mới)" : "Đang kiểm tra";
            }
            else if (flapCount >= 2)
            {
                healthStatus = "Chập chờn";
            }
            else if (lossPct >= 20 || jitter >= 35 || (avgRtt.HasValue && avgRtt.Value >= 100))
            {
                healthStatus = "Suy hao";
            }
            else if (isOnline == false)
            {
                healthStatus = "Đang kiểm tra";
            }
            else
            {
                healthStatus = "Ổn định";
            }

            return new RealtimeTargetSnapshot(
                Target.IpAddress,
                Target.NetworkCidr,
                Target.Hostname,
                Target.DeviceType,
                Target.Department,
                Target.IsWatchlisted,
                Target.DeviceId,
                Target.IsManagedDevice,
                isOnline,
                lastRtt,
                avgRtt,
                lossPct,
                jitter,
                flapCount,
                failures,
                healthStatus,
                lastChecked,
                copy,
                Target.TargetKind);
        }
    }

    private readonly object _lifecycleLock = new();
    private readonly ConcurrentDictionary<string, TargetState> _states = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private long _sessionVersion;
    private bool _isPaused;
    private int _intervalSeconds = 5;
    private int _timeoutMs = DefaultTimeoutMs;
    private int _maxConcurrency = DefaultConcurrency;
    private IReadOnlyList<RealtimeTarget> _currentTargets = Array.Empty<RealtimeTarget>();
    private long _lastBatchEmitTick;

    public long SessionVersion => Interlocked.Read(ref _sessionVersion);
    public bool IsRunning => _loopTask is { IsCompleted: false } && !_isPaused;
    public bool IsPaused => _isPaused;

    public event Action<RealtimeBatchUpdate>? BatchUpdated;
    public event Action<long, int, int>? CycleProgressChanged;

    /// <summary>
    /// Lọc và chuẩn hóa danh sách IP cần quan sát real-time từ danh mục thiết bị và dải mạng đã chọn.
    /// </summary>
    public static RealtimeTargetBuildResult BuildTargets(
        IReadOnlyList<InventoryDevice> allDevices,
        ISet<string> selectedCidrs,
        RealtimeScope scope,
        int maxTargets = MaxTargets)
    {
        if (selectedCidrs.Count == 0)
        {
            return new RealtimeTargetBuildResult(Array.Empty<RealtimeTarget>(), 0, false);
        }

        var normalizedCidrs = new HashSet<string>(
            selectedCidrs.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()),
            StringComparer.OrdinalIgnoreCase);

        if (normalizedCidrs.Count == 0)
        {
            return new RealtimeTargetBuildResult(Array.Empty<RealtimeTarget>(), 0, false);
        }

        var uniqueByIp = new Dictionary<string, RealtimeTarget>(StringComparer.OrdinalIgnoreCase);

        foreach (InventoryDevice dev in allDevices)
        {
            if (scope == RealtimeScope.WatchlistOnly && !dev.IsWatchlisted)
            {
                continue;
            }

            if (string.Equals(dev.AllocationState?.Trim(), DeviceDeletionHelper.RemoteVpnState, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string devCidr = dev.NetworkCidr?.Trim() ?? string.Empty;
            if (!normalizedCidrs.Contains(devCidr))
            {
                continue;
            }

            foreach (string rawIp in dev.AllAssignedIps)
            {
                if (!IsValidIpv4(rawIp)) continue;
                string ip = rawIp.Trim();

                // Ưu tiên bản ghi IsManagedDevice hoặc IsWatchlisted nếu trùng IP trong danh mục
                if (uniqueByIp.TryGetValue(ip, out RealtimeTarget? existing))
                {
                    bool replace = (dev.IsWatchlisted && !existing.IsWatchlisted) ||
                                   (dev.IsManagedDevice && !existing.IsManagedDevice);
                    if (!replace) continue;
                }

                RealtimeTargetKind kind;
                string allocTrimmed = dev.AllocationState?.Trim() ?? string.Empty;
                if (!dev.IsIpAllocated)
                {
                    kind = RealtimeTargetKind.AvailableIp;
                }
                else if (string.Equals(allocTrimmed, DeviceDeletionHelper.DirectLocalState, StringComparison.OrdinalIgnoreCase))
                {
                    kind = RealtimeTargetKind.DirectLocal;
                }
                else if (string.Equals(allocTrimmed, DeviceDeletionHelper.InStorageState, StringComparison.OrdinalIgnoreCase))
                {
                    kind = RealtimeTargetKind.InStorage;
                }
                else if (string.IsNullOrWhiteSpace(dev.AssetTag) &&
                         string.IsNullOrWhiteSpace(dev.Owner) &&
                         string.IsNullOrWhiteSpace(dev.Department) &&
                         (string.IsNullOrWhiteSpace(dev.DeviceType) || dev.DeviceType == "Chưa phân loại"))
                {
                    kind = RealtimeTargetKind.Unassigned;
                }
                else
                {
                    kind = RealtimeTargetKind.ManagedDevice;
                }

                string displayName = kind == RealtimeTargetKind.AvailableIp
                    ? "Địa chỉ IP trống"
                    : string.IsNullOrWhiteSpace(dev.Hostname) || dev.Hostname == "—"
                        ? (string.IsNullOrWhiteSpace(dev.DeviceType) || dev.DeviceType == "Chưa phân loại" ? "Chưa đặt tên" : dev.DeviceType.Trim())
                        : dev.Hostname.Trim();

                uniqueByIp[ip] = new RealtimeTarget(
                    IpAddress: ip,
                    NetworkCidr: devCidr,
                    Hostname: displayName,
                    DeviceType: dev.DeviceType?.Trim() ?? string.Empty,
                    Department: dev.Department?.Trim() ?? string.Empty,
                    IsWatchlisted: dev.IsWatchlisted,
                    DeviceId: dev.DeviceId,
                    IsManagedDevice: dev.IsManagedDevice,
                    TargetKind: kind);
            }
        }

        List<RealtimeTarget> ordered = uniqueByIp.Values
            .OrderBy(t => t.IsWatchlisted ? 0 : 1)
            .ThenBy(t => t.TargetKind == RealtimeTargetKind.AvailableIp ? 2 : (t.TargetKind == RealtimeTargetKind.Unassigned ? 1 : 0))
            .ThenBy(t => t.NetworkCidr, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => Ipv4AddressSortKey.Calculate(t.IpAddress))
            .ToList();

        int cap = Math.Clamp(maxTargets, 1, 2048);
        bool truncated = ordered.Count > cap;
        IReadOnlyList<RealtimeTarget> result = truncated ? ordered.Take(cap).ToList() : ordered;

        return new RealtimeTargetBuildResult(result, ordered.Count, truncated);
    }

    public void ConfigureAndStart(
        IReadOnlyList<RealtimeTarget> targets,
        int intervalSeconds,
        int timeoutMs = DefaultTimeoutMs,
        int maxConcurrency = DefaultConcurrency,
        bool paused = false)
    {
        lock (_lifecycleLock)
        {
            CancelLoopLocked();
            long newVersion = Interlocked.Increment(ref _sessionVersion);

            _intervalSeconds = Math.Clamp(intervalSeconds, MinIntervalSeconds, MaxIntervalSeconds);
            _timeoutMs = Math.Clamp(timeoutMs, 300, 3000);
            _maxConcurrency = Math.Clamp(maxConcurrency, 4, 24);
            _isPaused = paused;
            _currentTargets = targets.ToList();

            // Giữ lại lịch sử Ping nếu cùng IP còn nằm trong tập mục tiêu mới
            var keepIps = new HashSet<string>(_currentTargets.Select(t => t.IpAddress), StringComparer.OrdinalIgnoreCase);
            foreach (string existingIp in _states.Keys.ToList())
            {
                if (!keepIps.Contains(existingIp))
                {
                    _states.TryRemove(existingIp, out _);
                }
            }

            foreach (RealtimeTarget t in _currentTargets)
            {
                _states.AddOrUpdate(
                    t.IpAddress,
                    _ => new TargetState { Target = t },
                    (_, existing) =>
                    {
                        existing.Target = t;
                        existing.IsDirty = true;
                        return existing;
                    });
            }

            _lastBatchEmitTick = 0;

            if (!_isPaused && _currentTargets.Count > 0)
            {
                _cts = new CancellationTokenSource();
                CancellationToken token = _cts.Token;
                _loopTask = Task.Run(() => RunLoopAsync(newVersion, _currentTargets, token), token);
            }
        }
    }

    public void SetPaused(bool paused)
    {
        lock (_lifecycleLock)
        {
            if (_isPaused == paused && (paused || _loopTask is { IsCompleted: false } || _currentTargets.Count == 0))
            {
                return;
            }

            _isPaused = paused;
            if (paused)
            {
                CancelLoopLocked();
                Interlocked.Increment(ref _sessionVersion);
            }
            else if (_currentTargets.Count > 0)
            {
                CancelLoopLocked();
                long newVersion = Interlocked.Increment(ref _sessionVersion);
                _cts = new CancellationTokenSource();
                CancellationToken token = _cts.Token;
                _loopTask = Task.Run(() => RunLoopAsync(newVersion, _currentTargets, token), token);
            }
        }
    }

    public void UpdateInterval(int intervalSeconds)
    {
        _intervalSeconds = Math.Clamp(intervalSeconds, MinIntervalSeconds, MaxIntervalSeconds);
    }

    /// <summary>
    /// Ghi nhận một kết quả ping (tách riêng để dễ unit test logic phiên và bộ đệm mẫu).
    /// </summary>
    public bool TryRecordSample(long expectedSessionVersion, string ipAddress, bool isAlive, long? rttMs, DateTime timestamp)
    {
        if (expectedSessionVersion != SessionVersion)
        {
            return false;
        }

        if (!_states.TryGetValue(ipAddress, out TargetState? state))
        {
            return false;
        }

        state.RecordSample(isAlive, rttMs, timestamp);
        return true;
    }

    public IReadOnlyList<RealtimeTargetSnapshot> GetAllSnapshots() =>
        _currentTargets
            .Select(t => _states.TryGetValue(t.IpAddress, out TargetState? st) ? st.ToSnapshot() : null)
            .Where(s => s is not null)
            .Cast<RealtimeTargetSnapshot>()
            .ToList();

    private async Task RunLoopAsync(long version, IReadOnlyList<RealtimeTarget> targets, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && version == SessionVersion)
            {
                await RunSingleCycleAsync(version, targets, token).ConfigureAwait(false);

                if (token.IsCancellationRequested || version != SessionVersion)
                {
                    break;
                }

                await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal pause/reconfigure/shutdown.
        }
    }

    private async Task RunSingleCycleAsync(long version, IReadOnlyList<RealtimeTarget> targets, CancellationToken token)
    {
        int total = targets.Count;
        if (total == 0) return;

        int completed = 0;
        int concurrency = Math.Min(_maxConcurrency, total);
        using var gate = new SemaphoreSlim(concurrency, concurrency);

        Task[] tasks = targets.Select(async target =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (token.IsCancellationRequested || version != SessionVersion)
                {
                    return;
                }

                bool isAlive = false;
                long? rtt = null;
                try
                {
                    using var ping = new Ping();
                    PingReply reply = await ping
                        .SendPingAsync(target.IpAddress, _timeoutMs)
                        .WaitAsync(TimeSpan.FromMilliseconds(_timeoutMs + 300), token)
                        .ConfigureAwait(false);

                    isAlive = reply.Status == IPStatus.Success;
                    if (isAlive)
                    {
                        rtt = reply.RoundtripTime;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    isAlive = false;
                }

                if (!TryRecordSample(version, target.IpAddress, isAlive, rtt, DateTime.Now))
                {
                    return;
                }

                int done = Interlocked.Increment(ref completed);
                EmitBatchIfDue(version, done, total, force: done == total);
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private void EmitBatchIfDue(long version, int completed, int total, bool force)
    {
        if (version != SessionVersion) return;

        long nowTick = Environment.TickCount64;
        long prevTick = Interlocked.Read(ref _lastBatchEmitTick);
        if (!force && nowTick - prevTick < BatchThrottleMs)
        {
            return;
        }

        if (!force && Interlocked.CompareExchange(ref _lastBatchEmitTick, nowTick, prevTick) != prevTick)
        {
            return;
        }

        if (force)
        {
            Interlocked.Exchange(ref _lastBatchEmitTick, nowTick);
        }

        var dirtySnapshots = new List<RealtimeTargetSnapshot>();
        foreach (RealtimeTarget t in _currentTargets)
        {
            if (_states.TryGetValue(t.IpAddress, out TargetState? st) && st.IsDirty)
            {
                dirtySnapshots.Add(st.ToSnapshot());
            }
        }

        CycleProgressChanged?.Invoke(version, completed, total);
        if (dirtySnapshots.Count > 0)
        {
            BatchUpdated?.Invoke(new RealtimeBatchUpdate(version, dirtySnapshots, completed, total, DateTime.Now));
        }
    }

    private void CancelLoopLocked()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch
        {
            // Ignore cleanup errors.
        }
        finally
        {
            _cts = null;
            _loopTask = null;
        }
    }

    private static bool IsValidIpv4(string? ip) =>
        !string.IsNullOrWhiteSpace(ip) &&
        ip.Trim() != "—" &&
        IPAddress.TryParse(ip.Trim(), out IPAddress? parsed) &&
        parsed.AddressFamily == AddressFamily.InterNetwork;

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            Interlocked.Increment(ref _sessionVersion);
            CancelLoopLocked();
        }
    }
}
