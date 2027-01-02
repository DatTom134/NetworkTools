using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using System.Threading;
using System.Windows;
using NetworkTools.Services;

namespace NetworkTools;

public partial class NetworkDiagnosticsWindow : Window
{
    private readonly NetworkDiagnosticsService _service = new();
    private readonly ObservableCollection<TracerouteHopResult> _hops = new();
    private CancellationTokenSource? _traceCts;

    public NetworkDiagnosticsWindow(string? initialTarget = null, string? initialMac = null)
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);
        dgTraceHops.ItemsSource = _hops;
        if (!string.IsNullOrWhiteSpace(initialTarget))
        {
            txtTraceTarget.Text = initialTarget.Trim();
            txtDnsQuery.Text = initialTarget.Trim();
        }
        if (!string.IsNullOrWhiteSpace(initialMac))
        {
            txtWolMac.Text = initialMac.Trim();
        }
    }

    private async void BtnStartTrace_Click(object sender, RoutedEventArgs e)
    {
        if (_traceCts is not null)
        {
            return;
        }

        string target = txtTraceTarget.Text?.Trim() ?? string.Empty;
        if (target.Length == 0)
        {
            AppDialog.ShowBlocking(this, "Thiếu thông tin", "Vui lòng nhập IP hoặc tên miền đích.", AppDialogTone.Warning, "Đã hiểu");
            txtTraceTarget.Focus();
            return;
        }

        int maxHops = int.TryParse(txtTraceMaxHops.Text?.Trim(), out int h) ? Math.Clamp(h, 1, 64) : 30;
        _hops.Clear();
        _traceCts = new CancellationTokenSource();
        btnStartTrace.IsEnabled = false;
        btnStopTrace.IsEnabled = true;

        try
        {
            await foreach (TracerouteHopResult hop in _service.RunTracerouteAsync(target, maxHops, 1500, _traceCts.Token))
            {
                _hops.Add(hop);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi Traceroute", ex.Message, AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
        finally
        {
            _traceCts?.Dispose();
            _traceCts = null;
            btnStartTrace.IsEnabled = true;
            btnStopTrace.IsEnabled = false;
        }
    }

    private void BtnStopTrace_Click(object sender, RoutedEventArgs e) => _traceCts?.Cancel();

    private async void BtnLookupDns_Click(object sender, RoutedEventArgs e)
    {
        string query = txtDnsQuery.Text?.Trim() ?? string.Empty;
        DnsLookupResult result = await _service.LookupDnsAsync(query);
        if (!result.IsSuccess)
        {
            txtDnsResult.Text = $"Không phân giải được \"{result.Query}\".\nLỗi: {result.ErrorMessage}";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Truy vấn   : {result.Query}");
        sb.AppendLine($"Hostname   : {result.Hostname}");
        sb.AppendLine($"Địa chỉ IP ({result.Addresses.Count}):");
        foreach (string addr in result.Addresses)
        {
            sb.AppendLine($"  - {addr}");
        }
        txtDnsResult.Text = sb.ToString();
    }

    private async void BtnSendWol_Click(object sender, RoutedEventArgs e)
    {
        string mac = txtWolMac.Text?.Trim() ?? string.Empty;
        string cidr = txtWolCidr.Text?.Trim() ?? string.Empty;
        WolSendResult result = await _service.SendWakeOnLanAsync(mac, cidr);

        if (!result.Success)
        {
            txtWolStatus.Text = string.Empty;
            var errorPopup = new WolErrorWindow(
                string.IsNullOrWhiteSpace(mac) ? "Chưa nhập MAC" : mac,
                result.ErrorMessage,
                result.Hint)
            {
                Owner = this
            };
            errorPopup.ShowDialog();
            return;
        }

        txtWolStatus.Text = $"✓ Đã gửi gói Magic Packet tới {result.MacAddress} qua {result.TargetEndpoint}.";
        ToastHost.Show("Đã gửi Wake-on-LAN", $"Đã gửi Magic Packet tới {result.MacAddress}.", ToastKind.Success);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _traceCts?.Cancel();
        _traceCts?.Dispose();
    }
}
