using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class GlobalAuditLogWindow : Window
{
    private readonly DeviceAuditLogService _auditLogService = new();
    private List<DeviceAuditLogEntry> _loadedEntries = new();
    private List<DeviceAuditLogEntry> _filteredEntries = new();

    public GlobalAuditLogWindow()
    {
        InitializeComponent();
        cmbActionFilter.ItemsSource = new[] { "Tất cả", "Created", "Updated", "Deleted" };
        cmbActionFilter.SelectedIndex = 0;
        LoadLogs();
        MotionHelper.AttachWindowContentFadeIn(this);
    }

    private void LoadLogs()
    {
        string action = cmbActionFilter?.SelectedItem as string ?? "Tất cả";
        _loadedEntries = _auditLogService.LoadAll(dpFromDate?.SelectedDate, dpToDate?.SelectedDate, action, maxEntries: 2000);
        ApplyTextFilter();
    }

    private void ApplyTextFilter()
    {
        string query = txtAuditSearch?.Text?.Trim() ?? string.Empty;
        _filteredEntries = query.Length == 0
            ? _loadedEntries
            : _loadedEntries.Where(e =>
                Contains(e.IpAddress, query) ||
                Contains(e.Actor, query) ||
                Contains(e.Source, query) ||
                Contains(e.FieldName, query) ||
                Contains(e.OldValue, query) ||
                Contains(e.NewValue, query)).ToList();

        dgAuditLogs.ItemsSource = _filteredEntries;
        txtAuditCount.Text = $"{_filteredEntries.Count:N0} bản ghi";
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void FilterChanged(object sender, TextChangedEventArgs e) => ApplyTextFilter();
    private void ActionFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) LoadLogs(); }
    private void DateFilter_Changed(object? sender, SelectionChangedEventArgs e) { if (IsLoaded) LoadLogs(); }
    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.Fade(dgAuditLogs, 0.55, TimeSpan.FromMilliseconds(90), () =>
        {
            LoadLogs();
            MotionHelper.Fade(dgAuditLogs, 1.0, TimeSpan.FromMilliseconds(180));
        });
    }

    private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"networktools-audit-log-{DateTime.Now:yyyyMMdd}.csv"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var lines = new List<string> { "Timestamp,DeviceId,IpAddress,Actor,Source,Action,FieldName,OldValue,NewValue" };
        lines.AddRange(_filteredEntries.Select(entry => string.Join(",", new[]
        {
            entry.Timestamp.ToString("O"),
            entry.DeviceId.ToString(),
            entry.IpAddress,
            entry.Actor,
            entry.Source,
            entry.Action,
            entry.FieldName,
            entry.OldValue,
            entry.NewValue
        }.Select(CsvEscape))));

        File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, lines), new UTF8Encoding(true));
        string exportedPath = dialog.FileName;
        ToastHost.Show(
            "Đã xuất Audit Log",
            $"Đã xuất {_filteredEntries.Count:N0} bản ghi nhật ký ra CSV.",
            ToastKind.Success,
            details: exportedPath,
            actionText: "Mở thư mục",
            onAction: () => ToastHost.OpenContainingFolder(exportedPath));
    }

    private static string CsvEscape(string? value)
    {
        string text = value ?? string.Empty;
        if (text.StartsWith('=') || text.StartsWith('+') || text.StartsWith('-') || text.StartsWith('@'))
        {
            text = "'" + text;
        }

        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
