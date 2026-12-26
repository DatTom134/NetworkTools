using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class DeviceHistoryWindow : Window
{
    private readonly InventoryDevice _device;
    private readonly ObservableCollection<CustomAttrItem> _attributes = new();

    public bool SavedChanges { get; private set; }

    public DeviceHistoryWindow(
        InventoryDevice device,
        IReadOnlyList<DeviceAuditLogEntry> auditEntries,
        IReadOnlyList<IpMacChangeLog> ipMacLogs)
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);
        _device = device;

        txtDeviceTitle.Text = $"{device.IpAddress} — {device.Hostname}";
        txtDeviceSubtitle.Text = $"Loại: {device.DeviceType} · MAC: {device.MacAddress} · Dải mạng: {device.NetworkCidr} · Vị trí: {(string.IsNullOrWhiteSpace(device.Location) ? "—" : device.Location)}";
        txtDeviceIdBadge.Text = $"ID: {device.DeviceId.ToString()[..8]}";

        txtAssetTag.Text = device.AssetTag ?? string.Empty;
        txtOwner.Text = device.Owner ?? string.Empty;
        txtDepartment.Text = device.Department ?? string.Empty;

        if (device.CustomAttributes is not null)
        {
            foreach (KeyValuePair<string, string> pair in device.CustomAttributes.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                _attributes.Add(new CustomAttrItem(pair.Key, pair.Value));
            }
        }

        lstCustomAttributes.ItemsSource = _attributes;

        var timeline = new List<TimelineRow>();
        foreach (DeviceAuditLogEntry entry in auditEntries)
        {
            timeline.Add(new TimelineRow(
                entry.Timestamp,
                entry.Timestamp.ToString("dd/MM/yy HH:mm"),
                $"{entry.Actor} ({entry.Source})",
                entry.SummaryDisplay));
        }

        foreach (IpMacChangeLog log in ipMacLogs)
        {
            timeline.Add(new TimelineRow(
                log.DetectedAt,
                log.DetectedAt.ToString("dd/MM/yy HH:mm"),
                $"Scan ({log.EventType})",
                string.IsNullOrWhiteSpace(log.Details)
                    ? $"{log.EventType}: MAC {log.PreviousMacAddress} → {log.MacAddress}"
                    : log.Details));
        }

        dgTimeline.ItemsSource = timeline
            .OrderByDescending(t => t.SortTime)
            .ToList();
    }

    private void BtnAddAttribute_Click(object sender, RoutedEventArgs e)
    {
        string key = txtAttrKey.Text?.Trim() ?? string.Empty;
        string val = txtAttrValue.Text?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return;
        }

        CustomAttrItem? existing = _attributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _attributes.Remove(existing);
        }

        _attributes.Add(new CustomAttrItem(key, val));
        txtAttrKey.Clear();
        txtAttrValue.Clear();
        txtAttrKey.Focus();
    }

    private void BtnRemoveAttribute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            CustomAttrItem? existing = _attributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                _attributes.Remove(existing);
            }
        }
    }

    private void BtnSaveAttributes_Click(object sender, RoutedEventArgs e)
    {
        _device.AssetTag = txtAssetTag.Text?.Trim() ?? string.Empty;
        _device.Owner = txtOwner.Text?.Trim() ?? string.Empty;
        _device.Department = txtDepartment.Text?.Trim() ?? string.Empty;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CustomAttrItem item in _attributes)
        {
            map[item.Key] = item.Value;
        }

        _device.CustomAttributes = map;
        SavedChanges = true;
        DialogResult = true;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    public sealed record CustomAttrItem(string Key, string Value);
    public sealed record TimelineRow(DateTime SortTime, string TimestampDisplay, string ActorDisplay, string Description);
}
