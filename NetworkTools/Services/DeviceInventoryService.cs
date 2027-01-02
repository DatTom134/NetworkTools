using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed class DeviceInventoryService
{
    private static readonly object FileSync = new();
    private static readonly object BindingFileSync = new();
    private static readonly JsonSerializerOptions BindingJsonOptions = CreateBindingJsonOptions();
    private readonly string _filePath;
    private readonly string _bindingStateFilePath;

    public DeviceInventoryService(string? filePath = null, string? bindingStateFilePath = null)
    {
        string dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetworkTools");
        _filePath = filePath ?? Path.Combine(dataDirectory, "device-inventory.json");
        _bindingStateFilePath = bindingStateFilePath ?? Path.Combine(dataDirectory, "ip-mac-binding-state.json");
    }

    private static JsonSerializerOptions CreateBindingJsonOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public List<InventoryDevice> Load()
    {
        lock (FileSync)
        {
            return LoadUnsafe();
        }
    }

    /// <summary>Trả về dấu phiên bản file để các trang tránh nạp lại toàn bộ JSON nếu dữ liệu không đổi.</summary>
    public string GetStorageStamp()
    {
        lock (FileSync)
        {
            try
            {
                var fileInfo = new FileInfo(_filePath);
                fileInfo.Refresh();
                return fileInfo.Exists
                    ? $"{fileInfo.Length}:{fileInfo.LastWriteTimeUtc.Ticks}"
                    : "missing";
            }
            catch
            {
                return "unavailable";
            }
        }
    }

    private List<InventoryDevice> LoadUnsafe(bool throwOnCorrupt = false)
    {
        try
        {
            if (!File.Exists(_filePath)) return new List<InventoryDevice>();
            string rawText = File.ReadAllText(_filePath);
            string json = LocalDataProtectionService.UnprotectOrPlaintext(rawText);
            List<InventoryDevice> loaded = JsonSerializer.Deserialize<List<InventoryDevice>>(json) ?? new();
            foreach (InventoryDevice item in loaded)
            {
                if (string.Equals(item.AllocationState?.Trim(), "Đã thu hồi", StringComparison.OrdinalIgnoreCase))
                {
                    item.AllocationState = "Rảnh (Available)";
                }

                if (string.IsNullOrWhiteSpace(item.Department))
                {
                    item.Department = DepartmentService.DefaultLabel;
                }
            }

            return loaded;
        }
        catch (Exception ex)
        {
            if (throwOnCorrupt)
            {
                throw new InvalidDataException(
                    $"Không thể đọc hoặc phân tích tệp danh mục hiện có ({_filePath}). Đã hủy thao tác ghi đè để bảo vệ dữ liệu.",
                    ex);
            }
            return new List<InventoryDevice>();
        }
    }

    public void Save(IEnumerable<InventoryDevice> devices)
    {
        lock (FileSync)
        {
            SaveUnsafe(devices);
        }
    }

    /// <summary>
    /// Hợp nhất an toàn theo từng trường (delta so với baseline) lên bản mới nhất trên đĩa,
    /// tránh ghi đè mất thông tin hồ sơ khi nhiều trang hoặc tác vụ Ping/Scan chạy song song.
    /// </summary>
    public List<InventoryDevice> SaveMerged(IReadOnlyList<InventoryDevice> baseline, IReadOnlyList<InventoryDevice> current)
    {
        lock (FileSync)
        {
            List<InventoryDevice> diskDevices = LoadUnsafe(throwOnCorrupt: true);
            if (baseline.Count == 0 && diskDevices.Count == 0)
            {
                SaveUnsafe(current);
                return current.ToList();
            }

            var baselineMap = baseline
                .Where(d => d.DeviceId != Guid.Empty)
                .GroupBy(d => d.DeviceId)
                .ToDictionary(g => g.Key, g => g.First());

            var currentIds = current
                .Where(d => d.DeviceId != Guid.Empty)
                .Select(d => d.DeviceId)
                .ToHashSet();

            // 1. Xóa các thiết bị có trong baseline nhưng đã bị người dùng xóa khỏi current
            var deletedIds = baselineMap.Keys.Where(id => !currentIds.Contains(id)).ToHashSet();
            if (deletedIds.Count > 0)
            {
                diskDevices.RemoveAll(d => deletedIds.Contains(d.DeviceId));
            }

            var diskMap = diskDevices
                .Where(d => d.DeviceId != Guid.Empty)
                .GroupBy(d => d.DeviceId)
                .ToDictionary(g => g.Key, g => g.First());

            // 2. Áp dụng chỉ các trường thay đổi so với baseline lên bản mới nhất trên đĩa
            foreach (InventoryDevice cur in current)
            {
                if (cur.DeviceId == Guid.Empty) continue;

                if (baselineMap.TryGetValue(cur.DeviceId, out InventoryDevice? baseDev))
                {
                    if (diskMap.TryGetValue(cur.DeviceId, out InventoryDevice? diskDev))
                    {
                        ApplyChangedFields(baseDev, cur, diskDev);
                    }
                }
                else if (!diskMap.ContainsKey(cur.DeviceId))
                {
                    diskDevices.Add(cur);
                    diskMap[cur.DeviceId] = cur;
                }
            }

            SaveUnsafe(diskDevices);
            return diskDevices;
        }
    }

    private void SaveUnsafe(IEnumerable<InventoryDevice> devices)
    {
        string? directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        string json = JsonSerializer.Serialize(devices.OrderBy(x => x.Ipv4SortKey).ToList(), new JsonSerializerOptions { WriteIndented = true });
        string protectedContent = LocalDataProtectionService.ProtectText(json);
        string tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, protectedContent);
        File.Move(tempPath, _filePath, true);
    }

    private static void ApplyChangedFields(InventoryDevice baseline, InventoryDevice current, InventoryDevice target)
    {
        if (!string.Equals(baseline.AssetTag, current.AssetTag, StringComparison.Ordinal)) target.AssetTag = current.AssetTag;
        if (!string.Equals(baseline.Owner, current.Owner, StringComparison.Ordinal)) target.Owner = current.Owner;
        if (!string.Equals(baseline.Department, current.Department, StringComparison.Ordinal)) target.Department = current.Department;
        if (!string.Equals(baseline.AllocationState, current.AllocationState, StringComparison.Ordinal)) target.AllocationState = current.AllocationState;
        if (baseline.IsWatchlisted != current.IsWatchlisted) target.IsWatchlisted = current.IsWatchlisted;
        if (!string.Equals(baseline.IpAddress, current.IpAddress, StringComparison.Ordinal)) target.IpAddress = current.IpAddress;
        if (!string.Equals(baseline.Hostname, current.Hostname, StringComparison.Ordinal)) target.Hostname = current.Hostname;
        if (!string.Equals(baseline.MacAddress, current.MacAddress, StringComparison.Ordinal)) target.MacAddress = current.MacAddress;
        if (!string.Equals(baseline.Manufacturer, current.Manufacturer, StringComparison.Ordinal)) target.Manufacturer = current.Manufacturer;
        if (!string.Equals(baseline.DeviceType, current.DeviceType, StringComparison.Ordinal)) target.DeviceType = current.DeviceType;
        if (!string.Equals(baseline.DeviceTypeId, current.DeviceTypeId, StringComparison.Ordinal)) target.DeviceTypeId = current.DeviceTypeId;
        if (!string.Equals(baseline.OpenTcpPorts, current.OpenTcpPorts, StringComparison.Ordinal)) target.OpenTcpPorts = current.OpenTcpPorts;
        if (baseline.TcpRefusedPortCount != current.TcpRefusedPortCount) target.TcpRefusedPortCount = current.TcpRefusedPortCount;
        if (baseline.Status != current.Status) target.Status = current.Status;
        if (baseline.PingMs != current.PingMs) target.PingMs = current.PingMs;
        if (baseline.LastSeen != current.LastSeen) target.LastSeen = current.LastSeen;
        if (baseline.FirstSeen != current.FirstSeen) target.FirstSeen = current.FirstSeen;
        if (!string.Equals(baseline.Notes, current.Notes, StringComparison.Ordinal)) target.Notes = current.Notes;
        if (!string.Equals(baseline.NetworkCidr, current.NetworkCidr, StringComparison.Ordinal)) target.NetworkCidr = current.NetworkCidr;
        if (!string.Equals(baseline.Location, current.Location, StringComparison.Ordinal)) target.Location = current.Location;
        if (baseline.LastProbeAt != current.LastProbeAt) target.LastProbeAt = current.LastProbeAt;
        if (!string.Equals(baseline.LastProbeMethod, current.LastProbeMethod, StringComparison.Ordinal)) target.LastProbeMethod = current.LastProbeMethod;
        if (!string.Equals(baseline.LastProbeSummary, current.LastProbeSummary, StringComparison.Ordinal)) target.LastProbeSummary = current.LastProbeSummary;
        if (!string.Equals(baseline.LastStatusReason, current.LastStatusReason, StringComparison.Ordinal)) target.LastStatusReason = current.LastStatusReason;

        if (!(baseline.AttachedComponents ?? new()).SequenceEqual(current.AttachedComponents ?? new(), StringComparer.Ordinal))
        {
            target.AttachedComponents = new List<string>(current.AttachedComponents ?? new List<string>());
        }

        if (!(baseline.AdditionalIps ?? new()).SequenceEqual(current.AdditionalIps ?? new(), StringComparer.OrdinalIgnoreCase))
        {
            target.AdditionalIps = new List<string>(current.AdditionalIps ?? new List<string>());
        }

        if (!HardwareProfile.AreEqual(baseline.Hardware, current.Hardware))
        {
            target.Hardware = current.Hardware?.HasAnyData == true ? current.Hardware.Clone() : null;
        }
        if (baseline.StorageAlertDismissedForSeenAt != current.StorageAlertDismissedForSeenAt)
        {
            target.StorageAlertDismissedForSeenAt = current.StorageAlertDismissedForSeenAt;
        }

        var baseAttrs = baseline.CustomAttributes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var curAttrs = current.CustomAttributes ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool attrsEqual = baseAttrs.Count == curAttrs.Count &&
                          baseAttrs.All(kv => curAttrs.TryGetValue(kv.Key, out string? v) && string.Equals(kv.Value, v, StringComparison.Ordinal));
        if (!attrsEqual)
        {
            target.CustomAttributes = new Dictionary<string, string>(curAttrs, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Đối chiếu một snapshot scan trong phạm vi subnet/VLAN và lưu trạng thái cùng nhật ký nguyên tử.
    /// CurrentBindings có một bản ghi cho mỗi cặp IP–MAC để giữ được tất cả thành viên của xung đột.
    /// </summary>
    public IpMacBindingState ProcessScanResults(
        IEnumerable<ScanObservation> observations,
        string vlanOrSubnet,
        DateTime scanTimestampUtc,
        bool isCompleteSnapshot = true)
    {
        ArgumentNullException.ThrowIfNull(observations);
        string scope = NormalizeScope(vlanOrSubnet);
        DateTime scanTime = NormalizeUtc(scanTimestampUtc);
        List<ScanObservation> normalizedObservations = NormalizeObservations(observations, scope, scanTime);

        lock (BindingFileSync)
        {
            IpMacBindingState state = LoadBindingStateUnsafe();
            var bindingsByPair = state.CurrentBindings.ToDictionary(
                binding => BuildPairKey(binding.VlanOrSubnet, binding.IpAddress, binding.MacAddress),
                StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<CurrentBinding>> bindingsByIp = BuildBindingIndex(
                state.CurrentBindings, binding => BuildIpKey(binding.VlanOrSubnet, binding.IpAddress));
            Dictionary<string, List<CurrentBinding>> bindingsByMac = BuildBindingIndex(
                state.CurrentBindings, binding => BuildMacKey(binding.VlanOrSubnet, binding.MacAddress));
            HashSet<string> observedPairs = normalizedObservations
                .Select(observation => BuildPairKey(scope, observation.IpAddress, observation.MacAddress))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (IGrouping<string, ScanObservation> ipGroup in normalizedObservations
                         .GroupBy(observation => BuildIpKey(scope, observation.IpAddress)))
            {
                ScanObservation[] group = ipGroup
                    .OrderBy(observation => observation.MacAddress, StringComparer.Ordinal)
                    .ToArray();

                if (group.Length > 1)
                {
                    ProcessConflictGroup(
                        state,
                        group,
                        scope,
                        scanTime,
                        bindingsByPair,
                        bindingsByIp,
                        bindingsByMac);
                    continue;
                }

                ProcessSingleBinding(
                    state,
                    group[0],
                    scope,
                    scanTime,
                    observedPairs,
                    bindingsByPair,
                    bindingsByIp,
                    bindingsByMac);
            }

            if (isCompleteSnapshot)
            {
                foreach (CurrentBinding binding in state.CurrentBindings)
                {
                    if (string.Equals(binding.VlanOrSubnet, scope, StringComparison.OrdinalIgnoreCase) &&
                        !observedPairs.Contains(BuildPairKey(scope, binding.IpAddress, binding.MacAddress)))
                    {
                        binding.Status = BindingStatus.Stale;
                    }
                }
            }

            state.CurrentBindings = state.CurrentBindings
                .OrderBy(binding => binding.VlanOrSubnet, StringComparer.OrdinalIgnoreCase)
                .ThenBy(binding => binding.IpAddress, StringComparer.Ordinal)
                .ThenBy(binding => binding.MacAddress, StringComparer.Ordinal)
                .ToList();
            SaveBindingStateUnsafe(state);
            return CloneBindingState(state);
        }
    }

    public IpMacBindingState LoadBindingState()
    {
        lock (BindingFileSync)
        {
            return CloneBindingState(LoadBindingStateUnsafe());
        }
    }

    private IpMacBindingState LoadBindingStateUnsafe()
    {
        if (!File.Exists(_bindingStateFilePath))
        {
            return new IpMacBindingState();
        }

        string rawBinding = File.ReadAllText(_bindingStateFilePath);
        string bindingJson = LocalDataProtectionService.UnprotectOrPlaintext(rawBinding);
        IpMacBindingState? state = JsonSerializer.Deserialize<IpMacBindingState>(
            bindingJson, BindingJsonOptions);
        if (state is null)
        {
            throw new InvalidDataException("Tệp trạng thái IP–MAC không chứa dữ liệu hợp lệ.");
        }

        state.CurrentBindings ??= new List<CurrentBinding>();
        state.ChangeLogs ??= new List<IpMacChangeLog>();
        return state;
    }

    private void SaveBindingStateUnsafe(IpMacBindingState state)
    {
        string? directory = Path.GetDirectoryName(_bindingStateFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryPath = _bindingStateFilePath + ".tmp";
        string json = JsonSerializer.Serialize(state, BindingJsonOptions);
        File.WriteAllText(temporaryPath, LocalDataProtectionService.ProtectText(json));
        File.Move(temporaryPath, _bindingStateFilePath, overwrite: true);
    }

    private static List<ScanObservation> NormalizeObservations(
        IEnumerable<ScanObservation> observations,
        string scope,
        DateTime scanTime)
    {
        var distinct = new Dictionary<string, ScanObservation>(StringComparer.OrdinalIgnoreCase);
        foreach (ScanObservation observation in observations)
        {
            ArgumentNullException.ThrowIfNull(observation);
            if (!TryNormalizeMac(observation.MacAddress, out string macAddress))
            {
                continue;
            }

            if (!IPAddress.TryParse(observation.IpAddress?.Trim(), out IPAddress? address))
            {
                throw new ArgumentException($"Địa chỉ IP '{observation.IpAddress}' không hợp lệ.", nameof(observations));
            }

            string observationScope = NormalizeScope(observation.VlanOrSubnet);
            if (!string.Equals(observationScope, scope, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Mọi quan sát trong một lượt xử lý phải thuộc cùng VLAN/subnet.", nameof(observations));
            }

            if (string.IsNullOrWhiteSpace(observation.EvidenceSource))
            {
                throw new ArgumentException("Nguồn bằng chứng không được để trống.", nameof(observations));
            }

            DateTime observedAt = observation.ObservedAt == default
                ? scanTime
                : NormalizeUtc(observation.ObservedAt);
            if (observedAt != scanTime)
            {
                throw new ArgumentException("Mọi quan sát trong một lượt xử lý phải có cùng thời điểm quét UTC.", nameof(observations));
            }

            var normalized = new ScanObservation
            {
                IpAddress = address.ToString(),
                MacAddress = macAddress,
                VlanOrSubnet = scope,
                ObservedAt = observedAt,
                EvidenceSource = observation.EvidenceSource.Trim()
            };
            distinct.TryAdd(BuildPairKey(scope, normalized.IpAddress, normalized.MacAddress), normalized);
        }

        return distinct.Values.ToList();
    }

    private static void ProcessConflictGroup(
        IpMacBindingState state,
        IReadOnlyList<ScanObservation> observations,
        string scope,
        DateTime scanTime,
        IDictionary<string, CurrentBinding> bindingsByPair,
        IDictionary<string, List<CurrentBinding>> bindingsByIp,
        IDictionary<string, List<CurrentBinding>> bindingsByMac)
    {
        string ipAddress = observations[0].IpAddress;
        string ipKey = BuildIpKey(scope, ipAddress);
        HashSet<string> observedMacs = observations
            .Select(observation => observation.MacAddress)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> previouslyConflictingMacs = bindingsByIp.TryGetValue(ipKey, out List<CurrentBinding>? atIp)
            ? atIp.Where(binding => binding.Status == BindingStatus.Conflict)
                .Select(binding => binding.MacAddress)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (ScanObservation observation in observations)
        {
            CurrentBinding binding = GetOrCreateBinding(
                state,
                observation,
                scope,
                scanTime,
                bindingsByPair,
                bindingsByIp,
                bindingsByMac);
            binding.LastSeenAt = scanTime;
            binding.EvidenceSource = observation.EvidenceSource;
            binding.Status = BindingStatus.Conflict;
        }

        if (!observedMacs.SetEquals(previouslyConflictingMacs))
        {
            state.ChangeLogs.Add(new IpMacChangeLog
            {
                DetectedAt = scanTime,
                VlanOrSubnet = scope,
                EventType = ChangeEventType.IP_CONFLICT,
                IpAddress = ipAddress,
                MacAddress = string.Join(",", observedMacs.OrderBy(mac => mac, StringComparer.Ordinal)),
                EvidenceSource = string.Join(",",
                    observations.Select(observation => observation.EvidenceSource)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(source => source, StringComparer.OrdinalIgnoreCase)),
                Details = "Phát hiện nhiều MAC cùng giữ một IP trong cùng lượt quét."
            });
        }
    }

    private static void ProcessSingleBinding(
        IpMacBindingState state,
        ScanObservation observation,
        string scope,
        DateTime scanTime,
        ISet<string> observedPairs,
        IDictionary<string, CurrentBinding> bindingsByPair,
        IDictionary<string, List<CurrentBinding>> bindingsByIp,
        IDictionary<string, List<CurrentBinding>> bindingsByMac)
    {
        string pairKey = BuildPairKey(scope, observation.IpAddress, observation.MacAddress);
        if (bindingsByPair.TryGetValue(pairKey, out CurrentBinding? exactBinding))
        {
            exactBinding.LastSeenAt = scanTime;
            exactBinding.EvidenceSource = observation.EvidenceSource;
            exactBinding.Status = BindingStatus.Active;
            return;
        }

        CurrentBinding? existingAtIp = bindingsByIp.TryGetValue(
                BuildIpKey(scope, observation.IpAddress), out List<CurrentBinding>? atIp)
            ? atIp.Where(binding => !string.Equals(
                    binding.MacAddress, observation.MacAddress, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(binding => binding.Status is BindingStatus.Active or BindingStatus.Conflict)
                .ThenByDescending(binding => binding.LastSeenAt)
                .FirstOrDefault()
            : null;

        if (existingAtIp is not null)
        {
            state.ChangeLogs.Add(new IpMacChangeLog
            {
                DetectedAt = scanTime,
                VlanOrSubnet = scope,
                EventType = ChangeEventType.MAC_CHANGED,
                IpAddress = observation.IpAddress,
                PreviousIpAddress = observation.IpAddress,
                MacAddress = observation.MacAddress,
                PreviousMacAddress = existingAtIp.MacAddress,
                EvidenceSource = observation.EvidenceSource,
                Details = "Địa chỉ MAC quan sát được tại IP này đã thay đổi."
            });
        }
        else
        {
            CurrentBinding? existingAtMac = bindingsByMac.TryGetValue(
                    BuildMacKey(scope, observation.MacAddress), out List<CurrentBinding>? atMac)
                ? atMac.Where(binding => !string.Equals(
                        binding.IpAddress, observation.IpAddress, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(binding => binding.LastSeenAt)
                    .FirstOrDefault(binding => !observedPairs.Contains(
                        BuildPairKey(scope, binding.IpAddress, observation.MacAddress)))
                : null;

            if (existingAtMac is not null)
            {
                state.ChangeLogs.Add(new IpMacChangeLog
                {
                    DetectedAt = scanTime,
                    VlanOrSubnet = scope,
                    EventType = ChangeEventType.IP_CHANGED,
                    IpAddress = observation.IpAddress,
                    PreviousIpAddress = existingAtMac.IpAddress,
                    MacAddress = observation.MacAddress,
                    PreviousMacAddress = observation.MacAddress,
                    EvidenceSource = observation.EvidenceSource,
                    Details = "Địa chỉ IP được sử dụng bởi MAC này đã thay đổi."
                });
            }
            else
            {
                state.ChangeLogs.Add(new IpMacChangeLog
                {
                    DetectedAt = scanTime,
                    VlanOrSubnet = scope,
                    EventType = ChangeEventType.NEW_BINDING,
                    IpAddress = observation.IpAddress,
                    MacAddress = observation.MacAddress,
                    EvidenceSource = observation.EvidenceSource,
                    Details = string.Empty
                });
            }
        }

        GetOrCreateBinding(
            state,
            observation,
            scope,
            scanTime,
            bindingsByPair,
            bindingsByIp,
            bindingsByMac);
    }

    private static CurrentBinding GetOrCreateBinding(
        IpMacBindingState state,
        ScanObservation observation,
        string scope,
        DateTime scanTime,
        IDictionary<string, CurrentBinding> bindingsByPair,
        IDictionary<string, List<CurrentBinding>> bindingsByIp,
        IDictionary<string, List<CurrentBinding>> bindingsByMac)
    {
        string pairKey = BuildPairKey(scope, observation.IpAddress, observation.MacAddress);
        if (bindingsByPair.TryGetValue(pairKey, out CurrentBinding? existing))
        {
            return existing;
        }

        var binding = new CurrentBinding
        {
            VlanOrSubnet = scope,
            IpAddress = observation.IpAddress,
            MacAddress = observation.MacAddress,
            ChangedSince = scanTime,
            LastSeenAt = scanTime,
            EvidenceSource = observation.EvidenceSource,
            Status = BindingStatus.Active
        };
        state.CurrentBindings.Add(binding);
        bindingsByPair.Add(pairKey, binding);
        AddToIndex(bindingsByIp, BuildIpKey(scope, observation.IpAddress), binding);
        AddToIndex(bindingsByMac, BuildMacKey(scope, observation.MacAddress), binding);
        return binding;
    }

    private static Dictionary<string, List<CurrentBinding>> BuildBindingIndex(
        IEnumerable<CurrentBinding> bindings,
        Func<CurrentBinding, string> keySelector)
    {
        var index = new Dictionary<string, List<CurrentBinding>>(StringComparer.OrdinalIgnoreCase);
        foreach (CurrentBinding binding in bindings)
        {
            AddToIndex(index, keySelector(binding), binding);
        }

        return index;
    }

    private static void AddToIndex(
        IDictionary<string, List<CurrentBinding>> index,
        string key,
        CurrentBinding binding)
    {
        if (!index.TryGetValue(key, out List<CurrentBinding>? values))
        {
            values = new List<CurrentBinding>();
            index.Add(key, values);
        }

        values.Add(binding);
    }

    private static bool TryNormalizeMac(string? macAddress, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(macAddress))
        {
            return false;
        }

        string compact = macAddress.Trim()
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal);
        if (compact.Length != 12 || compact.Any(character => !Uri.IsHexDigit(character)))
        {
            return false;
        }

        compact = compact.ToUpperInvariant();
        byte firstOctet = byte.Parse(compact[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (compact.All(character => character == '0') ||
            compact.All(character => character == 'F') ||
            (firstOctet & 1) != 0)
        {
            return false;
        }

        normalized = string.Join(":", Enumerable.Range(0, 6)
            .Select(index => compact.Substring(index * 2, 2)));
        return true;
    }

    private static string NormalizeScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            throw new ArgumentException("VLAN/subnet không được để trống.", nameof(scope));
        }

        return scope.Trim();
    }

    private static DateTime NormalizeUtc(DateTime timestamp) => timestamp.Kind switch
    {
        DateTimeKind.Utc => timestamp,
        DateTimeKind.Local => timestamp.ToUniversalTime(),
        _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
    };

    private static string BuildIpKey(string scope, string ipAddress) =>
        $"{scope.ToUpperInvariant()}\0{ipAddress}";

    private static string BuildMacKey(string scope, string macAddress) =>
        $"{scope.ToUpperInvariant()}\0{macAddress}";

    private static string BuildPairKey(string scope, string ipAddress, string macAddress) =>
        $"{scope.ToUpperInvariant()}\0{ipAddress}\0{macAddress}";

    private static IpMacBindingState CloneBindingState(IpMacBindingState state) => new()
    {
        CurrentBindings = state.CurrentBindings.Select(binding => new CurrentBinding
        {
            Id = binding.Id,
            VlanOrSubnet = binding.VlanOrSubnet,
            IpAddress = binding.IpAddress,
            MacAddress = binding.MacAddress,
            ChangedSince = binding.ChangedSince,
            LastSeenAt = binding.LastSeenAt,
            EvidenceSource = binding.EvidenceSource,
            Status = binding.Status
        }).ToList(),
        ChangeLogs = state.ChangeLogs.Select(log => new IpMacChangeLog
        {
            LogId = log.LogId,
            DetectedAt = log.DetectedAt,
            VlanOrSubnet = log.VlanOrSubnet,
            EventType = log.EventType,
            IpAddress = log.IpAddress,
            PreviousIpAddress = log.PreviousIpAddress,
            MacAddress = log.MacAddress,
            PreviousMacAddress = log.PreviousMacAddress,
            EvidenceSource = log.EvidenceSource,
            Details = log.Details
        }).ToList()
    };

    public static void MergeScanResults(
        IList<InventoryDevice> inventory,
        IEnumerable<HostScanResult> scanResults,
        string? scanCidr = null)
    {
        // Xây chỉ mục một lần để hợp nhất dữ liệu scan tuyến tính theo số thiết bị (gồm cả IP phụ).
        var byIp = new Dictionary<string, InventoryDevice>(inventory.Count, StringComparer.OrdinalIgnoreCase);
        foreach (InventoryDevice device in inventory)
        {
            if (!string.IsNullOrWhiteSpace(device.IpAddress) && device.IpAddress != "—")
            {
                byIp[device.IpAddress] = device;
            }
        }
        foreach (InventoryDevice device in inventory)
        {
            foreach (string extraIp in device.AdditionalIps)
            {
                if (!string.IsNullOrWhiteSpace(extraIp) && extraIp != "—" && !byIp.ContainsKey(extraIp))
                {
                    byIp[extraIp] = device;
                }
            }
        }

        DateTime now = DateTime.Now;
        foreach (HostScanResult result in scanResults)
        {
            bool tcpResponded = result.TcpRespondedCount > 0 || result.OpenPortCount > 0;
            bool probeFailed = string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase) ||
                (result.PortsScanned && result.TcpRespondedCount == 0 &&
                 result.TcpProbeErrorCount > 0);
            string observedStatus = result.IsAlive
                ? "IcmpOnline"
                : result.OpenPortCount > 0
                    ? "TcpOpen"
                    : tcpResponded
                        ? "TcpRefused"
                        : probeFailed ? "Chưa xác minh" : "Không phản hồi";
            string probeMethod = result.PortsScanned ? "ICMP + TCP" : "ICMP";
            string reason = BuildStatusReason(result, tcpResponded);

            string cleanHostname = Clean(result.Hostname);
            string cleanMac = CleanMac(result.MacAddress);
            bool hasLiveEvidence = result.IsAlive ||
                result.OpenPortCount > 0 ||
                tcpResponded ||
                cleanMac != "—" ||
                (cleanHostname != "—" && !string.IsNullOrWhiteSpace(cleanHostname));

            if (string.IsNullOrWhiteSpace(result.IpAddress)) continue;
            if (!byIp.TryGetValue(result.IpAddress, out InventoryDevice? existing))
            {
                if (!hasLiveEvidence)
                {
                    // Không tạo bản ghi rác trong danh mục cho các IP chết/chưa từng gán thiết bị.
                    continue;
                }

                existing = new InventoryDevice
                {
                    IpAddress = result.IpAddress,
                    Hostname = cleanHostname,
                    MacAddress = cleanMac,
                    Manufacturer = Clean(result.Manufacturer),
                    AllocationState = "Đang sử dụng",
                    OpenTcpPorts = result.PortsScanned ? Clean(result.OpenTcpPorts) : "Not scanned",
                    TcpRefusedPortCount = result.PortsScanned
                        ? Math.Max(0, result.TcpRespondedCount - result.OpenPortCount)
                        : null,
                    Status = observedStatus,
                    PingMs = result.RoundtripTimeMs,
                    FirstSeen = now,
                    LastSeen = result.IsAlive || result.OpenPortCount > 0 ? now : DateTime.MinValue,
                    NetworkCidr = scanCidr?.Trim() ?? string.Empty,
                    LastProbeAt = now,
                    LastProbeMethod = probeMethod,
                    LastProbeSummary = string.IsNullOrWhiteSpace(result.Details) ? result.Status : result.Details,
                    LastStatusReason = reason
                };
                inventory.Add(existing);
                byIp[result.IpAddress] = existing;
                continue;
            }

            // Bảo toàn trạng thái "Rảnh (Available)" khi quét lại (không tự động chuyển về "Đang sử dụng").
            string preservedAllocationState = string.Equals(existing.AllocationState?.Trim(), "Đã thu hồi", StringComparison.OrdinalIgnoreCase)
                ? "Rảnh (Available)"
                : existing.AllocationState ?? "Đang sử dụng";

            bool isPrimaryIp = string.Equals(existing.IpAddress?.Trim(), result.IpAddress?.Trim(), StringComparison.OrdinalIgnoreCase);
            bool existingHasRealMac = MacAddressHelper.IsRealMac(existing.MacAddress);
            bool isAvailableIp = string.Equals(preservedAllocationState.Trim(), DeviceDeletionHelper.AvailableState, StringComparison.OrdinalIgnoreCase);

            existing.Hostname = Prefer(result.Hostname, existing.Hostname);
            if (isAvailableIp && !MacAddressHelper.IsRealMac(result.MacAddress) && !result.IsAlive && !tcpResponded)
            {
                existing.MacAddress = "—";
                existing.Manufacturer = "—";
            }
            else if (isPrimaryIp || !existingHasRealMac)
            {
                existing.MacAddress = PreferMac(result.MacAddress, existing.MacAddress);
            }
            if (!(isAvailableIp && !MacAddressHelper.IsRealMac(result.MacAddress) && !result.IsAlive && !tcpResponded))
            {
                existing.Manufacturer = Prefer(result.Manufacturer, existing.Manufacturer);
            }
            existing.AllocationState = string.IsNullOrWhiteSpace(preservedAllocationState) ? "Đang sử dụng" : preservedAllocationState;
            existing.OpenTcpPorts = result.PortsScanned ? Clean(result.OpenTcpPorts) : "Not scanned";
            existing.TcpRefusedPortCount = result.PortsScanned
                ? Math.Max(0, result.TcpRespondedCount - result.OpenPortCount)
                : null;
            existing.Status = observedStatus;
            existing.PingMs = result.RoundtripTimeMs;
            if (result.IsAlive || result.OpenPortCount > 0) existing.LastSeen = now;
            existing.LastProbeAt = now;
            existing.LastProbeMethod = probeMethod;
            existing.LastProbeSummary = string.IsNullOrWhiteSpace(result.Details) ? result.Status : result.Details;
            existing.LastStatusReason = reason;
            if (!string.IsNullOrWhiteSpace(scanCidr))
            {
                existing.NetworkCidr = scanCidr.Trim();
            }
        }
    }

    private static string BuildStatusReason(HostScanResult result, bool tcpResponded)
    {
        if (string.Equals(result.Status, "Error", StringComparison.OrdinalIgnoreCase) && !result.IsAlive && !tcpResponded)
        {
            return $"Không thể hoàn tất phép kiểm tra cho IP này: {result.Details}. Trạng thái được để Chưa xác minh, không kết luận thiết bị offline.";
        }

        if (result.IsAlive)
        {
            string pingEvidence = result.RoundtripTimeMs.HasValue
                ? $"ICMP Echo Reply thành công ({result.RoundtripTimeMs.Value} ms)."
                : "ICMP Echo Reply thành công.";
            int refusedCount = Math.Max(0, result.TcpRespondedCount - result.OpenPortCount);
            if (result.OpenPortCount > 0)
            {
                string refusedNote = refusedCount > 0 ? $" Có thêm {refusedCount} port từ chối/RST." : string.Empty;
                return pingEvidence + $" Đã xác nhận TCP handshake mở trên {result.OpenPortCount} port: {result.OpenTcpPorts}.{refusedNote}";
            }
            if (refusedCount > 0)
            {
                return pingEvidence + $" TCP chủ động từ chối {refusedCount} port (RST/Connection refused); chưa có port mở.";
            }
            if (result.PortsScanned && result.TcpProbeErrorCount > 0)
            {
                return pingEvidence + $" ICMP vẫn xác nhận thiết bị phản hồi; {result.TcpProbeErrorCount} phép thử TCP gặp lỗi, {result.TcpTimeoutCount} phép thử timeout.";
            }
            return result.PortsScanned
                ? pingEvidence + " Các TCP port đã chọn không có handshake mở thành công; điều này không làm thiết bị thành offline."
                : pingEvidence;
        }

        if (tcpResponded && result.OpenPortCount > 0)
        {
            int refusedCount = Math.Max(0, result.TcpRespondedCount - result.OpenPortCount);
            string refusedNote = refusedCount > 0 ? $" Có thêm {refusedCount} port từ chối/RST." : string.Empty;
            return $"ICMP không phản hồi; đã xác nhận TCP handshake thành công trên {result.OpenPortCount} port: {result.OpenTcpPorts}.{refusedNote}";
        }

        if (tcpResponded)
        {
            return $"ICMP không phản hồi; {result.TcpRespondedCount} port chủ động từ chối kết nối TCP (Connection refused/RST). Điều này cho biết endpoint hoặc firewall/proxy có phản hồi từ chối tại IP, nhưng không xác nhận chắc chắn máy đích đang hoạt động; không có dịch vụ mở được xác nhận.";
        }

        if (result.PortsScanned && result.TcpProbeErrorCount > 0)
        {
            return $"ICMP không phản hồi; {result.TcpProbeErrorCount} phép thử TCP gặp lỗi mạng/DNS/kiểm tra và {result.TcpTimeoutCount} phép thử timeout. Chưa đủ bằng chứng để kết luận thiết bị không hoạt động.";
        }

        if (result.PortsScanned)
        {
            return $"ICMP không phản hồi và {result.TcpTimeoutCount} phép thử TCP không nhận được phản hồi trong timeout. Firewall/ACL hoặc đường truyền có thể lọc gói; không thể kết luận thiết bị đã tắt.";
        }

        return "ICMP không phản hồi; TCP chưa được kiểm tra. Có thể thiết bị chặn ICMP hoặc không sẵn sàng tại thời điểm kiểm tra.";
    }

    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value) || value is "Not scanned" ? "—" : value;
    private static string CleanMac(string? value) => MacAddressHelper.IsRealMac(value) ? value!.Trim() : "—";
    private static string Prefer(string? incoming, string existing) => string.IsNullOrWhiteSpace(incoming) || incoming is "—" or "Not scanned" ? existing : incoming;
    private static string PreferMac(string? incoming, string existing)
    {
        if (MacAddressHelper.IsRealMac(incoming))
        {
            return incoming!.Trim();
        }
        return MacAddressHelper.IsRealMac(existing) ? existing : "—";
    }
}
