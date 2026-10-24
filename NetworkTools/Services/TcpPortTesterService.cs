using System.Diagnostics;
using System.Net.Sockets;
using NetworkTools.Models;

namespace NetworkTools.Services;

/// <summary>
/// Kiểm tra kết nối TCP thực tới máy đích bằng TcpClient.
/// </summary>
public sealed class TcpPortTesterService
{
    /// <summary>
    /// Thử thiết lập kết nối TCP tới host/port. Kết quả Open nghĩa là bắt tay TCP thành công;
    /// Closed nghĩa là đích chủ động từ chối. Timeout không đủ để kết luận cổng đang đóng.
    /// </summary>
    public async Task<TcpPortTestResult> TestPortAsync(
        string target,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new ArgumentException("Tên máy hoặc địa chỉ IP không được để trống.", nameof(target));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "TCP port phải nằm trong khoảng 1–65535.");
        }

        if (timeoutMs is < 1 or > 60000)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), "Timeout phải nằm trong khoảng 1–60000 ms.");
        }

        string normalizedTarget = target.Trim();
        var stopwatch = Stopwatch.StartNew();
        using var client = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeoutMs);

        try
        {
            await client.ConnectAsync(normalizedTarget, port, timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();
            return CreateResult(normalizedTarget, port, "Open", true, stopwatch.ElapsedMilliseconds,
                "Kết nối TCP thành công.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return CreateResult(normalizedTarget, port, "Timeout", false, stopwatch.ElapsedMilliseconds,
                $"Không nhận được kết quả kết nối trong {timeoutMs} ms. Có thể bị firewall lọc hoặc máy đích không phản hồi.");
        }
        catch (SocketException ex)
        {
            stopwatch.Stop();
            string status = ex.SocketErrorCode switch
            {
                SocketError.ConnectionRefused => "Closed",
                SocketError.TimedOut => "Timeout",
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "DNS error",
                SocketError.NetworkDown or SocketError.NetworkUnreachable or
                    SocketError.HostDown or SocketError.HostUnreachable => "Network error",
                _ => "Error"
            };

            string details = ex.SocketErrorCode == SocketError.ConnectionRefused
                ? "Máy đích đã chủ động từ chối kết nối TCP."
                : ex.Message;

            return CreateResult(normalizedTarget, port, status, false, stopwatch.ElapsedMilliseconds, details);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            return CreateResult(normalizedTarget, port, "Error", false, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    private static TcpPortTestResult CreateResult(
        string target, int port, string status, bool isOpen, long durationMs, string details) => new()
    {
        Target = target,
        Port = port,
        Status = status,
        IsOpen = isOpen,
        DurationMs = durationMs,
        Details = details,
        TestedAt = DateTime.Now
    };
}
