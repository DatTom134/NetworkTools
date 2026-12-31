using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class DeviceTypeManagerPanel : UserControl
{
    private readonly DeviceTypeService _typeService = new();
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly ObservableCollection<DeviceTypeRowVm> _rows = new();
    private List<string> _types = new();
    private List<InventoryDevice> _devices = new();
    private string? _pendingDeleteName;

    public event Action? Closed;
    public event Action? InventoryChanged;

    public DeviceTypeManagerPanel()
    {
        InitializeComponent();
        lstDeviceTypes.ItemsSource = _rows;
        cboPreset.ItemsSource = DeviceTypeService.Presets;
        cboPreset.SelectedIndex = 0;
    }

    public async Task OpenAsync()
    {
        HideDeletePanel();
        txtNewType.Clear();
        Visibility = Visibility.Visible;
        MotionHelper.OpenModal(OverlayRoot, PanelCard);
        await ReloadDataAsync();
    }

    public void ClosePanel()
    {
        HideDeletePanel();
        MotionHelper.CloseModal(OverlayRoot, PanelCard, () =>
        {
            Visibility = Visibility.Collapsed;
            Closed?.Invoke();
        });
    }

    private void OverlayRoot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, OverlayRoot))
        {
            ClosePanel();
        }
    }

    private void PanelCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Chặn lan truyền sự kiện xuống backdrop để không tự đóng khi bấm bên trong panel.
        e.Handled = true;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => ClosePanel();

    private async Task ReloadDataAsync()
    {
        txtSummary.Text = "Đang tải...";
        (List<string> types, List<InventoryDevice> devices) = await Task.Run(() =>
            (_typeService.Load(), _inventoryService.Load()));

        _types = types;
        _devices = devices;

        _rows.Clear();
        foreach (string name in _types)
        {
            int count = _devices.Count(d => string.Equals(d.DeviceType?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            bool locked = DeviceTypeService.IsSystemLocked(name);
            _rows.Add(new DeviceTypeRowVm(name, count, !locked));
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
        if (raw.Length == 0) return;

        if (_types.Any(t => string.Equals(t, raw, StringComparison.OrdinalIgnoreCase)))
        {
            ToastHost.Show("Đã tồn tại", $"Loại thiết bị \"{raw}\" đã có trong danh sách.", ToastKind.Warning);
            return;
        }

        _types.Add(raw);
        _typeService.Save(_types);
        txtNewType.Clear();
        ToastHost.Show("Đã thêm loại", $"Đã thêm \"{raw}\".", ToastKind.Success);
        await ReloadDataAsync();
    }

    private async void BtnApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (cboPreset.SelectedItem is not DeviceTypePreset preset) return;

        MessageBoxResult confirm = MessageBox.Show(
            Window.GetWindow(this),
            $"Áp dụng bộ mẫu \"{preset.DisplayName}\"?\n\nLưu ý: Các loại đang có thiết bị sử dụng vẫn được giữ lại.",
            "Áp dụng bộ mẫu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var inUse = _devices
            .Select(d => d.DeviceType?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        _typeService.Save(preset.Types.Concat(inUse));
        HideDeletePanel();
        ToastHost.Show("Đã áp dụng mẫu", $"Đã nạp bộ mẫu \"{preset.DisplayName}\".", ToastKind.Success);
        await ReloadDataAsync();
    }

    private async void BtnResetDefault_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult confirm = MessageBox.Show(
            Window.GetWindow(this),
            "Khôi phục danh sách 16 loại thiết bị mặc định? (Các loại đang có máy dùng vẫn được giữ lại.)",
            "Khôi phục mặc định",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var inUse = _devices
            .Select(d => d.DeviceType?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);

        _typeService.Save(DeviceTypeService.DefaultTypes.Concat(inUse));
        HideDeletePanel();
        ToastHost.Show("Đã khôi phục", "Đã đưa danh sách loại thiết bị về mặc định.", ToastKind.Success);
        await ReloadDataAsync();
    }

    private void BtnStartRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;
        foreach (DeviceTypeRowVm item in _rows)
        {
            item.IsEditing = ReferenceEquals(item, row);
            if (item.IsEditing) item.EditText = item.Name;
        }
    }

    private void BtnCancelRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DeviceTypeRowVm row })
        {
            row.IsEditing = false;
            row.EditText = row.Name;
        }
    }

    private async void BtnConfirmRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;
        string oldName = row.Name;
        string newName = row.EditText?.Trim() ?? string.Empty;
        if (newName.Length == 0 || string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            row.IsEditing = false;
            return;
        }

        if (_types.Any(t => !string.Equals(t, oldName, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(t, newName, StringComparison.OrdinalIgnoreCase)))
        {
            ToastHost.Show("Trùng tên", $"Loại thiết bị \"{newName}\" đã tồn tại.", ToastKind.Warning);
            return;
        }

        int updatedCount = 0;
        await Task.Run(() =>
        {
            List<InventoryDevice> latest = _inventoryService.Load();
            updatedCount = DeviceTypeService.RenameInInventory(latest, oldName, newName);
            if (updatedCount > 0) _inventoryService.Save(latest);
        });

        for (int i = 0; i < _types.Count; i++)
        {
            if (string.Equals(_types[i], oldName, StringComparison.OrdinalIgnoreCase))
            {
                _types[i] = newName;
            }
        }
        _typeService.Save(_types);
        if (updatedCount > 0) InventoryChanged?.Invoke();
        ToastHost.Show("Đã đổi tên", $"\"{oldName}\" → \"{newName}\" ({updatedCount:N0} thiết bị).", ToastKind.Success);
        await ReloadDataAsync();
    }

    private async void BtnDeleteType_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;

        if (row.DeviceCount == 0)
        {
            _types.RemoveAll(t => string.Equals(t, row.Name, StringComparison.OrdinalIgnoreCase));
            _typeService.Save(_types);
            HideDeletePanel();
            ToastHost.Show("Đã xóa", $"Đã xóa loại \"{row.Name}\".", ToastKind.Success);
            await ReloadDataAsync();
            return;
        }

        _pendingDeleteName = row.Name;
        cboReplaceTarget.ItemsSource = _types
            .Where(t => !string.Equals(t, row.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        cboReplaceTarget.SelectedItem = DeviceTypeService.UnclassifiedType;
        txtDeletePrompt.Text = $"Có {row.DeviceCount:N0} thiết bị đang dùng \"{row.Name}\". Chọn loại thay thế:";
        pnlDeleteReplace.Visibility = Visibility.Visible;
    }

    private async void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_pendingDeleteName)) return;
        string targetName = _pendingDeleteName;
        string replacement = cboReplaceTarget.SelectedItem as string ?? DeviceTypeService.UnclassifiedType;

        btnConfirmDelete.IsEnabled = false;
        try
        {
            int updatedCount = 0;
            await Task.Run(() =>
            {
                List<InventoryDevice> latest = _inventoryService.Load();
                updatedCount = DeviceTypeService.ReplaceInInventory(latest, targetName, replacement);
                if (updatedCount > 0) _inventoryService.Save(latest);
            });

            _types.RemoveAll(t => string.Equals(t, targetName, StringComparison.OrdinalIgnoreCase));
            _typeService.Save(_types);
            if (updatedCount > 0) InventoryChanged?.Invoke();
            HideDeletePanel();
            ToastHost.Show("Đã xóa", $"Đã chuyển {updatedCount:N0} thiết bị sang \"{replacement}\" và xóa \"{targetName}\".", ToastKind.Success);
            await ReloadDataAsync();
        }
        finally
        {
            btnConfirmDelete.IsEnabled = true;
        }
    }

    private void BtnCancelDelete_Click(object sender, RoutedEventArgs e) => HideDeletePanel();

    private void HideDeletePanel()
    {
        _pendingDeleteName = null;
        pnlDeleteReplace.Visibility = Visibility.Collapsed;
    }

    private sealed class DeviceTypeRowVm : INotifyPropertyChanged
    {
        private bool _isEditing;
        private string _editText;

        public string Name { get; }
        public int DeviceCount { get; }
        public bool CanModify { get; }
        public string CountBadge => $"{DeviceCount:N0} TB";
        public Visibility LockBadgeVisibility => CanModify ? Visibility.Collapsed : Visibility.Visible;
        public Visibility NormalVisibility => _isEditing ? Visibility.Collapsed : Visibility.Visible;
        public Visibility EditVisibility => _isEditing ? Visibility.Visible : Visibility.Collapsed;

        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                if (_isEditing == value) return;
                _isEditing = value;
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(NormalVisibility));
                OnPropertyChanged(nameof(EditVisibility));
            }
        }

        public string EditText
        {
            get => _editText;
            set
            {
                if (_editText == value) return;
                _editText = value;
                OnPropertyChanged(nameof(EditText));
            }
        }

        public DeviceTypeRowVm(string name, int deviceCount, bool canModify)
        {
            Name = name;
            DeviceCount = deviceCount;
            CanModify = canModify;
            _editText = name;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
