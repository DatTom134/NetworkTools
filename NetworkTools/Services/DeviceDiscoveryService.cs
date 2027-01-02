using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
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

                string macAddress = (host.IsAlive || tcpRespondedCount > 0) && arpBefore.TryGetValue(host.IpAddress, out string? mac)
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
        // Không gắn MAC cache cũ (arpBefore) cho IP không có phản hồi ICMP/TCP để tránh dữ liệu stale sau khi đổi IP.
        Dictionary<string, string> arpAfter = ReadArpTable();
        for (int index = 0; index < results.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeviceDiscoveryResult result = results[index];
            HostScanResult host = hosts[index];
            bool responded = host.IsAlive || result.TcpRespondedCount > 0 || result.OpenPortCount > 0;
            bool hasAfterMac = arpAfter.TryGetValue(result.IpAddress, out string? afterMac);
            bool hasBeforeMac = arpBefore.TryGetValue(result.IpAddress, out string? beforeMac);
            bool afterChanged = hasAfterMac && (!hasBeforeMac || !string.Equals(afterMac, beforeMac, StringComparison.OrdinalIgnoreCase));

            string? finalMac = (responded || afterChanged) && hasAfterMac
                ? afterMac
                : responded && hasBeforeMac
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

    /// <summary>
    /// Tra hostname real-time trực tiếp từ máy đích:
    /// 1) SMB2 NTLM Challenge (TCP 445) lấy MsvAvDnsComputerName / MsvAvNbComputerName thực tế
    /// 2) NetBIOS Node Status (UDP 137) lấy tên máy cục bộ
    /// 3) Reverse DNS (PTR) có kiểm chứng Forward Lookup để tránh bản ghi cũ/trùng.
    /// </summary>
    private static async Task<string> ResolveHostnameAsync(string ipAddress, CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(ipAddress, out IPAddress? address))
        {
            return string.Empty;
        }

        Task<string> smbTask = QuerySmbHostnameAsync(address, cancellationToken);
        Task<string> netBiosTask = QueryNetBiosNameAsync(address, cancellationToken);
        Task<string> reverseDnsTask = ResolveReverseDnsAsync(address, ipAddress, cancellationToken);

        await Task.WhenAll(smbTask, netBiosTask, reverseDnsTask).ConfigureAwait(false);
        return SelectBestHostname(
            await smbTask.ConfigureAwait(false),
            await netBiosTask.ConfigureAwait(false),
            await reverseDnsTask.ConfigureAwait(false));
    }

    public static string SelectBestHostname(string smbName, string netBiosName, string reverseDnsName)
    {
        string smb = smbName?.Trim().TrimEnd('.') ?? string.Empty;
        if (!string.IsNullOrEmpty(smb))
        {
            return smb;
        }

        return SelectBestHostname(netBiosName, reverseDnsName);
    }

    public static string SelectBestHostname(string netBiosName, string reverseDnsName)
    {
        string nb = netBiosName?.Trim() ?? string.Empty;
        string rdns = reverseDnsName?.Trim() ?? string.Empty;

        if (!string.IsNullOrEmpty(nb))
        {
            if (!string.IsNullOrEmpty(rdns) &&
                (string.Equals(rdns, nb, StringComparison.OrdinalIgnoreCase) ||
                 rdns.StartsWith(nb + ".", StringComparison.OrdinalIgnoreCase)))
            {
                return rdns;
            }

            return nb;
        }

        return rdns;
    }

    public static byte[] BuildNetBiosNodeStatusQuery(ushort transactionId)
    {
        byte[] packet = new byte[50];
        packet[0] = (byte)(transactionId >> 8);
        packet[1] = (byte)(transactionId & 0xFF);
        // Flags = 0x0000 (Query), QDCOUNT = 1
        packet[4] = 0x00;
        packet[5] = 0x01;
        // NetBIOS encoded name length = 32
        packet[12] = 0x20;
        // First byte '*' (0x2A) -> 'C' (0x43), 'K' (0x4B)
        packet[13] = (byte)'C';
        packet[14] = (byte)'K';
        // Remaining 15 bytes 0x00 -> 30 bytes 'A' (0x41)
        for (int i = 15; i < 45; i++)
        {
            packet[i] = (byte)'A';
        }
        // Name terminator = 0x00 at packet[45]
        // QTYPE = NBSTAT (0x0021), QCLASS = IN (0x0001)
        packet[46] = 0x00;
        packet[47] = 0x21;
        packet[48] = 0x00;
        packet[49] = 0x01;
        return packet;
    }

    public static string TryParseNetBiosNodeStatusResponse(byte[]? response, ushort expectedTransactionId)
    {
        if (response is null || response.Length < 12)
        {
            return string.Empty;
        }

        ushort txId = (ushort)((response[0] << 8) | response[1]);
        if (txId != expectedTransactionId)
        {
            return string.Empty;
        }

        // Bit 15 (QR) must be 1 (response) and ANCOUNT >= 1
        if ((response[2] & 0x80) == 0 || ((response[6] << 8) | response[7]) < 1)
        {
            return string.Empty;
        }

        int offset = 12;
        // Skip DNS/NBNS Answer Name (either compression pointer or labels)
        if (offset < response.Length && (response[offset] & 0xC0) == 0xC0)
        {
            offset += 2;
        }
        else
        {
            while (offset < response.Length)
            {
                byte len = response[offset++];
                if (len == 0)
                {
                    break;
                }
                offset += len;
            }
        }

        // Need Type(2) + Class(2) + TTL(4) + RDLength(2) + NumberOfNames(1)
        if (offset + 11 > response.Length)
        {
            return string.Empty;
        }

        ushort rrType = (ushort)((response[offset] << 8) | response[offset + 1]);
        offset += 8; // skip Type(2), Class(2), TTL(4)
        ushort rdLength = (ushort)((response[offset] << 8) | response[offset + 1]);
        offset += 2;

        if (rrType != 0x0021 || rdLength < 1 || offset + rdLength > response.Length)
        {
            return string.Empty;
        }

        int nameCount = response[offset++];
        string? fileServerFallback = null;

        for (int i = 0; i < nameCount; i++)
        {
            if (offset + 18 > response.Length)
            {
                break;
            }

            string rawName = Encoding.ASCII.GetString(response, offset, 15).TrimEnd(' ', '\0');
            byte suffix = response[offset + 15];
            ushort flags = (ushort)((response[offset + 16] << 8) | response[offset + 17]);
            offset += 18;

            bool isGroup = (flags & 0x8000) != 0;
            if (isGroup || string.IsNullOrWhiteSpace(rawName) || rawName.StartsWith("__MSBROWSE__", StringComparison.Ordinal))
            {
                continue;
            }

            if (suffix == 0x00)
            {
                return rawName;
            }

            if (suffix == 0x20 && string.IsNullOrEmpty(fileServerFallback))
            {
                fileServerFallback = rawName;
            }
        }

        return fileServerFallback ?? string.Empty;
    }

    private static async Task<string> QueryNetBiosNameAsync(IPAddress address, CancellationToken cancellationToken)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return string.Empty;
        }

        try
        {
            ushort txId = (ushort)(Random.Shared.Next(1, ushort.MaxValue));
            byte[] query = BuildNetBiosNodeStatusQuery(txId);

            using var client = new UdpClient(AddressFamily.InterNetwork);
            var remoteEndPoint = new IPEndPoint(address, 137);
            await client.SendAsync(query, query.Length, remoteEndPoint)
                .WaitAsync(TimeSpan.FromMilliseconds(300), cancellationToken)
                .ConfigureAwait(false);

            UdpReceiveResult result = await client.ReceiveAsync()
                .WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken)
                .ConfigureAwait(false);

            return TryParseNetBiosNodeStatusResponse(result.Buffer, txId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ObjectDisposedException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static async Task<string> ResolveReverseDnsAsync(IPAddress address, string ipAddress, CancellationToken cancellationToken)
    {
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

            string candidate = entry.HostName.TrimEnd('.');
            if (!await VerifyForwardDnsMatchesIpAsync(candidate, address, cancellationToken).ConfigureAwait(false))
            {
                return string.Empty;
            }

            return candidate;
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

    private static async Task<bool> VerifyForwardDnsMatchesIpAsync(string hostname, IPAddress expectedIp, CancellationToken cancellationToken)
    {
        try
        {
            IPAddress[] forwardIps = await Dns.GetHostAddressesAsync(hostname)
                .WaitAsync(TimeSpan.FromMilliseconds(600), cancellationToken)
                .ConfigureAwait(false);

            if (forwardIps.Length == 0)
            {
                return true;
            }

            return forwardIps.Any(ip => ip.Equals(expectedIp));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Nếu không phân giải được Forward A (VD DNS nội bộ chỉ có PTR), giữ lại PTR hiện có.
            return true;
        }
    }

    private static async Task<string> QuerySmbHostnameAsync(IPAddress address, CancellationToken cancellationToken)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return string.Empty;
        }

        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(address, 445)
                .WaitAsync(TimeSpan.FromMilliseconds(450), cancellationToken)
                .ConfigureAwait(false);

            using NetworkStream stream = client.GetStream();

            byte[] negotiatePacket = BuildSmb2NegotiatePacket();
            await stream.WriteAsync(negotiatePacket, cancellationToken)
                .AsTask()
                .WaitAsync(TimeSpan.FromMilliseconds(450), cancellationToken)
                .ConfigureAwait(false);

            byte[]? negResp = await ReadNetBiosSmbFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (negResp is null || negResp.Length < 64)
            {
                return string.Empty;
            }

            byte[] sessionSetupPacket = BuildSmb2SessionSetupNtlmType1Packet();
            await stream.WriteAsync(sessionSetupPacket, cancellationToken)
                .AsTask()
                .WaitAsync(TimeSpan.FromMilliseconds(450), cancellationToken)
                .ConfigureAwait(false);

            byte[]? setupResp = await ReadNetBiosSmbFrameAsync(stream, cancellationToken).ConfigureAwait(false);
            if (setupResp is null)
            {
                return string.Empty;
            }

            return TryExtractHostnameFromNtlmChallenge(setupResp);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            return string.Empty;
        }
    }

    private static async Task<byte[]?> ReadNetBiosSmbFrameAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        if (!await ReadExactAsync(stream, header, 4, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int length = (header[1] << 16) | (header[2] << 8) | header[3];
        if (length <= 0 || length > 65536)
        {
            return null;
        }

        byte[] payload = new byte[length];
        return await ReadExactAsync(stream, payload, length, cancellationToken).ConfigureAwait(false)
            ? payload
            : null;
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, int count, CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, count - totalRead), cancellationToken)
                .AsTask()
                .WaitAsync(TimeSpan.FromMilliseconds(450), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            totalRead += read;
        }

        return true;
    }

    private static byte[] BuildSmb2NegotiatePacket()
    {
        const int smbLen = 64 + 40;
        byte[] packet = new byte[4 + smbLen];
        packet[2] = (byte)(smbLen >> 8);
        packet[3] = (byte)(smbLen & 0xFF);

        // SMB2 Header
        packet[4] = 0xFE;
        packet[5] = (byte)'S';
        packet[6] = (byte)'M';
        packet[7] = (byte)'B';
        packet[8] = 64; // StructureSize
        packet[10] = 1; // CreditCharge
        packet[18] = 1; // CreditRequest

        // SMB2 Negotiate Body (offset 68)
        int body = 4 + 64;
        packet[body] = 36; // StructureSize
        packet[body + 2] = 2; // DialectCount
        packet[body + 4] = 1; // SecurityMode (signing enabled)
        // Dialects: SMB 2.0.2 (0x0202) and SMB 2.1 (0x0210)
        packet[body + 36] = 0x02;
        packet[body + 37] = 0x02;
        packet[body + 38] = 0x10;
        packet[body + 39] = 0x02;

        return packet;
    }

    private static byte[] BuildSmb2SessionSetupNtlmType1Packet()
    {
        const int ntlmLen = 32;
        const int smbLen = 64 + 24 + ntlmLen;
        byte[] packet = new byte[4 + smbLen];
        packet[2] = (byte)(smbLen >> 8);
        packet[3] = (byte)(smbLen & 0xFF);

        // SMB2 Header
        packet[4] = 0xFE;
        packet[5] = (byte)'S';
        packet[6] = (byte)'M';
        packet[7] = (byte)'B';
        packet[8] = 64;
        packet[10] = 1;
        packet[16] = 1; // Command = SMB2_SESSION_SETUP (0x0001)
        packet[18] = 1; // CreditRequest
        packet[28] = 1; // MessageId = 1

        // SMB2 Session Setup Body (offset 68)
        int body = 4 + 64;
        packet[body] = 25; // StructureSize
        packet[body + 3] = 1; // SecurityMode
        packet[body + 12] = 88; // SecurityBufferOffset (64 + 24)
        packet[body + 14] = ntlmLen; // SecurityBufferLength

        // NTLMSSP Type 1 Negotiate (offset 92)
        int ntlm = body + 24;
        Encoding.ASCII.GetBytes("NTLMSSP\0").CopyTo(packet, ntlm);
        packet[ntlm + 8] = 1; // Type 1
        // Flags: 0x00888207 (Unicode | OEM | RequestTarget | NTLM | AlwaysSign | ExtendedSessionSecurity | TargetInfo)
        packet[ntlm + 12] = 0x07;
        packet[ntlm + 13] = 0x82;
        packet[ntlm + 14] = 0x88;
        packet[ntlm + 15] = 0x00;

        return packet;
    }

    public static string TryExtractHostnameFromNtlmChallenge(byte[]? buffer)
    {
        if (buffer is null || buffer.Length < 48)
        {
            return string.Empty;
        }

        ReadOnlySpan<byte> sig = "NTLMSSP\0"u8;
        int ntlmOffset = -1;
        for (int i = 0; i <= buffer.Length - 48; i++)
        {
            if (buffer.AsSpan(i, 8).SequenceEqual(sig))
            {
                ntlmOffset = i;
                break;
            }
        }

        if (ntlmOffset < 0 || ntlmOffset + 48 > buffer.Length)
        {
            return string.Empty;
        }

        uint msgType = BitConverter.ToUInt32(buffer, ntlmOffset + 8);
        if (msgType != 2)
        {
            return string.Empty;
        }

        ushort targetInfoLen = BitConverter.ToUInt16(buffer, ntlmOffset + 40);
        uint targetInfoRelOffset = BitConverter.ToUInt32(buffer, ntlmOffset + 44);
        long avStart = (long)ntlmOffset + targetInfoRelOffset;
        long avEnd = avStart + targetInfoLen;
        if (targetInfoLen == 0 || avStart < ntlmOffset + 48 || avEnd > buffer.Length)
        {
            return string.Empty;
        }

        int cursor = (int)avStart;
        string nbName = string.Empty;
        string dnsName = string.Empty;

        while (cursor + 4 <= avEnd)
        {
            ushort avId = BitConverter.ToUInt16(buffer, cursor);
            ushort avLen = BitConverter.ToUInt16(buffer, cursor + 2);
            cursor += 4;

            if (avId == 0)
            {
                break;
            }

            if (cursor + avLen > avEnd)
            {
                break;
            }

            if (avId == 3 && avLen > 0) // MsvAvDnsComputerName
            {
                dnsName = Encoding.Unicode.GetString(buffer, cursor, avLen).TrimEnd('\0', ' ');
            }
            else if (avId == 1 && avLen > 0) // MsvAvNbComputerName
            {
                nbName = Encoding.Unicode.GetString(buffer, cursor, avLen).TrimEnd('\0', ' ');
            }

            cursor += avLen;
        }

        return !string.IsNullOrEmpty(dnsName) ? dnsName : nbName;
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
    public static Dictionary<string, string> ReadArpTable()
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

                // Bỏ qua bản ghi ARP không hợp lệ / đã hết hạn (MIB_IPNET_TYPE_INVALID = 2)
                if (row.Type == 2 || row.PhysicalAddressLength < 6 || row.PhysicalAddress is null)
                {
                    continue;
                }

                string ipAddress = new IPAddress(BitConverter.GetBytes(row.Address)).ToString();
                string macAddress = string.Join("-", row.PhysicalAddress
                    .Take((int)Math.Min(row.PhysicalAddressLength, 8u))
                    .Select(value => value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

                if (IPAddress.TryParse(ipAddress, out IPAddress? parsedIp) &&
                    parsedIp.AddressFamily == AddressFamily.InterNetwork &&
                    MacAddressHelper.IsRealMac(macAddress))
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
