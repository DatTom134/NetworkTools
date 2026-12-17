using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Bổ sung nhận diện thiết bị cho một lượt quét IPv4: reverse DNS, ARP/MAC, hãng theo OUI
/// và kiểm tra bắt tay TCP trên các port dịch vụ được chỉ định.
/// </summary>
public sealed class DeviceDiscoveryService
{
    public const int DEFAULT_PORT_TIMEOUT_MS = 350;
    public const int MAX_PORTS_PER_DISCOVERY = 64;
    public const int MAX_DISCOVERY_CONCURRENCY = 64;

    private const uint ERROR_INSUFFICIENT_BUFFER = 122;
    private const uint ERROR_NO_DATA = 232;

    private readonly OuiVendorLookupService _ouiVendorLookupService;
    private readonly TcpPortTesterService _tcpPortTesterService = new();

    private static readonly IReadOnlyDictionary<int, string> ServiceNames = new Dictionary<int, string>
    {
        [20] = "FTP-data", [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP",
        [53] = "DNS", [80] = "HTTP", [110] = "POP3", [135] = "RPC", [139] = "NetBIOS",
        [143] = "IMAP", [389] = "LDAP", [443] = "HTTPS", [445] = "SMB", [465] = "SMTPS",
        [587] = "SMTP-submission", [631] = "IPP", [993] = "IMAPS", [995] = "POP3S",
        [1433] = "MSSQL", [1521] = "Oracle", [3306] = "MySQL", [3389] = "RDP",
        [5432] = "PostgreSQL", [5900] = "VNC", [5000] = "HTTP-alt", [8000] = "HTTP-alt",
        [8080] = "HTTP-alt", [8443] = "HTTPS-alt", [9100] = "RAW-printing", [9200] = "Elasticsearch"
    };

    public DeviceDiscoveryService(OuiVendorLookupService ouiVendorLookupService)
    {
        _ouiVendorLookupService = ouiVendorLookupService ??
            throw new ArgumentNullException(nameof(ouiVendorLookupService));
    }

    /// <summary>
    /// Nhận diện danh sách host với worker pool hữu hạn và giới hạn tổng số kết nối TCP đồng thời.
    /// </summary>
    public async Task<IReadOnlyList<DeviceDiscoveryResult>> DiscoverHostsAsync(
        IReadOnlyList<HostScanResult> hosts,
        IReadOnlyList<int> ports,
        int timeoutMs,
        int maxConcurrency,
        bool probeNonResponsiveHosts,
        CancellationToken cancellationToken,
        IProgress<DeviceDiscoveryProgressInfo>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        ArgumentNullException.ThrowIfNull(ports);

        if (timeoutMs is < 1 or > 60000)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), "TCP timeout phải nằm trong khoảng 1–60000 ms.");
        }

        if (maxConcurrency is < 1 or > MAX_DISCOVERY_CONCURRENCY)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConcurrency),
                $"Concurrency nhận diện phải nằm trong khoảng 1–{MAX_DISCOVERY_CONCURRENCY}.");
        }

        if (ports.Count > MAX_PORTS_PER_DISCOVERY)
        {
            throw new ArgumentException(
                $"Mỗi lượt nhận diện chỉ được kiểm tra tối đa {MAX_PORTS_PER_DISCOVERY} TCP port.",
                nameof(ports));
        }

        if (ports.Any(port => port is < 1 or > 65535))
        {
            throw new ArgumentException("Mọi TCP port phải nằm trong khoảng 1–65535.", nameof(ports));
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (hosts.Count == 0)
        {
            return Array.Empty<DeviceDiscoveryResult>();
        }

        // Chụp neighbor cache trước khi bắt đầu để giữ lại MAC mà lượt Ping vừa học được.
        Dictionary<string, string> arpBefore = ReadArpTable();
        var results = new DeviceDiscoveryResult[hosts.Count];
        using var tcpConcurrencyGate = new SemaphoreSlim(MAX_DISCOVERY_CONCURRENCY, MAX_DISCOVERY_CONCURRENCY);
        int nextIndex = -1;
        int completedCount = 0;

        async Task WorkerAsync()
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int index = Interlocked.Increment(ref nextIndex);
                if (index >= hosts.Count)
                {
                    return;
                }

                HostScanResult host = hosts[index];
                bool hasArpBefore = arpBefore.ContainsKey(host.IpAddress);
                bool shouldScanPorts = host.IsAlive || probeNonResponsiveHosts || hasArpBefore;
                var openPorts = new List<int>();
                int tcpRespondedCount = 0;
                int tcpProbeErrorCount = 0;
                int tcpTimeoutCount = 0;
                long? minimumTcpResponseTimeMs = null;
                object tcpResponseSync = new();

                if (shouldScanPorts && ports.Count > 0)
                {
                    var portTasks = ports.Select(async port =>
                    {
                        await tcpConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                        try
                        {
                            TcpPortTestResult portResult = await _tcpPortTesterService.TestPortAsync(
                                host.IpAddress,
                                port,
                                timeoutMs,
                                cancellationToken).ConfigureAwait(false);

                            if (portResult.IsOpen || portResult.Status == "Closed")
                            {
                                // ConnectionRefused (TCP RST) cũng là phản hồi chủ động; không được coi là host im lặng.
                                Interlocked.Increment(ref tcpRespondedCount);
                                lock (tcpResponseSync)
                                {
                                    minimumTcpResponseTimeMs = minimumTcpResponseTimeMs is null
                                        ? portResult.DurationMs
                                        : Math.Min(minimumTcpResponseTimeMs.Value, portResult.DurationMs);
                                }

                                if (portResult.IsOpen)
                                {
                                    lock (openPorts) openPorts.Add(port);
                                }
                            }
                            else if (portResult.Status == "Timeout")
                            {
                                Interlocked.Increment(ref tcpTimeoutCount);
                            }
                            else if (portResult.Status is "Network error" or "DNS error" or "Error")
                            {
                                Interlocked.Increment(ref tcpProbeErrorCount);
                            }
                        }
                        finally
                        {
                            tcpConcurrencyGate.Release();
                        }
                    }).ToArray();

                    await Task.WhenAll(portTasks).ConfigureAwait(false);
                }

                string hostname = string.Empty;
                bool hasCandidateIdentity = host.IsAlive || tcpRespondedCount > 0 || hasArpBefore;
                if (hasCandidateIdentity)
                {
                    hostname = await ResolveHostnameAsync(host.IpAddress, cancellationToken).ConfigureAwait(false);
                }

                string macAddress = arpBefore.TryGetValue(host.IpAddress, out string? mac)
                    ? mac
                    : string.Empty;
                string manufacturer = string.IsNullOrEmpty(macAddress)
                    ? string.Empty
                    : _ouiVendorLookupService.LookupVendor(macAddress);

                var result = new DeviceDiscoveryResult
                {
                    IpAddress = host.IpAddress,
                    Hostname = string.IsNullOrWhiteSpace(hostname) ? "—" : hostname,
                    MacAddress = string.IsNullOrWhiteSpace(macAddress) ? "—" : macAddress,
                    Manufacturer = string.IsNullOrWhiteSpace(macAddress)
                        ? "—"
                        : string.IsNullOrWhiteSpace(manufacturer)
                            ? (_ouiVendorLookupService.LoadedOuiCount == 0 ? "Cập nhật OUI" : "Unknown")
                            : manufacturer,
                    OpenTcpPorts = !shouldScanPorts
                        ? "Not scanned"
                        : openPorts.Count == 0
                            ? "None detected"
                            : FormatOpenPorts(openPorts),
                    PortsScanned = shouldScanPorts && ports.Count > 0,
                    OpenPortCount = openPorts.Count,
                    TcpRespondedCount = tcpRespondedCount,
                    TcpProbeErrorCount = tcpProbeErrorCount,
                    TcpTimeoutCount = tcpTimeoutCount,
                    TcpResponseTimeMs = minimumTcpResponseTimeMs
                };

                results[index] = result;
                int completed = Interlocked.Increment(ref completedCount);
                progress?.Report(new DeviceDiscoveryProgressInfo
                {
                    CompletedCount = completed,
                    TotalCount = hosts.Count,
                    Result = result
                });
            }
        }

        int workerCount = Math.Min(maxConcurrency, hosts.Count);
        var workers = new Task[workerCount];
        for (int index = 0; index < workerCount; index++)
        {
            workers[index] = WorkerAsync();
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Lặp lấy ARP cache sau các TCP probe để nhận cả thiết bị không phản hồi ICMP.
        Dictionary<string, string> arpAfter = ReadArpTable();
        for (int index = 0; index < results.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeviceDiscoveryResult result = results[index];
            string? finalMac = arpAfter.TryGetValue(result.IpAddress, out string? afterMac)
                ? afterMac
                : arpBefore.TryGetValue(result.IpAddress, out string? beforeMac)
                    ? beforeMac
                    : null;

            string? vendor = string.IsNullOrWhiteSpace(finalMac)
                ? null
                : _ouiVendorLookupService.LookupVendor(finalMac);

            results[index] = new DeviceDiscoveryResult
            {
                IpAddress = result.IpAddress,
                Hostname = result.Hostname,
                MacAddress = finalMac ?? "—",
                Manufacturer = string.IsNullOrWhiteSpace(finalMac)
                    ? "—"
                    : string.IsNullOrWhiteSpace(vendor)
                        ? (_ouiVendorLookupService.LoadedOuiCount == 0 ? "Cập nhật OUI" : "Unknown")
                        : vendor,
                OpenTcpPorts = result.OpenTcpPorts,
                PortsScanned = result.PortsScanned,
                OpenPortCount = result.OpenPortCount,
                TcpRespondedCount = result.TcpRespondedCount,
                TcpProbeErrorCount = result.TcpProbeErrorCount,
                TcpTimeoutCount = result.TcpTimeoutCount,
                TcpResponseTimeMs = result.TcpResponseTimeMs
            };
        }

        return results;
    }

    /// <summary>Tra reverse DNS với thời gian chờ hữu hạn.</summary>
    private static async Task<string> ResolveHostnameAsync(string ipAddress, CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(ipAddress, out IPAddress? address))
        {
            return string.Empty;
        }

        try
        {
            IPHostEntry entry = await Dns.GetHostEntryAsync(address)
                .WaitAsync(TimeSpan.FromMilliseconds(900), cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(entry.HostName) ||
                string.Equals(entry.HostName, ipAddress, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            return entry.HostName.TrimEnd('.');
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static string FormatOpenPorts(IEnumerable<int> ports)
    {
        return string.Join(", ", ports.OrderBy(port => port).Select(port =>
            ServiceNames.TryGetValue(port, out string? serviceName)
                ? $"{port}/{serviceName}"
                : port.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Đọc bảng IPv4 ARP của Windows qua IP Helper API. Không khẳng định MAC cho IP ở subnet
    /// định tuyến khác vì ARP chỉ cung cấp địa chỉ lớp 2 trên liên kết trực tiếp.
    /// </summary>
    private static Dictionary<string, string> ReadArpTable()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IntPtr buffer = IntPtr.Zero;

        try
        {
            int bufferSize = 0;
            uint status = GetIpNetTable(IntPtr.Zero, ref bufferSize, false);
            if (status == ERROR_NO_DATA || bufferSize < sizeof(uint))
            {
                return result;
            }

            if (status != ERROR_INSUFFICIENT_BUFFER && status != 0)
            {
                return result;
            }

            buffer = Marshal.AllocHGlobal(bufferSize);
            status = GetIpNetTable(buffer, ref bufferSize, false);
            if (status != 0)
            {
                return result;
            }

            int rowCount = Marshal.ReadInt32(buffer);
            int rowSize = Marshal.SizeOf<MibIpNetRow>();
            int maxRows = Math.Max(0, (bufferSize - sizeof(uint)) / rowSize);
            rowCount = Math.Min(rowCount, maxRows);
            IntPtr rowPointer = IntPtr.Add(buffer, sizeof(uint));

            for (int index = 0; index < rowCount; index++)
            {
                MibIpNetRow row = Marshal.PtrToStructure<MibIpNetRow>(rowPointer);
                rowPointer = IntPtr.Add(rowPointer, rowSize);

                if (row.PhysicalAddressLength < 6 || row.PhysicalAddress is null)
                {
                    continue;
                }

                string ipAddress = new IPAddress(BitConverter.GetBytes(row.Address)).ToString();
                string macAddress = string.Join("-", row.PhysicalAddress
                    .Take((int)Math.Min(row.PhysicalAddressLength, 8u))
                    .Select(value => value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

                if (IPAddress.TryParse(ipAddress, out IPAddress? parsedIp) &&
                    parsedIp.AddressFamily == AddressFamily.InterNetwork &&
                    macAddress.Length >= 17)
                {
                    result[ipAddress] = macAddress;
                }
            }
        }
        catch (DllNotFoundException)
        {
            // Chỉ xảy ra trên Windows image không đầy đủ; discovery vẫn tiếp tục không có MAC.
        }
        catch (EntryPointNotFoundException)
        {
            // Tiếp tục các bước discovery khác nếu API không có trên môi trường tương thích.
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or AccessViolationException)
        {
            // ARP là nguồn thông tin bổ sung; lỗi đọc bảng không được làm dừng lượt quét.
        }
        catch (Exception)
        {
            // API native chỉ là nguồn bổ sung; bất kỳ lỗi đọc bảng nào cũng không được dừng scan.
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return result;
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetIpNetTable(
        IntPtr ipNetTable,
        ref int bufferSize,
        [MarshalAs(UnmanagedType.Bool)] bool order);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibIpNetRow
    {
        public uint Index;
        public uint PhysicalAddressLength;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[]? PhysicalAddress;

        public uint Address;
        public uint Type;
    }
}
