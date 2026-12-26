using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public sealed record CsvExportColumnOption(
    string Key,
    string DisplayName,
    string? GridHeader = null,
    bool IsCurrentlyVisible = true,
    bool IsExtraProfileField = false);

public sealed record CsvExportPreset(
    string Name,
    IReadOnlyList<string> ColumnKeys);

public partial class CsvExportColumnWindow : Window
{
    private readonly string _gridKey;
    private readonly List<CsvExportColumnOption> _options;
    private readonly Dictionary<string, CheckBox> _checkBoxes = new(StringComparer.OrdinalIgnoreCase);

    public List<string> SelectedColumnKeys { get; private set; } = new();
    public bool ExportFilteredOnly => rbScopeFiltered.IsChecked == true;

    public CsvExportColumnWindow(
        string title,
        string gridKey,
        IReadOnlyList<CsvExportColumnOption> options,
        int totalRowCount,
        int filteredRowCount,
        IReadOnlyList<CsvExportPreset>? presets = null)
    {
        InitializeComponent();
        _gridKey = gridKey;
        _options = options.ToList();

        txtHeading.Text = title;
        rbScopeAll.Content = $"Tất cả ({totalRowCount:N0} dòng)";
        rbScopeFiltered.Content = $"Chỉ các dòng đang lọc ({filteredRowCount:N0} dòng)";
        rbScopeFiltered.IsEnabled = filteredRowCount > 0 && filteredRowCount < totalRowCount;
        btnSyncVisible.IsEnabled = _options.Any(o => o.GridHeader is not null);

        BuildPresets(presets);
        BuildColumns();
        RestoreInitialSelection();
        UpdateSummary();

        MotionHelper.AttachWindowContentFadeIn(this);
    }

    private void BuildPresets(IReadOnlyList<CsvExportPreset>? presets)
    {
        if (presets is null || presets.Count == 0)
        {
            pnlPresetsSection.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (CsvExportPreset preset in presets)
        {
            var button = new Button
            {
                Content = preset.Name,
                Style = (Style)FindResource("AppSecondaryButtonStyle"),
                MinHeight = 28,
                Padding = new Thickness(10, 2, 10, 2),
                FontSize = 11.5,
                Margin = new Thickness(0, 0, 6, 4)
            };
            button.Click += (_, _) => ApplySelection(preset.ColumnKeys);
            pnlPresets.Children.Add(button);
        }
    }

    private void BuildColumns()
    {
        foreach (CsvExportColumnOption option in _options)
        {
            string label = option.DisplayName;
            if (option.IsExtraProfileField)
            {
                label += " (Hồ sơ)";
            }
            else if (option.GridHeader is not null && !option.IsCurrentlyVisible)
            {
                label += " (Đang ẩn)";
            }

            var checkBox = new CheckBox
            {
                Content = label,
                Margin = new Thickness(0, 0, 10, 8),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            checkBox.SetResourceReference(
                Control.ForegroundProperty,
                option.GridHeader is not null && !option.IsCurrentlyVisible
                    ? "ThemeTextMutedBrush"
                    : "ThemeTextPrimaryBrush");
            checkBox.Checked += (_, _) => UpdateSummary();
            checkBox.Unchecked += (_, _) => UpdateSummary();

            _checkBoxes[option.Key] = checkBox;
            ugColumns.Children.Add(checkBox);
        }
    }

    private void RestoreInitialSelection()
    {
        AppSettings settings = AppSettingsService.Load();
        if (settings.LastCsvExportColumns.TryGetValue(_gridKey, out List<string>? saved) && saved.Count > 0)
        {
            var savedSet = new HashSet<string>(saved, StringComparer.OrdinalIgnoreCase);
            if (_options.Any(o => savedSet.Contains(o.Key)))
            {
                ApplySelection(saved);
                return;
            }
        }

        // Mặc định chọn tất cả cột
        ApplySelection(_options.Select(o => o.Key));
    }

    private void ApplySelection(IEnumerable<string> keys)
    {
        var set = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _checkBoxes)
        {
            kv.Value.IsChecked = set.Contains(kv.Key);
        }

        UpdateSummary();
    }

    private void UpdateSummary()
    {
        int selected = _checkBoxes.Values.Count(cb => cb.IsChecked == true);
        txtSelectedSummary.Text = $"Đã chọn {selected}/{_options.Count} cột";
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        => ApplySelection(_options.Select(o => o.Key));

    private void BtnClearAll_Click(object sender, RoutedEventArgs e)
        => ApplySelection(Array.Empty<string>());

    private void BtnSyncVisible_Click(object sender, RoutedEventArgs e)
        => ApplySelection(_options.Where(o => o.GridHeader is not null && o.IsCurrentlyVisible).Select(o => o.Key));

    private void BtnConfirmExport_Click(object sender, RoutedEventArgs e)
    {
        List<string> selected = _options
            .Where(o => _checkBoxes[o.Key].IsChecked == true)
            .Select(o => o.Key)
            .ToList();

        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Vui lòng chọn ít nhất một cột để xuất CSV.", "Chưa chọn cột",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            AppSettings settings = AppSettingsService.Load();
            settings.LastCsvExportColumns[_gridKey] = selected;
            AppSettingsService.Save(settings);
        }
        catch
        {
            // Không chặn xuất CSV nếu không ghi được settings phụ.
        }

        SelectedColumnKeys = selected;
        DialogResult = true;
    }
}
