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
    public sealed record RoleOption(HardwareFormFactorRole Role, string Label)
    {
        public override string ToString() => Label;
    }

    private static readonly IReadOnlyList<RoleOption> HardwareRoleOptions = new[]
    {
        new RoleOption(HardwareFormFactorRole.None, "Không dùng"),
        new RoleOption(HardwareFormFactorRole.DesktopModular, "Desktop"),
        new RoleOption(HardwareFormFactorRole.Laptop, "Laptop"),
        new RoleOption(HardwareFormFactorRole.PrebuiltBox, "MiniPC / IPC / Server")
    };

    private readonly DeviceTypeService _typeService = new();
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly ObservableCollection<DeviceTypeRowVm> _rows = new();
    private List<DeviceTypeDefinition> _definitions = new();
    private List<InventoryDevice> _devices = new();
    private DeviceTypeDefinition? _pendingDelete;
    private bool _isLoadingRows;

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
        if (Window.GetWindow(this) is MainWindow mainWindow)
        {
            OverlayRoot.Background = System.Windows.Media.Brushes.Transparent;
            mainWindow.ShowHostedModal(this, PanelCard);
        }
        else
        {
            Visibility = Visibility.Visible;
            MotionHelper.OpenModal(OverlayRoot, PanelCard);
        }
        await ReloadDataAsync();
    }

    public void ClosePanel()
    {
        HideDeletePanel();
        if (Window.GetWindow(this) is MainWindow mainWindow)
        {
            mainWindow.HideHostedModal(this, PanelCard, () => Closed?.Invoke());
        }
        else
        {
            MotionHelper.CloseModal(OverlayRoot, PanelCard, () =>
            {
                Visibility = Visibility.Collapsed;
                Closed?.Invoke();
            });
        }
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
        _isLoadingRows = true;
        try
        {
            txtSummary.Text = "Đang tải...";
            (List<DeviceTypeDefinition> defs, List<InventoryDevice> devices) = await Task.Run(() =>
                (_typeService.LoadDefinitions(), _inventoryService.Load()));

            _definitions = defs;
            _devices = devices;

            _rows.Clear();
            foreach (DeviceTypeDefinition def in _definitions)
            {
                int count = _devices.Count(d =>
                    (!string.IsNullOrWhiteSpace(d.DeviceTypeId) && string.Equals(d.DeviceTypeId.Trim(), def.Id, StringComparison.OrdinalIgnoreCase)) ||
                    (string.IsNullOrWhiteSpace(d.DeviceTypeId) && string.Equals(d.DeviceType?.Trim(), def.Name, StringComparison.OrdinalIgnoreCase)));
                bool locked = DeviceTypeService.IsSystemLocked(def);
                _rows.Add(new DeviceTypeRowVm(def, count, !locked, HardwareRoleOptions));
            }

            int hwTypeCount = _definitions.Count(d => d.HardwareRole != HardwareFormFactorRole.None);
            txtSummary.Text = $"{_definitions.Count:N0} loại thiết bị · {hwTypeCount:N0} loại bật Phần cứng.";
        }
        finally
        {
            _isLoadingRows = false;
        }
    }

    private void CboHardwareRole_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingRows || sender is not ComboBox { Tag: DeviceTypeRowVm row } || !row.CanModify) return;

        DeviceTypeDefinition? def = _definitions.FirstOrDefault(d => string.Equals(d.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        if (def is null || def.HardwareRole == row.SelectedRole) return;

        def.HardwareRole = row.SelectedRole;
        _typeService.SaveDefinitions(_definitions);
        int hwTypeCount = _definitions.Count(d => d.HardwareRole != HardwareFormFactorRole.None);
        txtSummary.Text = $"{_definitions.Count:N0} loại thiết bị · {hwTypeCount:N0} loại bật Phần cứng.";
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

        if (_definitions.Any(t => string.Equals(t.Name, raw, StringComparison.OrdinalIgnoreCase)))
        {
            ToastHost.Show("Đã tồn tại", $"Loại thiết bị \"{raw}\" đã có trong danh sách.", ToastKind.Warning);
            return;
        }

        DeviceTypeDefinition created = DeviceTypeService.CreateDefinition(raw);
        _definitions.Add(created);
        _typeService.SaveDefinitions(_definitions);
        txtNewType.Clear();
        string hwHint = created.HardwareRole != HardwareFormFactorRole.None ? " (đã tự bật Phần cứng)" : string.Empty;
        ToastHost.Show("Đã thêm loại", $"Đã thêm \"{raw}\"{hwHint}.", ToastKind.Success);
        await ReloadDataAsync();
    }

    private async void BtnApplyPreset_Click(object sender, RoutedEventArgs e)
    {
        if (cboPreset.SelectedItem is not DeviceTypePreset preset) return;

        MessageBoxResult confirm = MessageBox.Show(
            Window.GetWindow(this),
            $"Áp dụng bộ mẫu \"{preset.DisplayName}\"?\n\nLưu ý: Các loại đang có thiết bị sử dụng và cấu hình Phần cứng hiện có vẫn được giữ lại.",
            "Áp dụng bộ mẫu",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var existingByName = _definitions
            .GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var merged = new List<DeviceTypeDefinition>();
        foreach (string name in preset.Types)
        {
            merged.Add(existingByName.TryGetValue(name.Trim(), out DeviceTypeDefinition? existing)
                ? existing.Clone()
                : DeviceTypeService.CreateDefinition(name));
        }

        foreach (DeviceTypeDefinition def in _definitions)
        {
            bool inUse = _devices.Any(d =>
                string.Equals(d.DeviceTypeId?.Trim(), def.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.DeviceType?.Trim(), def.Name, StringComparison.OrdinalIgnoreCase));
            if (inUse && merged.All(m => !string.Equals(m.Name, def.Name, StringComparison.OrdinalIgnoreCase)))
            {
                merged.Add(def.Clone());
            }
        }

        _typeService.SaveDefinitions(merged);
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

        var merged = DeviceTypeService.BuildDefaultDefinitions();
        foreach (DeviceTypeDefinition def in _definitions)
        {
            bool inUse = _devices.Any(d =>
                string.Equals(d.DeviceTypeId?.Trim(), def.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.DeviceType?.Trim(), def.Name, StringComparison.OrdinalIgnoreCase));
            if (inUse && merged.All(m => !string.Equals(m.Name, def.Name, StringComparison.OrdinalIgnoreCase)))
            {
                merged.Add(def.Clone());
            }
        }

        _typeService.SaveDefinitions(merged);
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

        if (_definitions.Any(t => !string.Equals(t.Id, row.Id, StringComparison.OrdinalIgnoreCase) &&
                                  string.Equals(t.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            ToastHost.Show("Trùng tên", $"Loại thiết bị \"{newName}\" đã tồn tại.", ToastKind.Warning);
            return;
        }

        int updatedCount = 0;
        await Task.Run(() =>
        {
            List<InventoryDevice> latest = _inventoryService.Load();
            List<InventoryDevice> baseline = latest.Select(d => d.Clone()).ToList();
            updatedCount = DeviceTypeService.RenameInInventory(latest, row.Id, oldName, newName);
            if (updatedCount > 0) _inventoryService.SaveMerged(baseline, latest);
        });

        DeviceTypeDefinition? target = _definitions.FirstOrDefault(d => string.Equals(d.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            target.Name = newName;
        }
        _typeService.SaveDefinitions(_definitions);
        if (updatedCount > 0) InventoryChanged?.Invoke();
        ToastHost.Show("Đã đổi tên", $"\"{oldName}\" → \"{newName}\" ({updatedCount:N0} thiết bị).", ToastKind.Success);
        await ReloadDataAsync();
    }

    private async void BtnDeleteType_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DeviceTypeRowVm row } || !row.CanModify) return;

        if (row.DeviceCount == 0)
        {
            _definitions.RemoveAll(t => string.Equals(t.Id, row.Id, StringComparison.OrdinalIgnoreCase));
            _typeService.SaveDefinitions(_definitions);
            HideDeletePanel();
            ToastHost.Show("Đã xóa", $"Đã xóa loại \"{row.Name}\".", ToastKind.Success);
            await ReloadDataAsync();
            return;
        }

        _pendingDelete = _definitions.FirstOrDefault(d => string.Equals(d.Id, row.Id, StringComparison.OrdinalIgnoreCase));
        cboReplaceTarget.ItemsSource = _definitions
            .Where(t => !string.Equals(t.Id, row.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();
        cboReplaceTarget.SelectedItem = _definitions.FirstOrDefault(t => string.Equals(t.Id, DeviceTypeService.UnclassifiedId, StringComparison.OrdinalIgnoreCase));
        txtDeletePrompt.Text = $"Có {row.DeviceCount:N0} thiết bị đang dùng \"{row.Name}\". Chọn loại thay thế:";
        pnlDeleteReplace.Visibility = Visibility.Visible;
    }

    private async void BtnConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingDelete is null) return;
        DeviceTypeDefinition target = _pendingDelete;
        DeviceTypeDefinition? replacement = cboReplaceTarget.SelectedItem as DeviceTypeDefinition;
        string replacementName = replacement?.Name ?? DeviceTypeService.UnclassifiedType;
        string replacementId = replacement?.Id ?? DeviceTypeService.UnclassifiedId;

        btnConfirmDelete.IsEnabled = false;
        try
        {
            int updatedCount = 0;
            await Task.Run(() =>
            {
                List<InventoryDevice> latest = _inventoryService.Load();
                List<InventoryDevice> baseline = latest.Select(d => d.Clone()).ToList();
                updatedCount = DeviceTypeService.ReplaceInInventory(latest, target.Id, target.Name, replacementId, replacementName);
                if (updatedCount > 0) _inventoryService.SaveMerged(baseline, latest);
            });

            _definitions.RemoveAll(t => string.Equals(t.Id, target.Id, StringComparison.OrdinalIgnoreCase));
            _typeService.SaveDefinitions(_definitions);
            if (updatedCount > 0) InventoryChanged?.Invoke();
            HideDeletePanel();
            ToastHost.Show("Đã xóa", $"Đã chuyển {updatedCount:N0} thiết bị sang \"{replacementName}\" và xóa \"{target.Name}\".", ToastKind.Success);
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
        _pendingDelete = null;
        pnlDeleteReplace.Visibility = Visibility.Collapsed;
    }

    private sealed class DeviceTypeRowVm : INotifyPropertyChanged
    {
        private bool _isEditing;
        private string _editText;
        private HardwareFormFactorRole _selectedRole;

        public string Id { get; }
        public string Name { get; }
        public int DeviceCount { get; }
        public bool CanModify { get; }
        public IReadOnlyList<RoleOption> RoleOptions { get; }
        public string CountBadge => $"{DeviceCount:N0} TB";
        public Visibility LockBadgeVisibility => CanModify ? Visibility.Collapsed : Visibility.Visible;
        public Visibility RolePickerVisibility => CanModify ? Visibility.Visible : Visibility.Hidden;
        public double RoleOpacity => _selectedRole == HardwareFormFactorRole.None ? 0.62 : 1.0;
        public Visibility NormalVisibility => _isEditing ? Visibility.Collapsed : Visibility.Visible;
        public Visibility EditVisibility => _isEditing ? Visibility.Visible : Visibility.Collapsed;

        public HardwareFormFactorRole SelectedRole
        {
            get => _selectedRole;
            set
            {
                if (_selectedRole == value) return;
                _selectedRole = value;
                OnPropertyChanged(nameof(SelectedRole));
                OnPropertyChanged(nameof(RoleOpacity));
            }
        }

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

        public DeviceTypeRowVm(DeviceTypeDefinition def, int deviceCount, bool canModify, IReadOnlyList<RoleOption> roleOptions)
        {
            Id = def.Id;
            Name = def.Name;
            DeviceCount = deviceCount;
            CanModify = canModify;
            RoleOptions = roleOptions;
            _editText = def.Name;
            _selectedRole = def.HardwareRole;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
