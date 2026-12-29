using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class DeviceTypeManagerWindow : Window
{
    private readonly DeviceTypeService _typeService = new();
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly ObservableCollection<DeviceTypeRowVm> _rows = new();
    private List<string> _types = new();
    private List<InventoryDevice> _devices = new();

    private string? _pendingActionMode; // "Rename" | "Delete"
    private string? _pendingTargetName;

    public DeviceTypeManagerWindow()
    {
        InitializeComponent();
        lstDeviceTypes.ItemsSource = _rows;
        cboPreset.ItemsSource = DeviceTypeService.Presets;
        cboPreset.SelectionChanged += (_, _) =>
        {
            if (cboPreset.SelectedItem is DeviceTypePreset p)
            {
                txtPresetDesc.Text = p.Description;
            }
        };
        cboPreset.SelectedIndex = 0;

        ThemePalette palette = ThemeService.CreatePalette(AppSettingsService.Load());
        ThemeService.ApplyToResources(Resources, palette);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;

        MotionHelper.AttachWindowContentFadeIn(this);
        Loaded += async (_, _) => await ReloadDataAsync();
    }

    private void OnThemeChanged(ThemePalette palette) =>
        ThemeService.ApplyToResources(Resources, palette);

    private async Task ReloadDataAsync()
    {
        txtSummary.Text = "Đang tải danh sách loại thiết bị...";
        (List<string> types, List<InventoryDevice> devices) = await Task.Run(() =>
            (_typeService.Load(), _inventoryService.Load()));

        _types = types;
        _devices = devices;

        _rows.Clear();
        foreach (string name in _types)
        {
            int count = _devices.Count(d => string.Equals(d.DeviceType?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            bool locked = DeviceTypeService.IsSystemLocked(name);
            _rows.Add(new DeviceTypeRowVm(name, $"{count:N0} TB", count, !locked, locked ? Visibility.Visible : Visibility.Collapsed));
        }

        txtSummary.Text = $"{_types.Count:N0} loại thiết bị · \"Chưa phân loại\" và \"Khác\" được khóa bảo vệ.";
    }

    private void TxtNewType_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BtnAddType_Click(sender, e);
        }
    }

    private async void BtnAddType_Click(object sender, RoutedEventArgs e)
    {
        string raw = txtNewType.Text?.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return;
        }

        if (_types.Any(t => string.Equals(t, raw, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, $"Loại thiết bị \"{raw}\" đã tồn tại.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _types.Add(raw);
        _typeService.Save(_types);
        txtNewType.Clear();
        await ReloadDataAsync();
    }

    private async void BtnApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (cboPreset.SelectedItem is not DeviceTypePreset preset)
        {
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            this,
            $"Áp dụng bộ mẫu \"{preset.DisplayName}\"?\n\nLưu ý: Các thiết bị hiện có sẽ KHÔNG bị mất loại thiết bị; những loại đang có máy dùng sẽ được giữ lại trong danh sách.",
            "Áp dụng bộ mẫu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        // Giữ lại mọi loại đang thực sự có thiết bị sử dụng để tránh mất đồng bộ.
        var inUse = _devices
            .Select(d => d.DeviceType?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        _typeService.Save(preset.Types.Concat(inUse));
        HideActionPanel();
        await ReloadDataAsync();
    }

    private async void BtnResetDefault_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult confirm = MessageBox.Show(
            this,
            "Khôi phục danh sách 16 loại thiết bị mặc định? (Các loại đang có máy sử dụng vẫn được giữ lại.)",
            "Khôi phục mặc định",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var inUse = _devices
            .Select(d => d.DeviceType?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        _typeService.Save(DeviceTypeService.DefaultTypes.Concat(inUse));
        HideActionPanel();
        await ReloadDataAsync();
    }

    private void BtnRenameType_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;

        _pendingActionMode = "Rename";
        _pendingTargetName = row.Name;
        txtActionPrompt.Text = row.DeviceCount > 0
            ? $"Đổi tên \"{row.Name}\" (sẽ cập nhật đồng bộ cho {row.DeviceCount:N0} thiết bị đang dùng):"
            : $"Đổi tên loại thiết bị \"{row.Name}\":";
        txtRenameInput.Text = row.Name;
        txtRenameInput.Visibility = Visibility.Visible;
        cboReplaceTarget.Visibility = Visibility.Collapsed;
        pnlActionDialog.Visibility = Visibility.Visible;
        txtRenameInput.Focus();
        txtRenameInput.SelectAll();
    }

    private async void BtnDeleteType_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;

        if (row.DeviceCount == 0)
        {
            _types.RemoveAll(t => string.Equals(t, row.Name, StringComparison.OrdinalIgnoreCase));
            _typeService.Save(_types);
            HideActionPanel();
            await ReloadDataAsync();
            return;
        }

        _pendingActionMode = "Delete";
        _pendingTargetName = row.Name;
        List<string> candidates = _types
            .Where(t => !string.Equals(t, row.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        cboReplaceTarget.ItemsSource = candidates;
        cboReplaceTarget.SelectedItem = DeviceTypeService.UnclassifiedType;
        txtActionPrompt.Text = $"Có {row.DeviceCount:N0} thiết bị đang dùng loại \"{row.Name}\". Chọn loại thay thế trước khi xóa:";
        txtRenameInput.Visibility = Visibility.Collapsed;
        cboReplaceTarget.Visibility = Visibility.Visible;
        pnlActionDialog.Visibility = Visibility.Visible;
    }

    private async void BtnConfirmAction_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_pendingTargetName)) return;

        string targetName = _pendingTargetName;
        string? mode = _pendingActionMode;
        btnConfirmAction.IsEnabled = false;
        try
        {
            if (mode == "Rename")
            {
                string newName = txtRenameInput.Text?.Trim() ?? string.Empty;
                if (newName.Length == 0) return;

                if (_types.Any(t => !string.Equals(t, targetName, StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals(t, newName, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(this, $"Loại thiết bị \"{newName}\" đã tồn tại.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                await Task.Run(() =>
                {
                    List<InventoryDevice> latest = _inventoryService.Load();
                    int updated = DeviceTypeService.RenameInInventory(latest, targetName, newName);
                    if (updated > 0)
                    {
                        _inventoryService.Save(latest);
                    }
                });

                for (int i = 0; i < _types.Count; i++)
                {
                    if (string.Equals(_types[i], targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        _types[i] = newName;
                    }
                }
                _typeService.Save(_types);
            }
            else if (mode == "Delete")
            {
                string replacement = cboReplaceTarget.SelectedItem as string ?? DeviceTypeService.UnclassifiedType;
                await Task.Run(() =>
                {
                    List<InventoryDevice> latest = _inventoryService.Load();
                    int updated = DeviceTypeService.ReplaceInInventory(latest, targetName, replacement);
                    if (updated > 0)
                    {
                        _inventoryService.Save(latest);
                    }
                });

                _types.RemoveAll(t => string.Equals(t, targetName, StringComparison.OrdinalIgnoreCase));
                _typeService.Save(_types);
            }

            HideActionPanel();
            await ReloadDataAsync();
        }
        finally
        {
            btnConfirmAction.IsEnabled = true;
        }
    }

    private void BtnCancelAction_Click(object sender, RoutedEventArgs e) => HideActionPanel();

    private void HideActionPanel()
    {
        _pendingActionMode = null;
        _pendingTargetName = null;
        pnlActionDialog.Visibility = Visibility.Collapsed;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record DeviceTypeRowVm(
        string Name,
        string CountText,
        int DeviceCount,
        bool CanModify,
        Visibility LockBadgeVisibility);
}
