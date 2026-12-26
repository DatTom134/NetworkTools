using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NetworkTools.Models;
using NetworkTools.Services;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace NetworkTools.Tests;

[TestClass]
public sealed class DeviceInventoryServiceBindingTests
{
    private const string Scope = "192.168.10.0/24";
    private const string MacA = "AA:BB:CC:DD:EE:01";
    private const string MacB = "AA:BB:CC:DD:EE:02";
    private const string MacC = "AA:BB:CC:DD:EE:03";
    private string _tempDirectory = string.Empty;
    private string _bindingStatePath = string.Empty;
    private DeviceInventoryService _service = null!;

    [TestInitialize]
    public void Initialize()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "NetworkToolsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _bindingStatePath = Path.Combine(_tempDirectory, "bindings.json");
        _service = new DeviceInventoryService(
            filePath: Path.Combine(_tempDirectory, "inventory.json"),
            bindingStateFilePath: _bindingStatePath);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [TestMethod]
    public void RepeatedScan_PreservesChangedSince_AndDoesNotAddLog()
    {
        DateTime changedSince = Utc(2026, 1, 1);
        SeedBinding("192.168.10.20", MacA, changedSince);

        IpMacBindingState state = _service.ProcessScanResults(
            new[] { Observation("192.168.10.20", MacA, Utc(2026, 2, 1)) },
            Scope,
            Utc(2026, 2, 1));

        CurrentBinding binding = AssertSingleBinding(state);
        Assert.AreEqual(changedSince, binding.ChangedSince);
        Assert.AreEqual(Utc(2026, 2, 1), binding.LastSeenAt);
        Assert.AreEqual(BindingStatus.Active, binding.Status);
        Assert.IsEmpty(state.ChangeLogs);
    }

    [TestMethod]
    public void ScanWithDifferentMacOnSameIp_LogsMacChanged()
    {
        DateTime scanTime = Utc(2026, 2, 1);
        SeedBinding("192.168.10.20", MacA, Utc(2026, 1, 1));

        IpMacBindingState state = _service.ProcessScanResults(
            new[] { Observation("192.168.10.20", MacB, scanTime) },
            Scope,
            scanTime);

        IpMacChangeLog change = AssertSingleChange(state, ChangeEventType.MAC_CHANGED);
        Assert.AreEqual("192.168.10.20", change.PreviousIpAddress);
        Assert.AreEqual(MacA, change.PreviousMacAddress);
        CurrentBinding current = state.CurrentBindings.Single(binding => binding.MacAddress == MacB);
        Assert.AreEqual(scanTime, current.ChangedSince);
        Assert.AreEqual(BindingStatus.Active, current.Status);
        Assert.AreEqual(BindingStatus.Stale, state.CurrentBindings.Single(binding => binding.MacAddress == MacA).Status);
    }

    [TestMethod]
    public void ScanWithSameMacOnDifferentIp_LogsIpChanged()
    {
        DateTime scanTime = Utc(2026, 2, 1);
        SeedBinding("192.168.10.20", MacA, Utc(2026, 1, 1));

        IpMacBindingState state = _service.ProcessScanResults(
            new[] { Observation("192.168.10.30", MacA, scanTime) },
            Scope,
            scanTime);

        IpMacChangeLog change = AssertSingleChange(state, ChangeEventType.IP_CHANGED);
        Assert.AreEqual("192.168.10.20", change.PreviousIpAddress);
        Assert.AreEqual(MacA, change.PreviousMacAddress);
        CurrentBinding current = state.CurrentBindings.Single(binding => binding.IpAddress == "192.168.10.30");
        Assert.AreEqual(scanTime, current.ChangedSince);
        Assert.AreEqual(BindingStatus.Stale, state.CurrentBindings.Single(binding => binding.IpAddress == "192.168.10.20").Status);
    }

    [TestMethod]
    public void CompleteScanWithoutObservation_MarksBindingStaleWithoutLogging()
    {
        DateTime changedSince = Utc(2026, 1, 1);
        DateTime lastSeen = Utc(2026, 1, 10);
        SeedBinding("192.168.10.20", MacA, changedSince, lastSeen);

        IpMacBindingState state = _service.ProcessScanResults(
            Array.Empty<ScanObservation>(),
            Scope,
            Utc(2026, 2, 1));

        CurrentBinding binding = AssertSingleBinding(state);
        Assert.AreEqual(BindingStatus.Stale, binding.Status);
        Assert.AreEqual(changedSince, binding.ChangedSince);
        Assert.AreEqual(lastSeen, binding.LastSeenAt);
        Assert.IsEmpty(state.ChangeLogs);
    }

    [TestMethod]
    public void TwoMacsOnSameIp_AreBothRetainedAndConflictIsLoggedOnce()
    {
        DateTime scanTime = Utc(2026, 2, 1);

        IpMacBindingState state = _service.ProcessScanResults(
            new[]
            {
                Observation("192.168.10.20", MacB, scanTime),
                Observation("192.168.10.20", MacA, scanTime)
            },
            Scope,
            scanTime);

        Assert.HasCount(2, state.CurrentBindings);
        Assert.IsTrue(state.CurrentBindings.All(binding => binding.Status == BindingStatus.Conflict));
        Assert.HasCount(1, state.ChangeLogs);
        IpMacChangeLog conflict = state.ChangeLogs.Single();
        Assert.AreEqual(ChangeEventType.IP_CONFLICT, conflict.EventType);
        Assert.AreEqual($"{MacA},{MacB}", conflict.MacAddress);

        IpMacBindingState repeated = _service.ProcessScanResults(
            new[]
            {
                Observation("192.168.10.20", MacA, Utc(2026, 2, 2)),
                Observation("192.168.10.20", MacB, Utc(2026, 2, 2))
            },
            Scope,
            Utc(2026, 2, 2));
        Assert.HasCount(1, repeated.ChangeLogs);

        IpMacBindingState changedConflict = _service.ProcessScanResults(
            new[]
            {
                Observation("192.168.10.20", MacA, Utc(2026, 2, 3)),
                Observation("192.168.10.20", MacC, Utc(2026, 2, 3))
            },
            Scope,
            Utc(2026, 2, 3));
        Assert.HasCount(2, changedConflict.ChangeLogs);
        Assert.AreEqual(ChangeEventType.IP_CONFLICT, changedConflict.ChangeLogs.Last().EventType);
        Assert.AreEqual(BindingStatus.Stale,
            changedConflict.CurrentBindings.Single(binding => binding.MacAddress == MacB).Status);
    }

    [TestMethod]
    public async Task ConcurrentRepeatedScans_AreSerializedWithoutDuplicateBindingsOrLogs()
    {
        DateTime scanTime = Utc(2026, 2, 1);
        Task[] scans = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => _service.ProcessScanResults(
                new[] { Observation("192.168.10.20", MacA, scanTime) },
                Scope,
                scanTime)))
            .ToArray();

        await Task.WhenAll(scans);
        IpMacBindingState state = _service.LoadBindingState();

        Assert.HasCount(1, state.CurrentBindings);
        Assert.HasCount(1, state.ChangeLogs);
        Assert.AreEqual(ChangeEventType.NEW_BINDING, state.ChangeLogs.Single().EventType);
    }

    [TestMethod]
    public void IncompleteScan_DoesNotMarkUnobservedBindingsStale()
    {
        SeedBinding("192.168.10.20", MacA, Utc(2026, 1, 1));

        IpMacBindingState state = _service.ProcessScanResults(
            Array.Empty<ScanObservation>(),
            Scope,
            Utc(2026, 2, 1),
            isCompleteSnapshot: false);

        Assert.AreEqual(BindingStatus.Active, AssertSingleBinding(state).Status);
        Assert.IsEmpty(state.ChangeLogs);
    }

    [TestMethod]
    public void Ipv4SortKey_OrdersHostAddressesNumericallyInBothDirections()
    {
        HostScanResult[] results =
        {
            new() { IpAddress = "192.168.110.10" },
            new() { IpAddress = "192.168.110.2" },
            new() { IpAddress = "192.168.110.254" },
            new() { IpAddress = "192.168.110.1" }
        };

        string[] ascending = results.OrderBy(result => result.Ipv4SortKey)
            .Select(result => result.IpAddress)
            .ToArray();
        string[] descending = results.OrderByDescending(result => result.Ipv4SortKey)
            .Select(result => result.IpAddress)
            .ToArray();

        CollectionAssert.AreEqual(
            new[] { "192.168.110.1", "192.168.110.2", "192.168.110.10", "192.168.110.254" },
            ascending);
        CollectionAssert.AreEqual(
            new[] { "192.168.110.254", "192.168.110.10", "192.168.110.2", "192.168.110.1" },
            descending);
    }

    [TestMethod]
    public void InventoryIpv4SortKey_OrdersHostAddressesNumericallyInBothDirections()
    {
        InventoryDevice[] devices =
        {
            new() { IpAddress = "192.168.110.10" },
            new() { IpAddress = "192.168.110.2" },
            new() { IpAddress = "192.168.110.254" },
            new() { IpAddress = "192.168.110.1" }
        };

        string[] ascending = devices.OrderBy(device => device.Ipv4SortKey)
            .Select(device => device.IpAddress)
            .ToArray();
        string[] descending = devices.OrderByDescending(device => device.Ipv4SortKey)
            .Select(device => device.IpAddress)
            .ToArray();

        CollectionAssert.AreEqual(
            new[] { "192.168.110.1", "192.168.110.2", "192.168.110.10", "192.168.110.254" },
            ascending);
        CollectionAssert.AreEqual(
            new[] { "192.168.110.254", "192.168.110.10", "192.168.110.2", "192.168.110.1" },
            descending);
    }

    [TestMethod]
    public void Ipv4SortKey_PlacesInvalidAddressesAfterTheMaximumIpv4()
    {
        Assert.IsLessThan(
            Ipv4AddressSortKey.Calculate("not-an-ip"),
            Ipv4AddressSortKey.Calculate("255.255.255.255"));
    }

    [TestMethod]
    public void Observations_NormalizeAndIgnoreInvalidOrMulticastMacs()
    {
        DateTime scanTime = Utc(2026, 2, 1);
        IpMacBindingState state = _service.ProcessScanResults(
            new[]
            {
                Observation("192.168.10.20", "aa-bb-cc-dd-ee-01", scanTime),
                Observation("192.168.10.20", MacA, scanTime),
                Observation("192.168.10.21", "00:00:00:00:00:00", scanTime),
                Observation("192.168.10.22", "FF:FF:FF:FF:FF:FF", scanTime),
                Observation("192.168.10.23", "01:00:5E:00:00:01", scanTime)
            },
            Scope,
            scanTime);

        Assert.HasCount(1, state.CurrentBindings);
        Assert.AreEqual(MacA, state.CurrentBindings.Single().MacAddress);
        Assert.HasCount(1, state.ChangeLogs);
    }

    private void SeedBinding(
        string ipAddress,
        string macAddress,
        DateTime changedSince,
        DateTime? lastSeenAt = null)
    {
        var state = new IpMacBindingState
        {
            CurrentBindings =
            {
                new CurrentBinding
                {
                    VlanOrSubnet = Scope,
                    IpAddress = ipAddress,
                    MacAddress = macAddress,
                    ChangedSince = changedSince,
                    LastSeenAt = lastSeenAt ?? changedSince,
                    EvidenceSource = "ARP_Cache",
                    Status = BindingStatus.Active
                }
            }
        };
        File.WriteAllText(_bindingStatePath, JsonSerializer.Serialize(state));
    }

    private static ScanObservation Observation(string ipAddress, string macAddress, DateTime observedAt) => new()
    {
        IpAddress = ipAddress,
        MacAddress = macAddress,
        VlanOrSubnet = Scope,
        ObservedAt = observedAt,
        EvidenceSource = "ARP_Cache"
    };

    private static CurrentBinding AssertSingleBinding(IpMacBindingState state)
    {
        Assert.HasCount(1, state.CurrentBindings);
        return state.CurrentBindings.Single();
    }

    private static IpMacChangeLog AssertSingleChange(IpMacBindingState state, ChangeEventType eventType)
    {
        Assert.HasCount(1, state.ChangeLogs);
        IpMacChangeLog change = state.ChangeLogs.Single();
        Assert.AreEqual(eventType, change.EventType);
        return change;
    }

    private static DateTime Utc(int year, int month, int day) =>
        new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void SaveMerged_PreservesConcurrentProfileEdits_WhenAnotherPageSavesStatus()
    {
        Guid devId = Guid.NewGuid();
        var initial = new InventoryDevice
        {
            DeviceId = devId,
            IpAddress = "192.168.110.151",
            Hostname = "KHV011.khv.com",
            Owner = string.Empty,
            Department = string.Empty,
            Status = "Không phản hồi"
        };
        _service.Save(new[] { initial });

        // Page 1 edits Owner & Department
        var baseline1 = new[] { new InventoryDevice { DeviceId = devId, IpAddress = "192.168.110.151", Hostname = "KHV011.khv.com", Owner = string.Empty, Department = string.Empty, Status = "Không phản hồi" } };
        var current1 = new[] { new InventoryDevice { DeviceId = devId, IpAddress = "192.168.110.151", Hostname = "KHV011.khv.com", Owner = "Huỳnh Tấn Đạt", Department = "IT", Status = "Không phản hồi" } };
        _service.SaveMerged(baseline1, current1);

        // Page 2 had stale baseline (empty Owner/Department) and only updates Status/PingMs
        var baseline2 = new[] { new InventoryDevice { DeviceId = devId, IpAddress = "192.168.110.151", Hostname = "KHV011.khv.com", Owner = string.Empty, Department = string.Empty, Status = "Không phản hồi" } };
        var current2 = new[] { new InventoryDevice { DeviceId = devId, IpAddress = "192.168.110.151", Hostname = "KHV011.khv.com", Owner = string.Empty, Department = string.Empty, Status = "ICMP phản hồi", PingMs = 1 } };
        _service.SaveMerged(baseline2, current2);

        InventoryDevice reloaded = _service.Load().Single(d => d.DeviceId == devId);
        Assert.AreEqual("Huỳnh Tấn Đạt", reloaded.Owner);
        Assert.AreEqual("IT", reloaded.Department);
        Assert.AreEqual("ICMP phản hồi", reloaded.Status);
        Assert.AreEqual(1, reloaded.PingMs);
    }

    [TestMethod]
    public void Clone_PreservesAllProfileAndBindingFields_AndDeepCopiesCollections()
    {
        Guid devId = Guid.NewGuid();
        var original = new InventoryDevice
        {
            DeviceId = devId,
            AssetTag = "KHV011",
            Owner = "Huỳnh Tấn Đạt",
            Department = "IT",
            AllocationState = "Giữ chỗ / Tạm vắng",
            IsWatchlisted = true,
            AttachedComponents = new List<string> { "Màn hình Dell 24" },
            CustomAttributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Serial"] = "SN123" },
            AdditionalIps = new List<string> { "192.168.110.200" },
            IpAddress = "192.168.110.151",
            Hostname = "KHV011.khv.com",
            Location = "Tầng lửng - IT"
        };

        InventoryDevice copy = original.Clone();
        copy.AttachedComponents.Add("Chuột Logitech");
        copy.CustomAttributes["UPS"] = "APC";
        copy.AdditionalIps.Add("192.168.110.201");

        Assert.AreEqual(devId, copy.DeviceId);
        Assert.AreEqual("KHV011", copy.AssetTag);
        Assert.AreEqual("Huỳnh Tấn Đạt", copy.Owner);
        Assert.AreEqual("IT", copy.Department);
        Assert.IsTrue(copy.IsWatchlisted);
        Assert.AreEqual("Giữ chỗ / Tạm vắng", copy.AllocationState);
        Assert.HasCount(1, original.AttachedComponents);
        Assert.HasCount(1, original.CustomAttributes);
        Assert.HasCount(1, original.AdditionalIps);
    }

    [TestMethod]
    public void CsvDeviceImport_PreservesExistingDepartmentAndWatchlist()
    {
        var existing = new List<InventoryDevice>
        {
            new()
            {
                DeviceId = Guid.NewGuid(),
                IpAddress = "192.168.110.151",
                Hostname = "KHV011.khv.com",
                AssetTag = "KHV011",
                Owner = "Huỳnh Tấn Đạt",
                Department = "IT",
                IsWatchlisted = true
            }
        };

        var importService = new CsvDeviceImportService();
        CsvImportTable table = importService.ParseContent("IP,Notes\n192.168.110.152,Thiết bị mới\n");
        var mappings = new Dictionary<int, string>
        {
            [0] = "Địa chỉ IP",
            [1] = "Ghi chú"
        };

        CsvImportResult result = importService.ImportAndMerge(table, mappings, existing);
        InventoryDevice unchanged = result.MergedDevices.Single(d => d.IpAddress == "192.168.110.151");

        Assert.AreEqual("IT", unchanged.Department);
        Assert.IsTrue(unchanged.IsWatchlisted);
        Assert.AreEqual(existing[0].DeviceId, unchanged.DeviceId);
    }

    [TestMethod]
    public void SaveMerged_ThrowsInsteadOfOverwriting_WhenExistingFileIsCorrupt()
    {
        string inventoryPath = Path.Combine(_tempDirectory, "inventory.json");
        File.WriteAllText(inventoryPath, "{ this is corrupt json ");

        var baseline = new List<InventoryDevice>();
        var current = new List<InventoryDevice> { new() { IpAddress = "192.168.110.10" } };

        Assert.ThrowsExactly<InvalidDataException>(() => _service.SaveMerged(baseline, current));
        Assert.AreEqual("{ this is corrupt json ", File.ReadAllText(inventoryPath));
    }
}
