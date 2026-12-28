using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Xuất kết quả quét mạng theo định dạng CSV có escaping chuẩn và UTF-8 BOM cho Excel.
/// </summary>
public static class CsvExportService
{
    private static readonly char[] CsvSpecialCharacters = { ',', '"', '\r', '\n' };

    private static readonly string[] Headers =
    {
        "ScanCidr",
        "TimeoutMs",
        "MaxConcurrency",
        "IPv4Address",
        "Status",
        "IsAlive",
        "RoundtripTimeMs",
        "TcpResponseTimeMs",
        "Hostname",
        "MacAddress",
        "ManufacturerByOUI",
        "OpenTcpPorts",
        "PortsScanned",
        "OpenPortCount",
        "TcpRespondedCount",
        "TcpRefusedPortCount",
        "TcpTimeoutCount",
        "TcpProbeErrorCount",
        "Details"
    };

    /// <summary>
    /// Ghi kết quả quét ra CSV. Trả về số dòng dữ liệu đã xuất, không tính header.
    /// </summary>
    public static int ExportScanResults(
        string filePath,
        IEnumerable<HostScanResult> results,
        string scanCidr,
        int timeoutMs,
        int maxConcurrency)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Đường dẫn tệp không được để trống.", nameof(filePath));
        }

        ArgumentNullException.ThrowIfNull(results);

        HostScanResult[] resultArray = results.ToArray();
        using var writer = new StreamWriter(
            filePath,
            append: false,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            NewLine = "\r\n"
        };

        writer.WriteLine(string.Join(",", Headers.Select(EscapeField)));

        foreach (HostScanResult result in resultArray)
        {
            string[] values =
            {
                scanCidr,
                timeoutMs.ToString(CultureInfo.InvariantCulture),
                maxConcurrency.ToString(CultureInfo.InvariantCulture),
                result.IpAddress,
                result.Status,
                result.IsAlive ? "true" : "false",
                result.RoundtripTimeMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                result.TcpResponseTimeMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                result.Hostname,
                result.MacAddress,
                result.Manufacturer,
                result.OpenTcpPorts,
                result.PortsScanned ? "true" : "false",
                result.OpenPortCount.ToString(CultureInfo.InvariantCulture),
                result.TcpRespondedCount.ToString(CultureInfo.InvariantCulture),
                result.PortsScanned
                    ? Math.Max(0, result.TcpRespondedCount - result.OpenPortCount).ToString(CultureInfo.InvariantCulture)
                    : string.Empty,
                result.TcpTimeoutCount.ToString(CultureInfo.InvariantCulture),
                result.TcpProbeErrorCount.ToString(CultureInfo.InvariantCulture),
                result.Details
            };

            writer.WriteLine(string.Join(",", values.Select(EscapeField)));
        }

        return resultArray.Length;
    }

    /// <summary>
    /// Xuất kết quả kiểm tra TCP port sang CSV UTF-8 BOM để mở tốt trong Excel.
    /// </summary>
    public static int ExportTcpPortTestResults(
        string filePath,
        IEnumerable<TcpPortTestResult> results,
        string portsInput,
        int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Đường dẫn tệp không được để trống.", nameof(filePath));
        }

        ArgumentNullException.ThrowIfNull(results);
        TcpPortTestResult[] resultArray = results.ToArray();
        using var writer = new StreamWriter(
            filePath, append: false,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
        {
            NewLine = "\r\n"
        };

        string[] headers = { "Target", "PortsInput", "Port", "Status", "IsOpen", "DurationMs", "TimeoutMs", "Details", "TestedAt" };
        writer.WriteLine(string.Join(",", headers.Select(EscapeField)));

        foreach (TcpPortTestResult result in resultArray)
        {
            string[] values =
            {
                result.Target,
                portsInput,
                result.Port.ToString(CultureInfo.InvariantCulture),
                result.Status,
                result.IsOpen ? "true" : "false",
                result.DurationMs.ToString(CultureInfo.InvariantCulture),
                timeoutMs.ToString(CultureInfo.InvariantCulture),
                result.Details,
                result.TestedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };

            writer.WriteLine(string.Join(",", values.Select(EscapeField)));
        }

        return resultArray.Length;
    }

    /// <summary>
    /// Escape trường CSV theo RFC 4180 và vô hiệu hóa công thức Excel (CSV Formula Injection).
    /// </summary>
    public static string EscapeField(string? value)
    {
        value ??= string.Empty;

        if (value.Length > 0 && (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
        {
            value = "'" + value;
        }

        if (value.IndexOfAny(CsvSpecialCharacters) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
