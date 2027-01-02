using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class DashboardView : UserControl
{
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly RealtimeSubnetMonitorService _realtimeMonitor = new();
    private readonly BatchObservableCollection<LiveIpTileVm> _visibleTiles = new();
    private readonly Dictionary<string, LiveIpTileVm> _tileByIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<SubnetChoiceVm> _subnetChoices = new();
    private readonly ObservableCollection<string> _selectedSubnetChips = new();
    private readonly HashSet<string> _selectedCidrs = new(StringComparer.OrdinalIgnoreCase);

    private WatchlistMonitorService? _watchlistMonitor;
    private Func<AppSettings>? _settingsProvider;
    private List<InventoryDevice> _cachedDevices = new();
    private IpMacBindingState? _cachedBindings;
    private DashboardSnapshot? _lastSnapshot;
    private string? _lastStorageStamp;
    private DateTime? _lastWatchlistCycle;
    private bool _isLoading;
    private bool _hasAutoSelectedInitialSubnet;
    private bool _userPaused;
    private bool _hideAvailableIps;
    private bool _isUpdatingChecks;
    private long _lastSubnetPopupClosedTick;
    private int _realtimeIntervalSeconds = 5;
    private RealtimeScope _scope = RealtimeScope.AllIpsInSubnets;
    private string _statusFilter = "All";
    private bool _isCompactViewMode;
    private bool _viewModeManuallyChosen;
    private const int AutoCompactThreshold = 150;
    private string _sortMode = "FixedIp";
    private string _searchFilter = string.Empty;
    private DispatcherTimer? _liveFilterDebounceTimer;
    private Storyboard? _livePulseStoryboard;

    public event Action<InventoryDevice>? OpenDeviceRequested;
    public event Action<InventoryDevice>? OpenHardwareRequested;
    public event Action? NavigateToScanRequested;
    public event Action<string>? NavigateToScanWithCidrRequested;
    public event Action? NavigateToDeviceManagementRequested;
    public event Action? OpenSettingsRequested;

    public DashboardView()
    {
        InitializeComponent();
        lstLiveTiles.ItemsSource = _visibleTiles;
        lstSubnetChoices.ItemsSource = _subnetChoices;
        lstSelectedSubnetChips.ItemsSource = _selectedSubnetChips;

        PopupTransitionAnimation.Configure(SubnetPickerPopup);
        SubnetPickerPopup.Closed += (_, _) => _lastSubnetPopupClosedTick = Environment.TickCount64;
        _livePulseStoryboard = TryFindResource("LivePulseStoryboard") as Storyboard;

        _realtimeMonitor.BatchUpdated += OnRealtimeBatchUpdated;
        _realtimeMonitor.CycleProgressChanged += OnRealtimeCycleProgress;

        ApplyScopeButtonStyles();
        ApplyStatusFilterButtonStyles();
    }

    public void Initialize(WatchlistMonitorService watchlistMonitor, Func<AppSettings> settingsProvider)
    {
        _watchlistMonitor = watchlistMonitor;
        _settingsProvider = settingsProvider;
        _watchlistMonitor.SummaryUpdated += _ =>
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (IsVisible)
                {
                    await RefreshAsync(forceReload: false);
                }
            }));
        };
    }

    public void RefreshThemeBrushes()
    {
        ApplyScopeButtonStyles();
        ApplyStatusFilterButtonStyles();
        UpdateLiveIndicatorVisuals();

        foreach (LiveIpTileVm tile in _tileByIp.Values)
        {
            tile.ApplyThemeBrushes(ResolveBrushes());
        }

        if (_lastSnapshot is not null)
        {
            RenderSnapshotPanels(_lastSnapshot);
        }
    }

    private async void DashboardView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            await RefreshAsync(forceReload: false);
            if (!_userPaused && _selectedCidrs.Count > 0)
            {
                _realtimeMonitor.SetPaused(false);
            }
            UpdateLiveIndicatorVisuals();
        }
        else
        {
            // Tự động tạm dừng quét real-time khi rời trang Dashboard để tránh tốn băng thông & CPU ngầm.
            _realtimeMonitor.SetPaused(true);
            UpdateLiveIndicatorVisuals();
        }
    }

    private void DashboardView_Unloaded(object sender, RoutedEventArgs e)
    {
        _realtimeMonitor.SetPaused(true);
        StopPulseAnimation();
    }

    public void Shutdown()
    {
        _liveFilterDebounceTimer?.Stop();
        _realtimeMonitor.BatchUpdated -= OnRealtimeBatchUpdated;
        _realtimeMonitor.CycleProgressChanged -= OnRealtimeCycleProgress;
        _realtimeMonitor.Dispose();
        StopPulseAnimation();
    }

    public async Task RefreshAsync(bool forceReload = false)
    {
        if (_isLoading || _settingsProvider is null)
        {
            return;
        }

        _isLoading = true;
        bool showSkeleton = _cachedDevices.Count == 0;
        if (showSkeleton)
        {
            skeletonDashboard.ScheduleShow(delayMs: 150);
        }

        try
        {
            string stamp = await Task.Run(() => _inventoryService.GetStorageStamp());
            WatchlistSummary? wSummary = _watchlistMonitor?.GetSummary();
            bool watchlistChanged = wSummary?.LastCheckedAt != _lastWatchlistCycle;
            bool storageChanged = forceReload || !string.Equals(stamp, _lastStorageStamp, StringComparison.Ordinal);

            if (!storageChanged && !watchlistChanged && _cachedDevices.Count > 0)
            {
                return;
            }

            AppSettings settings = _settingsProvider();
            IReadOnlyList<WatchlistStateSnapshot> watchlistStates =
                _watchlistMonitor?.GetStatesSnapshot() ?? Array.Empty<WatchlistStateSnapshot>();

            (List<InventoryDevice> devices, IpMacBindingState? bindings, DashboardSnapshot snapshot) = await Task.Run(() =>
            {
                List<InventoryDevice> loaded = storageChanged ? _inventoryService.Load() : _cachedDevices;
                IpMacBindingState? loadedBindings = storageChanged || _cachedBindings is null
                    ? _inventoryService.LoadBindingState()
                    : _cachedBindings;
                DashboardSnapshot snap = DashboardAnalyticsService.BuildSnapshot(
                    loaded, loadedBindings, watchlistStates, settings, DateTime.Now);
                return (loaded, loadedBindings, snap);
            });

            _cachedDevices = devices;
            _cachedBindings = bindings;
            _lastStorageStamp = stamp;
            _lastWatchlistCycle = wSummary?.LastCheckedAt;
            _lastSnapshot = snapshot;

            if (storageChanged || _subnetChoices.Count == 0)
            {
                RebuildSubnetChoices(devices);
                ReconfigureRealtimeTargets();
            }

            RenderSnapshotPanels(snapshot);
            UpdateLiveKpis();
        }
        finally
        {
            if (showSkeleton)
            {
                skeletonDashboard.HideAndReveal(DashboardContentGrid);
            }
            _isLoading = false;
        }
    }

    private void RebuildSubnetChoices(IReadOnlyList<InventoryDevice> devices)
    {
        var cidrCounts = devices
            .Where(d => !string.IsNullOrWhiteSpace(d.NetworkCidr) &&
                        !string.Equals(d.AllocationState?.Trim(), DeviceDeletionHelper.RemoteVpnState, StringComparison.OrdinalIgnoreCase) &&
                        d.NetworkCidr.Contains('/'))
            .GroupBy(d => d.NetworkCidr.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Cidr = g.Key, Count = g.SelectMany(x => x.AllAssignedIps).Distinct(StringComparer.OrdinalIgnoreCase).Count() })
            .OrderBy(x => x.Cidr, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Lần đầu tiên mở Dashboard: tự động chọn dải mạng đầu tiên (nếu có) để người dùng thấy UI động ngay.
        if (!_hasAutoSelectedInitialSubnet && _selectedCidrs.Count == 0 && cidrCounts.Count > 0)
        {
            _selectedCidrs.Add(cidrCounts[0].Cidr);
            _hasAutoSelectedInitialSubnet = true;
        }

        var validSet = new HashSet<string>(cidrCounts.Select(x => x.Cidr), StringComparer.OrdinalIgnoreCase);
        _selectedCidrs.RemoveWhere(c => !validSet.Contains(c));

        _isUpdatingChecks = true;
        try
        {
            _subnetChoices.Clear();
            foreach (var item in cidrCounts)
            {
                _subnetChoices.Add(new SubnetChoiceVm(
                    item.Cidr,
                    $"{item.Count:N0} IP",
                    _selectedCidrs.Contains(item.Cidr)));
            }
        }
        finally
        {
            _isUpdatingChecks = false;
        }

        txtNoSubnetsChoice.Visibility = _subnetChoices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SyncSelectedSubnetChipsAndLabel();
    }

    private void SyncSelectedSubnetChipsAndLabel()
    {
        List<string> ordered = _selectedCidrs.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        _selectedSubnetChips.Clear();
        foreach (string cidr in ordered)
        {
            _selectedSubnetChips.Add(cidr);
        }

        txtSubnetPickerLabel.Text = ordered.Count == 0
            ? "Chọn dải mạng (0)"
            : ordered.Count == 1
                ? ordered[0]
                : $"Dải mạng ({ordered.Count})";
    }

    private void ReconfigureRealtimeTargets()
    {
        SyncSelectedSubnetChipsAndLabel();

        RealtimeTargetBuildResult build = RealtimeSubnetMonitorService.BuildTargets(
            _cachedDevices, _selectedCidrs, _scope, RealtimeSubnetMonitorService.MaxTargets);

        pnlTargetCapWarning.Visibility = build.IsTruncated ? Visibility.Visible : Visibility.Collapsed;
        if (build.IsTruncated)
        {
            txtTargetCapWarning.Text = $"Giới hạn {build.Targets.Count}/{build.TotalMatchingCount} IP";
        }

        ThemePaletteBrushes brushes = ResolveBrushes();
        var keepIps = new HashSet<string>(build.Targets.Select(t => t.IpAddress), StringComparer.OrdinalIgnoreCase);

        foreach (string oldIp in _tileByIp.Keys.Where(ip => !keepIps.Contains(ip)).ToList())
        {
            _tileByIp.Remove(oldIp);
        }

        foreach (RealtimeTarget t in build.Targets)
        {
            if (_tileByIp.TryGetValue(t.IpAddress, out LiveIpTileVm? existing))
            {
                existing.UpdateMetadata(t, brushes);
            }
            else
            {
                _tileByIp[t.IpAddress] = new LiveIpTileVm(t, brushes);
            }
        }

        txtCycleProgress.Text = $"0/{build.Targets.Count:N0} IP";
        txtLiveGridHeader.Text = _scope == RealtimeScope.WatchlistOnly
            ? "QUAN SÁT REAL-TIME · CHỈ WATCHLIST (★)"
            : "QUAN SÁT REAL-TIME · TẤT CẢ IP TRONG DẢI";

        bool shouldPause = _userPaused || !IsVisible;
        _realtimeMonitor.ConfigureAndStart(
            build.Targets,
            _realtimeIntervalSeconds,
            RealtimeSubnetMonitorService.DefaultTimeoutMs,
            RealtimeSubnetMonitorService.DefaultConcurrency,
            paused: shouldPause);

        // Đồng bộ trạng thái cũ (nếu IP vẫn nằm trong danh sách giữ lại)
        foreach (RealtimeTargetSnapshot snap in _realtimeMonitor.GetAllSnapshots())
        {
            if (_tileByIp.TryGetValue(snap.IpAddress, out LiveIpTileVm? vm))
            {
                vm.ApplySnapshot(snap, brushes);
            }
        }

        ApplyTileFilters();
        UpdateLiveKpis();
        UpdateLiveIndicatorVisuals();

        if (_lastSnapshot is not null)
        {
            RenderSubnetHealth(_lastSnapshot);
        }
    }

    private void OnRealtimeCycleProgress(long sessionVersion, int completed, int total)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (sessionVersion != _realtimeMonitor.SessionVersion) return;
            txtCycleProgress.Text = $"{completed:N0}/{total:N0} IP";
        }));
    }

    private void OnRealtimeBatchUpdated(RealtimeBatchUpdate batch)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (batch.SessionVersion != _realtimeMonitor.SessionVersion) return;

            ThemePaletteBrushes brushes = ResolveBrushes();
            bool needRefilter = _statusFilter != "All" || string.Equals(_sortMode, "IssueFirst", StringComparison.Ordinal);
            bool anyStateChanged = false;

            foreach (RealtimeTargetSnapshot snap in batch.Snapshots)
            {
                if (_tileByIp.TryGetValue(snap.IpAddress, out LiveIpTileVm? vm))
                {
                    bool? prevOnline = vm.IsOnline;
                    string prevHealth = vm.HealthStatus;
                    vm.ApplySnapshot(snap, brushes);
                    if (prevOnline != vm.IsOnline || !string.Equals(prevHealth, vm.HealthStatus, StringComparison.Ordinal))
                    {
                        anyStateChanged = true;
                    }
                }
            }

            txtCycleProgress.Text = $"{batch.CycleCompletedCount:N0}/{batch.TotalTargetCount:N0} IP";
            txtLastRefreshed.Text = $"Live {batch.UpdatedAt:HH:mm:ss}";

            if (needRefilter && anyStateChanged)
            {
                ApplyTileFilters();
            }

            UpdateLiveKpis();
        }));
    }

    private void ApplyTileFilters()
    {
        string q = _searchFilter.Trim();
        IOrderedEnumerable<LiveIpTileVm> ordered = string.Equals(_sortMode, "IssueFirst", StringComparison.Ordinal)
            ? _tileByIp.Values
                .Where(MatchesFilter)
                .OrderBy(t => t.IsWatchlisted ? 0 : 1)
                .ThenBy(t => t.HealthSortRank)
                .ThenBy(t => t.TargetKind == RealtimeTargetKind.AvailableIp ? 1 : 0)
                .ThenBy(t => t.Ipv4SortKey)
            : _tileByIp.Values
                .Where(MatchesFilter)
                .OrderBy(t => t.IsWatchlisted ? 0 : 1)
                .ThenBy(t => t.TargetKind == RealtimeTargetKind.AvailableIp ? 1 : 0)
                .ThenBy(t => t.Ipv4SortKey);

        List<LiveIpTileVm> filtered = ordered.ToList();

        bool MatchesFilter(LiveIpTileVm t)
        {
            if (_hideAvailableIps && t.TargetKind == RealtimeTargetKind.AvailableIp)
            {
                return false;
            }

            bool isQuietState = t.TargetKind is RealtimeTargetKind.AvailableIp or RealtimeTargetKind.DirectLocal or RealtimeTargetKind.InStorage;
            bool statusMatch = _statusFilter switch
            {
                "Online" => t.IsOnline == true,
                "Offline" => t.IsOnline == false && !isQuietState,
                "Issue" => t.HealthStatus is "Mất kết nối" or "Chập chờn" or "Suy hao" or "IP rảnh đang có máy!" or "USB đang Online LAN!" or "Lưu kho đang bật!",
                _ => true
            };
            if (!statusMatch) return false;
            if (q.Length == 0) return true;
            return t.IpAddress.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   t.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   t.KindLabel.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   t.Department.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                   t.NetworkCidr.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        // Chỉ cập nhật tập hiển thị khi danh sách thực sự khác (1 thông báo Reset duy nhất thay vì Clear + N Add)
        if (!_visibleTiles.SequenceEqual(filtered))
        {
            _visibleTiles.ReplaceAll(filtered);
        }

        if (!_viewModeManuallyChosen)
        {
            bool shouldCompact = filtered.Count > AutoCompactThreshold;
            if (shouldCompact != _isCompactViewMode)
            {
                _isCompactViewMode = shouldCompact;
            }
        }
        ApplyViewModeVisuals();
        ApplyKpiActiveBorders();

        txtLiveGridCount.Text = _isCompactViewMode && filtered.Count > AutoCompactThreshold && !_viewModeManuallyChosen
            ? $"{filtered.Count:N0}/{_tileByIp.Count:N0} IP (tự gọn)"
            : $"{filtered.Count:N0}/{_tileByIp.Count:N0} IP";

        if (_selectedCidrs.Count == 0)
        {
            pnlLiveEmpty.Visibility = Visibility.Visible;
            txtLiveEmptyMessage.Text = "Hãy chọn ít nhất một dải mạng ở thanh công cụ phía trên để bắt đầu quan sát real-time.";
        }
        else if (_tileByIp.Count == 0)
        {
            pnlLiveEmpty.Visibility = Visibility.Visible;
            txtLiveEmptyMessage.Text = _scope == RealtimeScope.WatchlistOnly
                ? "Không có thiết bị ★ Watchlist nào trong dải mạng đã chọn."
                : "Không có địa chỉ IP nào trong dải mạng đã chọn.";
        }
        else if (filtered.Count == 0)
        {
            pnlLiveEmpty.Visibility = Visibility.Visible;
            txtLiveEmptyMessage.Text = "Không có địa chỉ IP nào khớp bộ lọc hiện tại.";
        }
        else
        {
            pnlLiveEmpty.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateLiveKpis()
    {
        bool IsQuietKind(LiveIpTileVm t) =>
            t.TargetKind is RealtimeTargetKind.AvailableIp or RealtimeTargetKind.DirectLocal or RealtimeTargetKind.InStorage;

        int totalWatching = _tileByIp.Count;
        int liveOnline = _tileByIp.Values.Count(t => t.IsOnline == true);
        int liveOffline = _tileByIp.Values.Count(t => t.IsOnline == false && !IsQuietKind(t));
        int liveFreeOk = _tileByIp.Values.Count(t => IsQuietKind(t) && t.IsOnline != true);
        int livePending = Math.Max(0, totalWatching - liveOnline - liveOffline - liveFreeOk);
        int liveIssues = _tileByIp.Values.Count(t =>
            t.HealthStatus is "Mất kết nối" or "Chập chờn" or "Suy hao" or "IP rảnh đang có máy!" or "USB đang Online LAN!" or "Lưu kho đang bật!");

        long[] rtts = _tileByIp.Values
            .Where(t => t.IsOnline == true && t.LastRttMs.HasValue)
            .Select(t => t.LastRttMs!.Value)
            .ToArray();
        txtKpiAvgRtt.Text = rtts.Length > 0 ? $"{(long)Math.Round(rtts.Average())} ms" : "— ms";

        List<LiveIpTileVm> activeTargets = _tileByIp.Values
            .Where(t => !IsQuietKind(t))
            .ToList();
        double avgLoss = activeTargets.Count > 0
            ? Math.Round(activeTargets.Average(t => t.PacketLossPercent), 1)
            : 0;

        txtKpiWatching.Text = totalWatching.ToString("N0");
        txtKpiLiveOnline.Text = liveOnline.ToString("N0");
        txtKpiLiveOfflineSub.Text = $"Offline: {liveOffline:N0} · Rảnh: {liveFreeOk:N0} · Chờ: {livePending:N0}";

        if (_lastSnapshot is not null)
        {
            txtKpiTotalSub.Text = $"Quản lý: {_lastSnapshot.TotalManagedDevices:N0} · VPN: {_lastSnapshot.RemoteVpnCount:N0}";
            txtKpiConflicts.Text = _lastSnapshot.DuplicateIpCount.ToString("N0");
            txtKpiLossSub.Text = $"Loss TB: {avgLoss:0.#}% · IP rảnh: {_lastSnapshot.FreeIpCount:N0}";
            int totalIssues = Math.Max(liveIssues, _lastSnapshot.TransmissionIssueCount);
            txtKpiIssues.Text = totalIssues.ToString("N0");
        }
        else
        {
            txtKpiIssues.Text = liveIssues.ToString("N0");
            txtKpiLossSub.Text = $"Loss TB: {avgLoss:0.#}%";
        }
    }

    private void RenderSnapshotPanels(DashboardSnapshot snap)
    {
        ThemePaletteBrushes b = ResolveBrushes();

        txtIncidentCountBadge.Text = $"{snap.Incidents.Count:N0} cảnh báo";
        pnlNoIncidents.Visibility = snap.Incidents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        lstIncidents.ItemsSource = snap.Incidents.Select(i =>
        {
            bool isCrit = i.Severity == IncidentSeverity.Critical;
            return new IncidentRowVm(
                i.Category,
                i.Title,
                i.Detail,
                i.PrimaryDeviceId,
                i.IpAddress,
                isCrit ? b.DangerSoft : b.WarningSoft,
                isCrit ? b.DangerBorder : b.WarningBorder,
                isCrit ? b.DangerSoft : b.WarningSoft,
                isCrit ? b.Danger : b.Warning,
                i.CanDismiss ? Visibility.Visible : Visibility.Collapsed,
                i.DetectedAt);
        }).ToList();

        pnlUnknownRecent.Visibility = snap.UnknownRecentDevices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        lstUnknownRecent.ItemsSource = snap.UnknownRecentDevices.Select(d => new UnknownDeviceVm(
            d,
            $"{d.IpAddress} · {(string.IsNullOrWhiteSpace(d.Hostname) || d.Hostname == "—" ? "Chưa tên" : d.Hostname)} · {d.MacAddress}")).ToList();

        RenderSubnetHealth(snap);

        txtOpsMissingProfile.Text = snap.MissingProfileCount == 0
            ? "✓ Tất cả thiết bị đã đủ thông tin hồ sơ cơ bản."
            : $"• Còn {snap.MissingProfileCount:N0} thiết bị thiếu Loại thiết bị, Bộ phận hoặc Người phụ trách.";
        txtOpsBackup.Text = snap.BackupOverdue
            ? "⚠ Chưa sao lưu .zip trong 30 ngày qua (Cài đặt → Dữ liệu)."
            : $"✓ Bản sao lưu gần nhất: {snap.LastBackupAt!.Value:dd/MM/yyyy HH:mm}.";
    }

    private void RenderSubnetHealth(DashboardSnapshot snap)
    {
        ThemePaletteBrushes b = ResolveBrushes();
        lstSubnets.ItemsSource = snap.Subnets.Select(s =>
        {
            bool isWatched = _selectedCidrs.Contains(s.NetworkCidr);
            return new SubnetRowVm(
                s.NetworkCidr,
                s.UsagePercent,
                $"{s.UsedCount:N0}/{s.TotalHosts:N0} ({s.UsagePercent:0.#}%){(isWatched ? " · Đang xem" : "")}",
                s.IsNearFull ? b.Danger : b.Accent,
                isWatched ? b.AccentSoft : b.SubtleCard,
                isWatched ? b.AccentBorder : b.Border);
        }).ToList();
    }

    private void UpdateLiveIndicatorVisuals()
    {
        ThemePaletteBrushes b = ResolveBrushes();
        bool active = IsVisible && !_userPaused && _selectedCidrs.Count > 0;

        if (active)
        {
            pnlLiveBadge.Background = Brushes.Transparent;
            pnlLiveBadge.BorderBrush = Brushes.Transparent;
            LiveDot.Fill = b.Success;
            LivePulseRing.Fill = b.Success;
            LivePulseRing.Visibility = Visibility.Visible;
            txtLiveState.Text = "Đang quan sát";
            txtLiveState.Foreground = b.Success;
            btnTogglePause.Content = "❚❚ Tạm dừng";
            StartPulseAnimation();
        }
        else
        {
            pnlLiveBadge.Background = Brushes.Transparent;
            pnlLiveBadge.BorderBrush = Brushes.Transparent;
            LiveDot.Fill = b.Muted;
            LivePulseRing.Visibility = Visibility.Collapsed;
            txtLiveState.Text = _selectedCidrs.Count == 0 ? "Chưa chọn dải" : "Tạm dừng";
            txtLiveState.Foreground = b.Muted;
            btnTogglePause.Content = "▶ Tiếp tục";
            StopPulseAnimation();
        }
    }

    private void StartPulseAnimation()
    {
        if (!MotionHelper.IsAnimationEnabled)
        {
            LivePulseRing.Visibility = Visibility.Collapsed;
            StopPulseAnimation();
            return;
        }
        try { _livePulseStoryboard?.Begin(this, isControllable: true); } catch { }
    }

    private void StopPulseAnimation()
    {
        try { _livePulseStoryboard?.Stop(this); } catch { }
    }

    private void ApplyScopeButtonStyles()
    {
        ThemePaletteBrushes b = ResolveBrushes();
        bool isAll = _scope == RealtimeScope.AllIpsInSubnets;
        btnScopeAll.Background = isAll ? b.Accent : Brushes.Transparent;
        btnScopeAll.Foreground = isAll ? Brushes.White : b.TextSecondary;
        btnScopeWatchlist.Background = !isAll ? b.Accent : Brushes.Transparent;
        btnScopeWatchlist.Foreground = !isAll ? Brushes.White : b.TextSecondary;
    }

    private void ApplyStatusFilterButtonStyles()
    {
        ThemePaletteBrushes b = ResolveBrushes();
        var map = new (Button Btn, string Key)[]
        {
            (btnFilterAll, "All"),
            (btnFilterOnline, "Online"),
            (btnFilterOffline, "Offline"),
            (btnFilterIssue, "Issue")
        };

        foreach (var (btn, key) in map)
        {
            bool active = string.Equals(_statusFilter, key, StringComparison.OrdinalIgnoreCase);
            btn.Background = active ? b.AccentSoft : Brushes.Transparent;
            btn.Foreground = active ? b.Accent : b.TextSecondary;
        }

        btnToggleHideAvailable.Content = _hideAvailableIps ? "Đang ẩn IP rảnh" : "Ẩn IP rảnh";
        btnToggleHideAvailable.Background = _hideAvailableIps ? b.AccentSoft : Brushes.Transparent;
        btnToggleHideAvailable.Foreground = _hideAvailableIps ? b.Accent : b.TextSecondary;
    }

    private ThemePaletteBrushes ResolveBrushes() => new(
        Danger: TryFindResource("ThemeDangerBrush") as Brush ?? Brushes.Crimson,
        DangerSoft: TryFindResource("ThemeDangerSoftBrush") as Brush ?? Brushes.MistyRose,
        DangerBorder: TryFindResource("ThemeDangerBorderBrush") as Brush ?? Brushes.LightCoral,
        Warning: TryFindResource("ThemeWarningBrush") as Brush ?? Brushes.DarkOrange,
        WarningSoft: TryFindResource("ThemeWarningSoftBrush") as Brush ?? Brushes.BlanchedAlmond,
        WarningBorder: TryFindResource("ThemeWarningBorderBrush") as Brush ?? Brushes.Khaki,
        Success: TryFindResource("ThemeSuccessBrush") as Brush ?? Brushes.SeaGreen,
        SuccessSoft: TryFindResource("ThemeSuccessSoftBrush") as Brush ?? Brushes.Honeydew,
        SuccessBorder: TryFindResource("ThemeSuccessBorderBrush") as Brush ?? Brushes.MediumSeaGreen,
        Accent: TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue,
        AccentSoft: TryFindResource("ThemeAccentSoftBrush") as Brush ?? Brushes.AliceBlue,
        AccentBorder: TryFindResource("ThemeAccentBorderBrush") as Brush ?? Brushes.LightSkyBlue,
        SubtleCard: TryFindResource("ThemeSubtleCardBrush") as Brush ?? Brushes.Transparent,
        Border: TryFindResource("ThemeBorderBrush") as Brush ?? Brushes.Gray,
        TextSecondary: TryFindResource("ThemeTextSecondaryBrush") as Brush ?? Brushes.DimGray,
        Muted: TryFindResource("ThemeTextMutedBrush") as Brush ?? Brushes.Gray);

    // ===== UI Event Handlers =====

    private void BtnSubnetPicker_Click(object sender, RoutedEventArgs e)
    {
        if (SubnetPickerPopup.IsOpen)
        {
            SubnetPickerPopup.IsOpen = false;
            return;
        }

        // Guard 220ms để tránh lỗi vừa chạm nút khi popup đóng bị tự mở lại
        if (Environment.TickCount64 - _lastSubnetPopupClosedTick < 220)
        {
            return;
        }

        SubnetPickerPopup.IsOpen = true;
    }

    private void SubnetChoiceCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingChecks) return;
        _selectedCidrs.Clear();
        foreach (SubnetChoiceVm c in _subnetChoices.Where(x => x.IsSelected))
        {
            _selectedCidrs.Add(c.NetworkCidr);
        }
        ReconfigureRealtimeTargets();
    }

    private void BtnSelectAllSubnets_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingChecks = true;
        try
        {
            _selectedCidrs.Clear();
            foreach (SubnetChoiceVm c in _subnetChoices)
            {
                c.IsSelected = true;
                _selectedCidrs.Add(c.NetworkCidr);
            }
        }
        finally { _isUpdatingChecks = false; }
        ReconfigureRealtimeTargets();
    }

    private void BtnClearSubnets_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingChecks = true;
        try
        {
            _selectedCidrs.Clear();
            foreach (SubnetChoiceVm c in _subnetChoices)
            {
                c.IsSelected = false;
            }
        }
        finally { _isUpdatingChecks = false; }
        ReconfigureRealtimeTargets();
    }

    private void BtnRemoveSubnetChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string cidr }) return;
        _selectedCidrs.Remove(cidr);
        _isUpdatingChecks = true;
        try
        {
            SubnetChoiceVm? match = _subnetChoices.FirstOrDefault(x => string.Equals(x.NetworkCidr, cidr, StringComparison.OrdinalIgnoreCase));
            if (match is not null) match.IsSelected = false;
        }
        finally { _isUpdatingChecks = false; }
        ReconfigureRealtimeTargets();
    }

    private void BtnSubnetRowToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string cidr }) return;
        if (!_selectedCidrs.Add(cidr))
        {
            _selectedCidrs.Remove(cidr);
        }

        _isUpdatingChecks = true;
        try
        {
            SubnetChoiceVm? match = _subnetChoices.FirstOrDefault(x => string.Equals(x.NetworkCidr, cidr, StringComparison.OrdinalIgnoreCase));
            if (match is not null) match.IsSelected = _selectedCidrs.Contains(cidr);
        }
        finally { _isUpdatingChecks = false; }
        ReconfigureRealtimeTargets();
    }

    private void BtnScopeAll_Click(object sender, RoutedEventArgs e)
    {
        if (_scope == RealtimeScope.AllIpsInSubnets) return;
        _scope = RealtimeScope.AllIpsInSubnets;
        ApplyScopeButtonStyles();
        ReconfigureRealtimeTargets();
    }

    private void BtnScopeWatchlist_Click(object sender, RoutedEventArgs e)
    {
        if (_scope == RealtimeScope.WatchlistOnly) return;
        _scope = RealtimeScope.WatchlistOnly;
        ApplyScopeButtonStyles();
        ReconfigureRealtimeTargets();
    }

    private void CboSortMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || cboSortMode?.SelectedItem is not ComboBoxItem { Tag: string tag })
        {
            return;
        }

        if (string.Equals(_sortMode, tag, StringComparison.Ordinal))
        {
            return;
        }

        _sortMode = tag;
        ApplyTileFilters();
    }

    private void CboRealtimeInterval_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (cboRealtimeInterval?.SelectedItem is ComboBoxItem { Tag: string tag } &&
            int.TryParse(tag, out int sec))
        {
            _realtimeIntervalSeconds = sec;
            _realtimeMonitor.UpdateInterval(sec);
        }
    }

    private void TxtLiveFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_liveFilterDebounceTimer is null)
        {
            _liveFilterDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _liveFilterDebounceTimer.Tick += (_, _) =>
            {
                _liveFilterDebounceTimer.Stop();
                _searchFilter = txtLiveFilter.Text ?? string.Empty;
                ApplyTileFilters();
            };
        }

        _liveFilterDebounceTimer.Stop();
        _liveFilterDebounceTimer.Start();
    }

    private void BtnToggleHideAvailable_Click(object sender, RoutedEventArgs e)
    {
        _hideAvailableIps = !_hideAvailableIps;
        ApplyStatusFilterButtonStyles();
        ApplyTileFilters();
    }

    private void BtnViewModeGrid_Click(object sender, RoutedEventArgs e)
    {
        _viewModeManuallyChosen = true;
        _isCompactViewMode = false;
        ApplyViewModeVisuals();
    }

    private void BtnViewModeCompact_Click(object sender, RoutedEventArgs e)
    {
        _viewModeManuallyChosen = true;
        _isCompactViewMode = true;
        ApplyViewModeVisuals();
    }

    private void ApplyViewModeVisuals()
    {
        if (svLiveTiles is null || lstLiveCompact is null || lstLiveTiles is null) return;

        if (_isCompactViewMode)
        {
            svLiveTiles.Visibility = Visibility.Collapsed;
            lstLiveTiles.ItemsSource = null;
            lstLiveCompact.ItemsSource = _visibleTiles;
            lstLiveCompact.Visibility = Visibility.Visible;
        }
        else
        {
            lstLiveCompact.Visibility = Visibility.Collapsed;
            lstLiveCompact.ItemsSource = null;
            lstLiveTiles.ItemsSource = _visibleTiles;
            svLiveTiles.Visibility = Visibility.Visible;
        }

        ThemePaletteBrushes b = ResolveBrushes();
        if (btnViewGrid is not null)
        {
            btnViewGrid.Background = !_isCompactViewMode ? b.Accent : Brushes.Transparent;
            btnViewGrid.Foreground = !_isCompactViewMode ? Brushes.White : b.TextSecondary;
        }
        if (btnViewCompact is not null)
        {
            btnViewCompact.Background = _isCompactViewMode ? b.Accent : Brushes.Transparent;
            btnViewCompact.Foreground = _isCompactViewMode ? Brushes.White : b.TextSecondary;
        }
    }

    private void ApplyKpiActiveBorders()
    {
        if (kpiBorderAll is null || kpiBorderOnline is null || kpiBorderIssue is null) return;
        ThemePaletteBrushes b = ResolveBrushes();
        kpiBorderAll.BorderBrush = _statusFilter == "All" ? b.Accent : b.Border;
        kpiBorderOnline.BorderBrush = _statusFilter == "Online" ? b.Success : b.Border;
        kpiBorderIssue.BorderBrush = _statusFilter == "Issue" ? b.Warning : b.Border;
        kpiBorderConflict.BorderBrush = b.Border;
        kpiBorderLatency.BorderBrush = _sortMode == "IssueFirst" ? b.Accent : b.Border;
    }

    private void BtnStatusFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            _statusFilter = tag;
            ApplyStatusFilterButtonStyles();
            ApplyTileFilters();
        }
    }

    private void BtnKpiCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;

        switch (tag)
        {
            case "All":
            case "Online":
            case "Issue":
                _statusFilter = tag;
                ApplyStatusFilterButtonStyles();
                ApplyTileFilters();
                break;

            case "Conflict":
                _statusFilter = "Issue";
                if (cboSortMode is not null) cboSortMode.SelectedIndex = 1;
                ApplyStatusFilterButtonStyles();
                ApplyTileFilters();
                break;

            case "Latency":
                if (cboSortMode is not null) cboSortMode.SelectedIndex = 1;
                ApplyTileFilters();
                break;
        }
    }

    private void BtnTogglePause_Click(object sender, RoutedEventArgs e)
    {
        _userPaused = !_userPaused;
        _realtimeMonitor.SetPaused(_userPaused || !IsVisible);
        UpdateLiveIndicatorVisuals();
    }

    private async void BtnRefreshDashboard_Click(object sender, RoutedEventArgs e) =>
        await RefreshAsync(forceReload: true);

    private void BtnQuickScan_Click(object sender, RoutedEventArgs e)
    {
        string? cidr = _selectedCidrs.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cidr) && NavigateToScanWithCidrRequested is not null)
        {
            NavigateToScanWithCidrRequested.Invoke(cidr);
        }
        else
        {
            NavigateToScanRequested?.Invoke();
        }
    }

    private void LiveTileContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        LiveIpTileVm? vm = (menu.PlacementTarget as FrameworkElement)?.Tag as LiveIpTileVm;
        menu.DataContext = vm;
        bool hasDevice = vm is not null && ResolveDeviceForTile(vm) is not null;

        foreach (object item in menu.Items)
        {
            if (item is MenuItem mi && mi.Tag is "OpenDevice" or "OpenHardware")
            {
                mi.IsEnabled = hasDevice;
            }
        }
    }

    private void CtxCopyIp_Click(object sender, RoutedEventArgs e)
    {
        LiveIpTileVm? vm = ResolveTileFromMenuItem(sender);
        if (vm is null || string.IsNullOrWhiteSpace(vm.IpAddress)) return;
        try
        {
            Clipboard.SetText(vm.IpAddress);
            ToastHost.Show("Đã sao chép IP", vm.IpAddress, ToastKind.Success);
        }
        catch (Exception ex)
        {
            ToastHost.Show("Không thể sao chép", ex.Message, ToastKind.Error);
        }
    }

    private LiveIpTileVm? ResolveTileFromMenuItem(object sender) =>
        (sender as MenuItem)?.Parent is ContextMenu { PlacementTarget: FrameworkElement { Tag: LiveIpTileVm vm } }
            ? vm
            : null;

    private InventoryDevice? ResolveDeviceForTile(LiveIpTileVm vm) =>
        vm.DeviceId.HasValue
            ? _cachedDevices.FirstOrDefault(d => d.DeviceId == vm.DeviceId.Value)
            : _cachedDevices.FirstOrDefault(d => string.Equals(d.IpAddress, vm.IpAddress, StringComparison.OrdinalIgnoreCase));

    private void CtxOpenDevice_Click(object sender, RoutedEventArgs e)
    {
        LiveIpTileVm? vm = ResolveTileFromMenuItem(sender);
        if (vm is null) return;
        InventoryDevice? target = ResolveDeviceForTile(vm);
        if (target is not null) OpenDeviceRequested?.Invoke(target);
        else ToastHost.Show("Chưa có hồ sơ", $"IP {vm.IpAddress} chưa được tạo hồ sơ thiết bị.", ToastKind.Info);
    }

    private void CtxOpenHardware_Click(object sender, RoutedEventArgs e)
    {
        LiveIpTileVm? vm = ResolveTileFromMenuItem(sender);
        if (vm is null) return;
        InventoryDevice? target = ResolveDeviceForTile(vm);
        if (target is not null) OpenHardwareRequested?.Invoke(target);
        else ToastHost.Show("Chưa có hồ sơ", $"IP {vm.IpAddress} chưa có hồ sơ để xem phần cứng.", ToastKind.Info);
    }

    private void CtxScanSubnet_Click(object sender, RoutedEventArgs e)
    {
        LiveIpTileVm? vm = ResolveTileFromMenuItem(sender);
        if (vm is null) return;
        if (!string.IsNullOrWhiteSpace(vm.NetworkCidr))
        {
            NavigateToScanWithCidrRequested?.Invoke(vm.NetworkCidr);
        }
        else
        {
            NavigateToScanRequested?.Invoke();
        }
    }

    private void BtnOpsMissingProfile_Click(object sender, RoutedEventArgs e) =>
        NavigateToDeviceManagementRequested?.Invoke();

    private void BtnOpsBackup_Click(object sender, RoutedEventArgs e) =>
        OpenSettingsRequested?.Invoke();

    private void BtnLiveTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LiveIpTileVm vm }) return;
        InventoryDevice? target = vm.DeviceId.HasValue
            ? _cachedDevices.FirstOrDefault(d => d.DeviceId == vm.DeviceId.Value)
            : _cachedDevices.FirstOrDefault(d => string.Equals(d.IpAddress, vm.IpAddress, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            OpenDeviceRequested?.Invoke(target);
        }
    }

    private async void BtnIncidentDismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: IncidentRowVm vm } || !vm.DeviceId.HasValue) return;
        Guid targetId = vm.DeviceId.Value;
        DateTime dismissedAt = vm.DetectedAt ?? DateTime.Now;

        List<InventoryDevice> baseline = _cachedDevices.Select(d => d.Clone()).ToList();
        InventoryDevice? match = _cachedDevices.FirstOrDefault(d => d.DeviceId == targetId);
        if (match is null) return;

        match.StorageAlertDismissedForSeenAt = dismissedAt;
        try
        {
            await Task.Run(() => _inventoryService.SaveMerged(baseline, _cachedDevices));
            ToastHost.Show("Đã bỏ qua cảnh báo", $"Đã đánh dấu \"{match.Hostname}\" là đang bảo trì. Nếu máy bật lại ở phiên mới sẽ nhắc lại.", ToastKind.Info);
            await RefreshAsync(forceReload: true);
        }
        catch (Exception ex)
        {
            ToastHost.Show("Không thể bỏ qua", ex.Message, ToastKind.Error);
        }
    }

    private void BtnIncidentOpenProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: IncidentRowVm vm }) return;
        InventoryDevice? target = _cachedDevices.FirstOrDefault(d => vm.DeviceId.HasValue && d.DeviceId == vm.DeviceId.Value)
            ?? (!string.IsNullOrWhiteSpace(vm.IpAddress)
                ? _cachedDevices.FirstOrDefault(d => string.Equals(d.IpAddress, vm.IpAddress, StringComparison.OrdinalIgnoreCase))
                : null);
        if (target is not null)
        {
            OpenDeviceRequested?.Invoke(target);
        }
    }

    private void BtnUnknownAssign_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: UnknownDeviceVm vm })
        {
            OpenDeviceRequested?.Invoke(vm.Device);
        }
    }

    // ===== ViewModels =====

    private sealed record ThemePaletteBrushes(
        Brush Danger,
        Brush DangerSoft,
        Brush DangerBorder,
        Brush Warning,
        Brush WarningSoft,
        Brush WarningBorder,
        Brush Success,
        Brush SuccessSoft,
        Brush SuccessBorder,
        Brush Accent,
        Brush AccentSoft,
        Brush AccentBorder,
        Brush SubtleCard,
        Brush Border,
        Brush TextSecondary,
        Brush Muted);

    private sealed class SubnetChoiceVm : INotifyPropertyChanged
    {
        private bool _isSelected;
        public string NetworkCidr { get; }
        public string CountText { get; }
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public SubnetChoiceVm(string networkCidr, string countText, bool isSelected)
        {
            NetworkCidr = networkCidr;
            CountText = countText;
            _isSelected = isSelected;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class LiveIpTileVm : INotifyPropertyChanged
    {
        private RealtimeTargetSnapshot? _lastSnap;
        private string _displayName = string.Empty;
        private string _department = string.Empty;
        private string _networkCidr = string.Empty;
        private bool _isWatchlisted;
        private string _rttText = "—";
        private string _healthStatus = "Chờ ping";
        private string _lossText = "—";
        private string _tooltipText = string.Empty;
        private Brush _statusFg = Brushes.Gray;
        private Brush _badgeBg = Brushes.Transparent;
        private Brush _cardBg = Brushes.Transparent;
        private Brush _cardBorder = Brushes.Gray;
        private Brush _kindBg = Brushes.Transparent;
        private Brush _kindFg = Brushes.Gray;
        private readonly Brush[] _sampleColors = CreateEmptyBars();

        private static Brush[] CreateEmptyBars()
        {
            var arr = new Brush[RealtimeSubnetMonitorService.MaxSamples];
            Array.Fill(arr, Brushes.Transparent);
            return arr;
        }

        public string IpAddress { get; }
        public ulong Ipv4SortKey { get; }
        public Guid? DeviceId { get; private set; }
        public RealtimeTargetKind TargetKind { get; private set; }
        public bool? IsOnline { get; private set; }
        public long? LastRttMs { get; private set; }
        public double PacketLossPercent { get; private set; }
        public Visibility StarVisibility => _isWatchlisted ? Visibility.Visible : Visibility.Collapsed;
        public bool IsWatchlisted => _isWatchlisted;
        public string Department => _department;
        public string NetworkCidr => _networkCidr;

        public string KindLabel => TargetKind switch
        {
            RealtimeTargetKind.AvailableIp => "Rảnh",
            RealtimeTargetKind.DirectLocal => "USB / Local",
            RealtimeTargetKind.InStorage => "Lưu kho",
            RealtimeTargetKind.Unassigned => "Chưa gán HS",
            _ => "Thiết bị"
        };

        public int HealthSortRank => HealthStatus switch
        {
            "IP rảnh đang có máy!" => 0,
            "USB đang Online LAN!" or "Lưu kho đang bật!" => 1,
            "Mất kết nối" => 2,
            "Chập chờn" => 3,
            "Suy hao" => 4,
            "Đang kiểm tra" => 5,
            "Chờ ping" => 6,
            "Rảnh (Tốt)" or "Rảnh · Chờ ping" or "USB / Local (Tốt)" or "USB · Chờ ping" or "Lưu kho (Tốt)" or "Lưu kho · Chờ ping" => 8,
            _ => 7
        };

        public string DisplayName { get => _displayName; private set => SetField(ref _displayName, value); }
        public string RttText { get => _rttText; private set => SetField(ref _rttText, value); }
        public string HealthStatus { get => _healthStatus; private set => SetField(ref _healthStatus, value); }
        public string LossText { get => _lossText; private set => SetField(ref _lossText, value); }
        public string TooltipText { get => _tooltipText; private set => SetField(ref _tooltipText, value); }
        public Brush StatusFg { get => _statusFg; private set => SetField(ref _statusFg, value); }
        public Brush BadgeBg { get => _badgeBg; private set => SetField(ref _badgeBg, value); }
        public Brush CardBg { get => _cardBg; private set => SetField(ref _cardBg, value); }
        public Brush CardBorder { get => _cardBorder; private set => SetField(ref _cardBorder, value); }
        public Brush KindBg { get => _kindBg; private set => SetField(ref _kindBg, value); }
        public Brush KindFg { get => _kindFg; private set => SetField(ref _kindFg, value); }
        public IReadOnlyList<Brush> SampleColors => _sampleColors;

        public LiveIpTileVm(RealtimeTarget target, ThemePaletteBrushes brushes)
        {
            IpAddress = target.IpAddress;
            Ipv4SortKey = Ipv4AddressSortKey.Calculate(target.IpAddress);
            UpdateMetadata(target, brushes);
            ApplyThemeBrushes(brushes);
        }

        public void UpdateMetadata(RealtimeTarget target, ThemePaletteBrushes brushes)
        {
            DeviceId = target.DeviceId;
            if (TargetKind != target.TargetKind)
            {
                TargetKind = target.TargetKind;
                OnPropertyChanged(nameof(KindLabel));
            }
            _networkCidr = target.NetworkCidr;
            _department = target.Department;
            if (_isWatchlisted != target.IsWatchlisted)
            {
                _isWatchlisted = target.IsWatchlisted;
                OnPropertyChanged(nameof(StarVisibility));
            }
            DisplayName = target.TargetKind == RealtimeTargetKind.AvailableIp
                ? "Địa chỉ IP trống"
                : string.IsNullOrWhiteSpace(target.Department)
                    ? target.Hostname
                    : $"{target.Hostname} · {target.Department}";
            ApplyThemeBrushes(brushes);
        }

        public void ApplySnapshot(RealtimeTargetSnapshot snap, ThemePaletteBrushes brushes)
        {
            _lastSnap = snap;
            if (TargetKind != snap.TargetKind)
            {
                TargetKind = snap.TargetKind;
                OnPropertyChanged(nameof(KindLabel));
            }
            IsOnline = snap.IsOnline;
            LastRttMs = snap.LastRttMs;
            PacketLossPercent = snap.PacketLossPercent;
            RttText = snap.IsOnline == true && snap.LastRttMs.HasValue
                ? $"{snap.LastRttMs.Value} ms"
                : snap.TargetKind == RealtimeTargetKind.AvailableIp
                    ? (snap.RecentSamples.Count > 0 ? "Trống" : "—")
                    : snap.TargetKind == RealtimeTargetKind.DirectLocal
                        ? (snap.RecentSamples.Count > 0 ? "USB" : "—")
                        : snap.TargetKind == RealtimeTargetKind.InStorage
                            ? (snap.RecentSamples.Count > 0 ? "Kho" : "—")
                            : (snap.IsOnline == false ? "T/O" : "—");
            HealthStatus = snap.HealthStatus;
            LossText = snap.TargetKind == RealtimeTargetKind.AvailableIp
                ? (snap.IsOnline == true ? "Nghi cắm lậu" : "Bình thường")
                : snap.TargetKind == RealtimeTargetKind.DirectLocal
                    ? (snap.IsOnline == true ? "Kiểm tra dây LAN" : "Bình thường")
                    : snap.TargetKind == RealtimeTargetKind.InStorage
                        ? (snap.IsOnline == true ? "Cần cập nhật user" : "Bình thường")
                        : (snap.RecentSamples.Count > 0 ? $"Loss {snap.PacketLossPercent:0.#}%" : "Chờ mẫu");
            string avgText = snap.AvgRttMs.HasValue ? $"{snap.AvgRttMs.Value} ms" : "—";
            TooltipText = $"{IpAddress} ({_networkCidr}) · [{KindLabel}]\n{DisplayName}\nTrạng thái: {snap.HealthStatus}\nRTT TB: {avgText} · Jitter: {snap.JitterMs:0.#} ms · Flap: {snap.FlapCount} · Mẫu: {snap.RecentSamples.Count}";
            ApplyThemeBrushes(brushes);
        }

        public void ApplyThemeBrushes(ThemePaletteBrushes b)
        {
            (KindBg, KindFg) = TargetKind switch
            {
                RealtimeTargetKind.AvailableIp or RealtimeTargetKind.DirectLocal or RealtimeTargetKind.InStorage => (b.SubtleCard, b.Muted),
                RealtimeTargetKind.Unassigned => (b.WarningSoft, b.Warning),
                _ => (b.AccentSoft, b.Accent)
            };

            if (_lastSnap is null)
            {
                StatusFg = b.Muted;
                BadgeBg = b.SubtleCard;
                CardBg = b.SubtleCard;
                CardBorder = b.Border;
                UpdateSampleBars(null, b);
                return;
            }

            (Brush fg, Brush bg, Brush border) = _lastSnap.HealthStatus switch
            {
                "IP rảnh đang có máy!" => (b.Danger, b.DangerSoft, b.DangerBorder),
                "USB đang Online LAN!" or "Lưu kho đang bật!" => (b.Warning, b.WarningSoft, b.WarningBorder),
                "Mất kết nối" => (b.Danger, b.DangerSoft, b.DangerBorder),
                "Chập chờn" or "Suy hao" or "Đang kiểm tra" => (b.Warning, b.WarningSoft, b.WarningBorder),
                "Ổn định" or "Ổn định (mới)" => (b.Success, b.SuccessSoft, b.Border),
                "Rảnh (Tốt)" or "Rảnh · Chờ ping" or "USB / Local (Tốt)" or "USB · Chờ ping" or "Lưu kho (Tốt)" or "Lưu kho · Chờ ping" => (b.Muted, b.SubtleCard, b.Border),
                _ => (b.Muted, b.SubtleCard, b.Border)
            };

            StatusFg = fg;
            BadgeBg = bg;
            CardBg = _lastSnap.HealthStatus is "Mất kết nối" or "Chập chờn" or "IP rảnh đang có máy!" or "USB đang Online LAN!" or "Lưu kho đang bật!" ? bg : b.SubtleCard;
            CardBorder = border;

            UpdateSampleBars(_lastSnap, b);
        }

        private void UpdateSampleBars(RealtimeTargetSnapshot? snap, ThemePaletteBrushes b)
        {
            bool changed = false;
            int count = snap?.RecentSamples.Count ?? 0;

            for (int i = 0; i < _sampleColors.Length; i++)
            {
                Brush next;
                if (snap is null || i >= count)
                {
                    next = Brushes.Transparent;
                }
                else
                {
                    PingSample s = snap.RecentSamples[i];
                    if (snap.TargetKind == RealtimeTargetKind.AvailableIp)
                    {
                        next = s.IsAlive ? b.Danger : b.Muted;
                    }
                    else if (snap.TargetKind is RealtimeTargetKind.DirectLocal or RealtimeTargetKind.InStorage)
                    {
                        next = s.IsAlive ? b.Warning : b.Muted;
                    }
                    else if (!s.IsAlive)
                    {
                        next = b.Danger;
                    }
                    else if (s.RttMs.HasValue && s.RttMs.Value >= 100)
                    {
                        next = b.Warning;
                    }
                    else
                    {
                        next = b.Success;
                    }
                }

                if (!ReferenceEquals(_sampleColors[i], next))
                {
                    _sampleColors[i] = next;
                    changed = true;
                }
            }

            if (changed)
            {
                OnPropertyChanged(nameof(SampleColors));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            OnPropertyChanged(name);
        }
    }

    private sealed record IncidentRowVm(
        string Category,
        string Title,
        string Detail,
        Guid? DeviceId,
        string? IpAddress,
        Brush CardBg,
        Brush CardBorder,
        Brush BadgeBg,
        Brush AccentFg,
        Visibility DismissVisibility,
        DateTime? DetectedAt);

    private sealed record UnknownDeviceVm(InventoryDevice Device, string Summary);

    private sealed record SubnetRowVm(
        string NetworkCidr,
        double UsagePercent,
        string UsageText,
        Brush BarFg,
        Brush RowBg,
        Brush RowBorder);

    private sealed class BatchObservableCollection<T> : ObservableCollection<T>
    {
        public void ReplaceAll(IEnumerable<T> items)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (T item in items) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
