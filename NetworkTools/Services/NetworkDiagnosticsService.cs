using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NetworkTools.Models;

namespace NetworkTools.Services;

public sealed record TracerouteHopResult(int Hop, string IpAddress, string Hostname, long? RoundtripMs, string Status);

public sealed record DnsLookupResult(string Query, string Hostname, IReadOnlyList<string> Addresses, string ErrorMessage)
{
    public bool IsSuccess => string.IsNullOrEmpty(ErrorMessage);
}

public sealed record WolSendResult(bool Success, string MacAddress, string TargetEndpoint, string ErrorMessage, string Hint);

/// <summary>
/// Cung cấp các tiện ích chẩn đoán mạng: Traceroute, DNS Lookup (A/PTR) và Wake-on-LAN (Magic Packet).
/// </summary>
public sealed class NetworkDiagnosticsService
{
    private static readonly Regex HexOnlyRegex = new("[^0-9A-Fa-f]", RegexOptions.Compiled);

    public static byte[] BuildMagicPacket(string macAddress)
    {
        string cleanHex = HexOnlyRegex.Replace(macAddress ?? string.Empty, string.Empty);
        if (cleanHex.Length != 12)
        {
            throw new ArgumentException($"Địa chỉ MAC không hợp lệ (cần đúng 12 ký tự hex): \"{macAddress}\".", nameof(macAddress));
        }

        byte[] macBytes = new byte[6];
        for (int i = 0; i < 6; i++)
        {
            macBytes[i] = byte.Parse(cleanHex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        byte[] packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++)
        {
            packet[i] = 0xFF;
        }

        for (int rep = 0; rep < 16; rep++)
        {
            Buffer.BlockCopy(macBytes, 0, packet, 6 + rep * 6, 6);
        }

        return packet;
    }

    public static string? TryGetBroadcastAddress(string? networkCidr)
    {
        if (string.IsNullOrWhiteSpace(networkCidr))
        {
            return null;
        }

        string[] parts = networkCidr.Trim().Split('/');
        if (parts.Length != 2 ||
            !IPAddress.TryParse(parts[0], out IPAddress? ip) ||
            ip.AddressFamily != AddressFamily.InterNetwork ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int prefix) ||
            prefix is < 0 or > 32)
        {
            return null;
        }

        SubnetInfo info = new NetworkCalculator().CalculateSubnet(parts[0], prefix);
        return info.BroadcastAddress;
    }

    public async Task<WolSendResult> SendWakeOnLanAsync(string macAddress, string? networkCidr = null, int port = 9)
    {
        byte[] packet;
        try
        {
            packet = BuildMagicPacket(macAddress);
        }
        catch (ArgumentException ex)
        {
            return new WolSendResult(
                false,
                macAddress ?? string.Empty,
                string.Empty,
                ex.Message,
                "Thiết bị chưa có địa chỉ MAC hợp lệ. Hãy quét lại mạng hoặc nhập MAC (VD: AA:BB:CC:11:22:33) trong Hồ sơ thiết bị.");
        }

        string? requestedBroadcast = TryGetBroadcastAddress(networkCidr);
        var broadcastTargets = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(requestedBroadcast))
        {
            broadcastTargets.Add(requestedBroadcast);
        }

        broadcastTargets.Add("255.255.255.255");

        var localIpv4Addresses = new List<IPAddress>();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties ipProps = nic.GetIPProperties();
                foreach (UnicastIPAddressInformation unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                        IPAddress.IsLoopback(unicast.Address))
                    {
                        continue;
                    }

                    localIpv4Addresses.Add(unicast.Address);
                    string? nicBroadcast = TryComputeDirectedBroadcast(unicast.Address, unicast.IPv4Mask);
                    if (!string.IsNullOrWhiteSpace(nicBroadcast))
                    {
                        broadcastTargets.Add(nicBroadcast);
                    }
                }
            }
        }
        catch
        {
            // Bỏ qua lỗi liệt kê card mạng, vẫn fallback sang UdpClient mặc định bên dưới.
        }

        int[] portsToTry = port == 9 ? new[] { 9, 7 } : new[] { port };
        int sentCount = 0;
        Exception? lastError = null;
        var sentEndpoints = new HashSet<string>(StringComparer.Ordinal);

        if (localIpv4Addresses.Count > 0)
        {
            foreach (IPAddress localIp in localIpv4Addresses)
            {
                try
                {
                    using var client = new UdpClient(new IPEndPoint(localIp, 0));
                    client.EnableBroadcast = true;
                    foreach (string targetIp in broadcastTargets)
                    {
                        foreach (int targetPort in portsToTry)
                        {
                            try
                            {
                                await client.SendAsync(packet, packet.Length, targetIp, targetPort).ConfigureAwait(false);
                                sentCount++;
                                sentEndpoints.Add($"{targetIp}:{targetPort}");
                            }
                            catch (Exception ex)
                            {
                                lastError = ex;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }
        }
        else
        {
            try
            {
                using var client = new UdpClient();
                client.EnableBroadcast = true;
                foreach (string targetIp in broadcastTargets)
                {
                    foreach (int targetPort in portsToTry)
                    {
                        try
                        {
                            await client.SendAsync(packet, packet.Length, targetIp, targetPort).ConfigureAwait(false);
                            sentCount++;
                            sentEndpoints.Add($"{targetIp}:{targetPort}");
                        }
                        catch (Exception ex)
                        {
                            lastError = ex;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        if (sentCount > 0)
        {
            string summaryEndpoint = requestedBroadcast is not null
                ? $"{requestedBroadcast}:{port} (+{Math.Max(0, sentEndpoints.Count - 1)} endpoint)"
                : $"{string.Join(", ", sentEndpoints.Take(2))}";
            return new WolSendResult(true, macAddress, summaryEndpoint, string.Empty, string.Empty);
        }

        string fallbackEndpoint = $"{requestedBroadcast ?? "255.255.255.255"}:{port}";
        return new WolSendResult(
            false,
            macAddress,
            fallbackEndpoint,
            $"Không thể gửi gói Magic Packet: {lastError?.Message ?? "Không có card mạng khả dụng."}",
            "Kiểm tra kết nối mạng LAN của máy gửi, quyền tường lửa cho UDP Broadcast (port 9/7) hoặc thử lại trong cùng VLAN.");
    }

    private static string? TryComputeDirectedBroadcast(IPAddress ipAddress, IPAddress? subnetMask)
    {
        if (subnetMask is null ||
            ipAddress.AddressFamily != AddressFamily.InterNetwork ||
            subnetMask.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        byte[] ipBytes = ipAddress.GetAddressBytes();
        byte[] maskBytes = subnetMask.GetAddressBytes();
        if (ipBytes.Length != 4 || maskBytes.Length != 4)
        {
            return null;
        }

        byte[] broadcastBytes = new byte[4];
        for (int i = 0; i < 4; i++)
        {
            broadcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
        }

        return new IPAddress(broadcastBytes).ToString();
    }

    public async IAsyncEnumerable<TracerouteHopResult> RunTracerouteAsync(
        string target,
        int maxHops = 30,
        int timeoutMs = 1500,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            yield break;
        }

        IPAddress? targetIp = null;
        if (!IPAddress.TryParse(target.Trim(), out targetIp))
        {
            IPHostEntry entry = await Dns.GetHostEntryAsync(target.Trim()).WaitAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
            targetIp = entry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? entry.AddressList.FirstOrDefault();
        }

        if (targetIp is null)
        {
            yield return new TracerouteHopResult(1, "—", "—", null, "Không phân giải được địa chỉ đích");
            yield break;
        }

        byte[] buffer = new byte[32];
        using var ping = new Ping();

        for (int ttl = 1; ttl <= Math.Clamp(maxHops, 1, 64); ttl++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var options = new PingOptions(ttl, true);
            var sw = Stopwatch.StartNew();
            PingReply reply = await ping.SendPingAsync(targetIp, Math.Clamp(timeoutMs, 200, 10000), buffer, options).ConfigureAwait(false);
            sw.Stop();

            string hopIp = reply.Address?.ToString() ?? "—";
            string hostname = "—";
            if (reply.Address is not null && (reply.Status == IPStatus.Success || reply.Status == IPStatus.TtlExpired))
            {
                try
                {
                    IPHostEntry ptr = await Dns.GetHostEntryAsync(reply.Address).WaitAsync(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(ptr.HostName))
                    {
                        hostname = ptr.HostName;
                    }
                }
                catch
                {
                    // Bỏ qua nếu không có bản ghi PTR
                }
            }

            long? rtt = reply.Status == IPStatus.TimedOut ? null : sw.ElapsedMilliseconds;
            yield return new TracerouteHopResult(ttl, hopIp, hostname, rtt, reply.Status.ToString());

            if (reply.Status == IPStatus.Success)
            {
                yield break;
            }
        }
    }

    public async Task<DnsLookupResult> LookupDnsAsync(string query, CancellationToken cancellationToken = default)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return new DnsLookupResult(string.Empty, string.Empty, Array.Empty<string>(), "Vui lòng nhập tên miền hoặc địa chỉ IP.");
        }

        try
        {
            IPHostEntry entry = IPAddress.TryParse(trimmed, out IPAddress? ip)
                ? await Dns.GetHostEntryAsync(ip).WaitAsync(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false)
                : await Dns.GetHostEntryAsync(trimmed).WaitAsync(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);

            List<string> addresses = entry.AddressList
                .Select(a => a.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new DnsLookupResult(trimmed, entry.HostName ?? "—", addresses, string.Empty);
        }
        catch (Exception ex)
        {
            return new DnsLookupResult(trimmed, string.Empty, Array.Empty<string>(), ex.Message);
        }
    }
}
