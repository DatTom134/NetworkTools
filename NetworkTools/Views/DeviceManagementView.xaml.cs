using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Trang riêng quản lý tập trung theo Thiết bị (1 thiết bị hỗ trợ 0, 1 hoặc nhiều IP và thuộc tính mở rộng).
/// </summary>
public partial class DeviceManagementView : UserControl
{
    private readonly DeviceTypeService _deviceTypeService = new();
    private List<string> _deviceTypeOptions = new();

    private static readonly IReadOnlyList<string> AllocationStateOptions = DeviceDeletionHelper.StandardAllocationStates;

    public static readonly DependencyProperty IsMultiSelectModeProperty =
        DependencyProperty.Register(
            nameof(IsMultiSelectMode),
            typeof(bool),
            typeof(DeviceManagementView),
            new PropertyMetadata(false));

    public bool IsMultiSelectMode
    {
        get => (bool)GetValue(IsMultiSelectModeProperty);
        set => SetValue(IsMultiSelectModeProperty, value);
    }

    private readonly HashSet<Guid> _checkedDeviceIds = new();
    private const string BatchKeepOption = "— Giữ nguyên —";

    public event Action? WatchlistUpdated;
    public event Action<InventoryDevice>? OpenHardwareRequested;

    private void OpenHostedModal(FrameworkElement overlay, FrameworkElement card)
    {
        if (Application.Current?.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ShowHostedModal(overlay, card);
        }
        else
        {
            MotionHelper.OpenModal(overlay, card);
        }
    }

    private void CloseHostedModal(FrameworkElement overlay, FrameworkElement card)
    {
        if (Application.Current?.MainWindow is MainWindow mainWindow)
        {
            mainWindow.HideHostedModal(overlay, card);
        }
        else
        {
            MotionHelper.CloseModal(overlay, card);
        }
    }
    private readonly DeviceInventoryService _service = new();
    private readonly DeviceAuditLogService _auditLogService = new();
    private readonly DepartmentService _departmentService = new();
    private readonly ObservableCollection<InventoryDevice> _devices = new();
    private readonly ObservableCollection<string> _editingAssignedIps = new();
    private readonly ObservableCollection<string> _editingComponents = new();
    private readonly ObservableCollection<CustomAttrRow> _editingAttributes = new();
    private readonly ObservableCollection<DepartmentRow> _departmentRows = new();
    private readonly ICollectionView _devicesView;
    private List<InventoryDevice> _baselineSnapshot = new();
    private List<DeviceTypeDefinition> _cachedTypeDefinitions = new();
    private List<string> _savedDepartments = new();
    private InventoryDevice? _editingDevice;
    private string? _loadedStorageStamp;
    private bool _isLoading;
    private bool _isRevertingSelection;
    private string _editorBaselineSignature = string.Empty;

    private string BuildEditorSignature() => string.Join("\x1f",
        txtEditHostname?.Text?.Trim() ?? string.Empty,
        cmbEditDeviceType?.SelectedItem as string ?? string.Empty,
        cmbEditAllocationState?.SelectedItem as string ?? string.Empty,
        cmbEditIpAssignmentMode?.SelectedValue as string ?? DhcpSubnetHelper.ModeAuto,
        txtEditAssetTag?.Text?.Trim() ?? string.Empty,
        txtEditOwner?.Text?.Trim() ?? string.Empty,
        cmbEditDepartment?.Text?.Trim() ?? string.Empty,
        txtEditLocation?.Text?.Trim() ?? string.Empty,
        txtEditCidr?.Text?.Trim() ?? string.Empty,
        txtEditMac?.Text?.Trim() ?? string.Empty,
        txtEditManufacturer?.Text?.Trim() ?? string.Empty,
        txtEditNotes?.Text?.Trim() ?? string.Empty,
        chkEditWatchlist?.IsChecked == true ? "1" : "0",
        string.Join(",", _editingAssignedIps),
        string.Join(",", _editingComponents),
        string.Join(";", _editingAttributes.Select(a => $"{a.Key}={a.Value}")));

    private bool IsEditorDirty() =>
        !string.IsNullOrEmpty(_editorBaselineSignature) &&
        !string.Equals(BuildEditorSignature(), _editorBaselineSignature, StringComparison.Ordinal);

    private void UpdateQuickActionAvailability(InventoryDevice? device)
    {
        if (device is null)
        {
            btnQuickPingDevice.IsEnabled = false;
            btnQuickWolDevice.IsEnabled = false;
            btnQuickPingDevice.ToolTip = "Chọn thiết bị có IPv4 hợp lệ để Ping nhanh";
            btnQuickWolDevice.ToolTip = "Chọn thiết bị có địa chỉ MAC thật để gửi gói WoL";
            return;
        }

        bool hasValidIp = device.AllAssignedIps.Any(ip =>
            !string.IsNullOrWhiteSpace(ip) &&
            ip.Trim() != "—" &&
            IPAddress.TryParse(ip.Trim(), out IPAddress? parsed) &&
            parsed.AddressFamily == AddressFamily.InterNetwork);
        bool hasRealMac = MacAddressHelper.IsRealMac(device.MacAddress);

        btnQuickPingDevice.IsEnabled = hasValidIp;
        btnQuickPingDevice.ToolTip = hasValidIp
            ? "Ping kiểm tra nhanh các IP đang gắn với thiết bị này"
            : "Thiết bị chưa có địa chỉ IPv4 hợp lệ để Ping";

        btnQuickWolDevice.IsEnabled = hasRealMac;
        btnQuickWolDevice.ToolTip = hasRealMac
            ? "Gửi gói Magic Packet bật máy từ xa (Wake-on-LAN)"
            : "Thiết bị chưa có địa chỉ MAC thật để gửi gói Wake-on-LAN";
    }

    public DeviceManagementView()
    {
        InitializeComponent();
        _devicesView = CollectionViewSource.GetDefaultView(_devices);
        _devicesView.Filter = FilterDevice;
        _devicesView.SortDescriptions.Add(new SortDescription(nameof(InventoryDevice.Hostname), ListSortDirection.Ascending));
        _devicesView.SortDescriptions.Add(new SortDescription(nameof(InventoryDevice.Ipv4SortKey), ListSortDirection.Ascending));
        lstMasterDevices.ItemsSource = _devicesView;
        lstAssignedIps.ItemsSource = _editingAssignedIps;
        lstAttachedComponents.ItemsSource = _editingComponents;
        lstEditCustomAttributes.ItemsSource = _editingAttributes;
        lstDepartments.ItemsSource = _departmentRows;
        _savedDepartments = _departmentService.Load();
        _cachedTypeDefinitions = _deviceTypeService.LoadDefinitions();
        _deviceTypeOptions = _cachedTypeDefinitions.Select(d => d.Name).ToList();
        cmbEditDeviceType.ItemsSource = _deviceTypeOptions;
        cmbEditDeviceType.SelectedItem = DeviceTypeService.UnclassifiedType;
        DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        DeviceTypeModalPanel.InventoryChanged += OnDeviceTypeInventoryChanged;
        Loaded += (_, _) =>
        {
            DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
            DeviceTypeModalPanel.InventoryChanged -= OnDeviceTypeInventoryChanged;
            DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
            DeviceTypeModalPanel.InventoryChanged += OnDeviceTypeInventoryChanged;
        };
        Unloaded += (_, _) =>
        {
            DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
            DeviceTypeModalPanel.InventoryChanged -= OnDeviceTypeInventoryChanged;
        };
        cmbEditAllocationState.ItemsSource = AllocationStateOptions;
        cmbEditAllocationState.SelectedItem = "Đang sử dụng";
        cmbEditIpAssignmentMode.ItemsSource = DhcpSubnetHelper.AssignmentOptions;
        cmbEditIpAssignmentMode.SelectedValuePath = nameof(IpAssignmentOption.Key);
        cmbEditIpAssignmentMode.SelectedValue = DhcpSubnetHelper.ModeAuto;
        RefreshDepartmentOptions();
        EnterCreateMode();
        PreviewKeyDown += DeviceManagementView_PreviewKeyDown;
    }

    private void DeviceManagementView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var mods = System.Windows.Input.Keyboard.Modifiers;
        bool ctrl = (mods & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control;
        bool shift = (mods & System.Windows.Input.ModifierKeys.Shift) == System.Windows.Input.ModifierKeys.Shift;
        bool alt = (mods & System.Windows.Input.ModifierKeys.Alt) == System.Windows.Input.ModifierKeys.Alt;

        if (ctrl && shift && e.Key == System.Windows.Input.Key.S)
        {
            e.Handled = true;
            _ = SaveCurrentDeviceAsync(moveToNext: true);
        }
        else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.N)
        {
            e.Handled = true;
            BtnNewDevice_Click(this, new RoutedEventArgs());
        }
        else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.D)
        {
            if (_editingDevice is not null)
            {
                e.Handled = true;
                BtnDuplicateDevice_Click(this, new RoutedEventArgs());
            }
        }
        else if (ctrl && !shift && !alt && e.Key == System.Windows.Input.Key.M)
        {
            e.Handled = true;
            ToggleMultiSelectMode();
        }
        else if (e.Key == System.Windows.Input.Key.Escape && IsMultiSelectMode)
        {
            e.Handled = true;
            SetMultiSelectMode(false);
        }
        else if (alt && !ctrl && (e.Key == System.Windows.Input.Key.Down || e.Key == System.Windows.Input.Key.Up))
        {
            e.Handled = true;
            MoveSelectionBy(e.Key == System.Windows.Input.Key.Down ? 1 : -1);
        }
        else if (!ctrl && !alt && !shift && e.Key == System.Windows.Input.Key.Delete)
        {
            if (_pendingDeletePlan is not null)
            {
                e.Handled = true;
                return;
            }

            if (IsTextInputFocused())
            {
                return;
            }

            if (_editingDevice is not null)
            {
                e.Handled = true;
                _ = RequestDeleteCurrentDeviceAsync(alwaysConfirm: true);
            }
        }
    }

    private static bool IsTextInputFocused()
    {
        DependencyObject? focused = System.Windows.Input.Keyboard.FocusedElement as DependencyObject;
        if (focused is TextBox || focused is PasswordBox || focused is System.Windows.Controls.Primitives.TextBoxBase)
        {
            return true;
        }
        return false;
    }

    private void MoveSelectionBy(int delta)
    {
        List<InventoryDevice> visible = _devicesView.Cast<InventoryDevice>().ToList();
        if (visible.Count == 0) return;

        int currentIdx = _editingDevice is not null ? visible.FindIndex(d => d.DeviceId == _editingDevice.DeviceId) : -1;
        int targetIdx = currentIdx < 0 ? 0 : Math.Clamp(currentIdx + delta, 0, visible.Count - 1);
        InventoryDevice next = visible[targetIdx];
        lstMasterDevices.SelectedItem = next;
        lstMasterDevices.ScrollIntoView(next);
    }

    private void BtnToggleMultiSelect_Click(object sender, RoutedEventArgs e) => ToggleMultiSelectMode();

    private void ToggleMultiSelectMode() => SetMultiSelectMode(!IsMultiSelectMode);

    private void SetMultiSelectMode(bool enabled)
    {
        IsMultiSelectMode = enabled;
        btnToggleMultiSelect.Content = enabled ? "Đang chọn nhiều" : "Chọn nhiều";
        pnlBatchSelectTools.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        pnlBatchActionBar.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled)
        {
            _checkedDeviceIds.Clear();
        }
        UpdateBatchActionBar();
        _devicesView.Refresh();
    }

    private void BatchCardCheckBox_Loaded(object sender, RoutedEventArgs e) => SyncCheckBoxState(sender as CheckBox);
    private void BatchCardCheckBox_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => SyncCheckBoxState(sender as CheckBox);

    private void SyncCheckBoxState(CheckBox? cb)
    {
        if (cb?.Tag is Guid id)
        {
            cb.IsChecked = _checkedDeviceIds.Contains(id);
        }
    }

    private void BatchCardCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: Guid id } cb)
        {
            if (cb.IsChecked == true) _checkedDeviceIds.Add(id);
            else _checkedDeviceIds.Remove(id);
            UpdateBatchActionBar();
        }
    }

    private void BtnBatchSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (InventoryDevice d in _devicesView.Cast<InventoryDevice>())
        {
            _checkedDeviceIds.Add(d.DeviceId);
        }
        _devicesView.Refresh();
        UpdateBatchActionBar();
    }

    private void BtnBatchClearSelection_Click(object sender, RoutedEventArgs e)
    {
        _checkedDeviceIds.Clear();
        _devicesView.Refresh();
        UpdateBatchActionBar();
    }

    private void BtnCancelBatch_Click(object sender, RoutedEventArgs e) => SetMultiSelectMode(false);

    private void UpdateBatchActionBar()
    {
        int count = _checkedDeviceIds.Count;
        txtBatchCount.Text = $"Đã chọn {count:N0} thiết bị";
        btnOpenBatchEdit.IsEnabled = count > 0;
    }

    private void BtnOpenBatchEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_checkedDeviceIds.Count == 0) return;

        txtBatchModalSubtitle.Text = $"Áp dụng cho {_checkedDeviceIds.Count:N0} thiết bị đã chọn. Để trống hoặc chọn \"{BatchKeepOption}\" để giữ nguyên dữ liệu cũ.";

        var types = new List<string> { BatchKeepOption };
        types.AddRange(_deviceTypeOptions);
        cmbBatchDeviceType.ItemsSource = types;
        cmbBatchDeviceType.SelectedIndex = 0;

        var depts = new List<string> { BatchKeepOption };
        depts.AddRange(_savedDepartments.Where(d => !DepartmentService.IsSystemDefault(d)));
        depts.Add(DepartmentService.DefaultLabel);
        cmbBatchDepartment.ItemsSource = depts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        cmbBatchDepartment.SelectedIndex = 0;

        var states = new List<string> { BatchKeepOption };
        states.AddRange(AllocationStateOptions);
        cmbBatchAllocationState.ItemsSource = states;
        cmbBatchAllocationState.SelectedIndex = 0;

        cmbBatchWatchlist.SelectedIndex = 0;
        cmbBatchIpAssignmentMode.SelectedIndex = 0;
        txtBatchLocation.Clear();

        OpenHostedModal(BatchEditModalOverlay, BatchEditModalCard);
    }

    private void BtnCloseBatchEditModal_Click(object sender, RoutedEventArgs e) =>
        CloseHostedModal(BatchEditModalOverlay, BatchEditModalCard);

    private void BatchEditModalOverlay_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, BatchEditModalOverlay))
        {
            CloseHostedModal(BatchEditModalOverlay, BatchEditModalCard);
        }
    }

    private async void BtnConfirmBatchApply_Click(object sender, RoutedEventArgs e)
    {
        if (_checkedDeviceIds.Count == 0) return;

        string? newType = cmbBatchDeviceType.SelectedItem as string;
        if (newType == BatchKeepOption) newType = null;
        string? newDept = cmbBatchDepartment.SelectedItem as string;
        if (newDept == BatchKeepOption) newDept = null;
        string? newState = cmbBatchAllocationState.SelectedItem as string;
        if (newState == BatchKeepOption) newState = null;
        string watchlistTag = (cmbBatchWatchlist.SelectedItem as ComboBoxItem)?.Tag as string ?? "Keep";
        string ipModeTag = (cmbBatchIpAssignmentMode.SelectedItem as ComboBoxItem)?.Tag as string ?? "Keep";
        string? newLocation = string.IsNullOrWhiteSpace(txtBatchLocation.Text) ? null : txtBatchLocation.Text.Trim();

        if (newType is null && newDept is null && newState is null && watchlistTag == "Keep" && ipModeTag == "Keep" && newLocation is null)
        {
            await AppDialog.InfoAsync(this, "Chưa chọn trường nào", "Hãy chọn ít nhất 1 thuộc tính cần cập nhật trước khi bấm Áp dụng.");
            return;
        }

        string? newTypeId = newType is not null
            ? DeviceTypeService.ResolveTypeId(_cachedTypeDefinitions, newType)
            : null;
        int count = _checkedDeviceIds.Count;
        CloseHostedModal(BatchEditModalOverlay, BatchEditModalCard);

        var targetIds = new HashSet<Guid>(_checkedDeviceIds);
        foreach (InventoryDevice dev in _devices)
        {
            if (!targetIds.Contains(dev.DeviceId)) continue;
            if (newType is not null)
            {
                dev.DeviceType = newType;
                dev.DeviceTypeId = newTypeId;
            }
            if (newDept is not null)
            {
                dev.Department = newDept;
            }
            if (newState is not null)
            {
                dev.AllocationState = newState;
                if (DeviceDeletionHelper.ShouldAutoDisableWatchlist(newState))
                {
                    dev.IsWatchlisted = false;
                }
            }
            if (watchlistTag == "On" && !DeviceDeletionHelper.ShouldAutoDisableWatchlist(dev.AllocationState))
            {
                dev.IsWatchlisted = true;
            }
            else if (watchlistTag == "Off")
            {
                dev.IsWatchlisted = false;
            }
            if (newLocation is not null)
            {
                dev.Location = newLocation;
            }
            if (ipModeTag != "Keep")
            {
                dev.IpAssignmentMode = DhcpSubnetHelper.NormalizeAssignmentMode(ipModeTag);
            }
        }

        await PersistChangesAsync("BatchEditDevices");
        WatchlistUpdated?.Invoke();
        if (_editingDevice is not null && targetIds.Contains(_editingDevice.DeviceId))
        {
            LoadDeviceIntoEditor(_editingDevice);
        }
        SetMultiSelectMode(false);
        ToastHost.Show("Cập nhật hàng loạt thành công", $"Đã áp dụng thay đổi cho {count:N0} thiết bị.", ToastKind.Success);
    }

    private void DeviceManagementView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (MasterDetailGrid is null)
        {
            return;
        }

        MasterDetailGrid.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width < 760 ? 230 : 320);
        UpdateDepartmentModalSize(e.NewSize.Width, e.NewSize.Height);
    }

    private void OnDeviceTypesChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            string? current = cmbEditDeviceType.SelectedItem as string;
            _cachedTypeDefinitions = _deviceTypeService.LoadDefinitions();
            _deviceTypeOptions = _cachedTypeDefinitions.Select(d => d.Name).ToList();
            ApplyDeviceTypeSelectionPreservingUnknown(current);
        }));
    }

    private async void OnDeviceTypeInventoryChanged()
    {
        Guid? editingId = _editingDevice?.DeviceId;
        await ReloadFromStorageAsync();
        if (editingId.HasValue)
        {
            InventoryDevice? refreshed = _devices.FirstOrDefault(d => d.DeviceId == editingId.Value);
            if (refreshed is not null)
            {
                lstMasterDevices.SelectedItem = refreshed;
                LoadDeviceIntoEditor(refreshed);
            }
        }
    }

    private void ApplyDeviceTypeSelectionPreservingUnknown(string? deviceType)
    {
        string target = string.IsNullOrWhiteSpace(deviceType)
            ? DeviceTypeService.UnclassifiedType
            : deviceType.Trim();
        List<string> merged = DeviceTypeService.MergeWithExtra(_deviceTypeOptions, target);
        cmbEditDeviceType.ItemsSource = merged;
        cmbEditDeviceType.SelectedItem = merged.FirstOrDefault(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase))
            ?? DeviceTypeService.UnclassifiedType;
    }

    private async void BtnManageDeviceTypes_Click(object sender, RoutedEventArgs e)
    {
        await DeviceTypeModalPanel.OpenAsync();
    }

    private void UpdateDepartmentModalSize(double viewWidth, double viewHeight)
    {
        if (DepartmentModalCard is null || viewWidth <= 0 || viewHeight <= 0) return;

        if (viewWidth >= 1000)
        {
            DepartmentModalCard.Width = Math.Clamp(viewWidth * 0.42, 460, 560);
            DepartmentModalCard.MaxHeight = Math.Min(580, Math.Max(360, viewHeight * 0.75));
        }
        else
        {
            DepartmentModalCard.Width = Math.Max(340, viewWidth - 48);
            DepartmentModalCard.MaxHeight = Math.Max(320, viewHeight - 48);
        }
    }

    public void SelectDevice(Guid deviceId, string? ipAddress = null)
    {
        InventoryDevice? match = _devices.FirstOrDefault(d => deviceId != Guid.Empty && d.DeviceId == deviceId)
            ?? (!string.IsNullOrWhiteSpace(ipAddress)
                ? _devices.FirstOrDefault(d => d.AllAssignedIps.Any(ip => string.Equals(ip, ipAddress, StringComparison.OrdinalIgnoreCase)))
                : null);

        if (match is null)
        {
            return;
        }

        if (!match.IsManagedDevice && rbFilterAll is not null)
        {
            rbFilterAll.IsChecked = true;
            RefreshDeviceListWithSnapshot();
        }
        else if (!FilterDevice(match))
        {
            if (txtDeviceListSearch is not null) txtDeviceListSearch.Clear();
            if (cmbFilterDepartment is not null) cmbFilterDepartment.SelectedIndex = 0;
            RefreshDeviceListWithSnapshot();
        }

        lstMasterDevices.SelectedItem = match;
        lstMasterDevices.ScrollIntoView(match);
    }

    public async Task OpenOrPrefillFromScanResultAsync(HostScanResult scanResult, string? scanCidr = null)
    {
        await ReloadFromStorageAsync(forceReload: true);

        InventoryDevice? existing = _devices.FirstOrDefault(d =>
            d.AllAssignedIps.Any(ip => string.Equals(ip, scanResult.IpAddress, StringComparison.OrdinalIgnoreCase)));

        if (existing is not null)
        {
            SelectDevice(existing.DeviceId, scanResult.IpAddress);
            ToastHost.Show("Đã mở thiết bị", $"Đang chỉnh sửa hồ sơ cho IP {scanResult.IpAddress}.", ToastKind.Info);
            return;
        }

        EnterCreateMode();
        _editingAssignedIps.Clear();
        if (!string.IsNullOrWhiteSpace(scanResult.IpAddress) && scanResult.IpAddress != "—")
        {
            _editingAssignedIps.Add(scanResult.IpAddress.Trim());
        }

        txtEditHostname.Text = string.IsNullOrWhiteSpace(scanResult.Hostname) || scanResult.Hostname == "—"
            ? string.Empty
            : scanResult.Hostname.Trim();
        txtEditMac.Text = string.IsNullOrWhiteSpace(scanResult.MacAddress) || scanResult.MacAddress == "—"
            ? string.Empty
            : scanResult.MacAddress.Trim();
        txtEditManufacturer.Text = string.IsNullOrWhiteSpace(scanResult.Manufacturer) || scanResult.Manufacturer == "—"
            ? string.Empty
            : scanResult.Manufacturer.Trim();
        txtEditCidr.Text = scanCidr?.Trim() ?? string.Empty;
        txtEditHostname.Focus();
        ToastHost.Show("Tạo hồ sơ từ kết quả Scan", $"Đã điền sẵn IP {scanResult.IpAddress}. Nhập Tên thiết bị rồi nhấn Lưu thiết bị.", ToastKind.Info);
    }

    public async Task ReloadFromStorageAsync(bool forceReload = false)
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        bool showSkeleton = _devices.Count == 0;
        if (showSkeleton)
        {
            skeletonDeviceCards?.ScheduleShow(delayMs: 150);
        }

        try
        {
            string stamp = await Task.Run(() => _service.GetStorageStamp());
            if (!forceReload && string.Equals(stamp, _loadedStorageStamp, StringComparison.Ordinal))
            {
                return;
            }

            List<InventoryDevice> loaded = await Task.Run(() => _service.Load());
            _devices.Clear();
            foreach (InventoryDevice d in loaded)
            {
                _devices.Add(d);
            }

            _baselineSnapshot = loaded.Select(CloneDevice).ToList();
            _loadedStorageStamp = stamp;
            RefreshDuplicateHostnameCounts();
            RefreshDepartmentOptions();
            _devicesView.Refresh();
            UpdateListCount();

            if (_editingDevice is not null)
            {
                InventoryDevice? matched = _devices.FirstOrDefault(d => d.DeviceId == _editingDevice.DeviceId)
                    ?? _devices.FirstOrDefault(d => string.Equals(d.IpAddress, _editingDevice.IpAddress, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    lstMasterDevices.SelectedItem = matched;
                }
                else
                {
                    EnterCreateMode();
                }
            }
        }
        finally
        {
            if (showSkeleton)
            {
                skeletonDeviceCards?.HideAndReveal(lstMasterDevices);
            }
            _isLoading = false;
        }
    }

    private System.Windows.Threading.DispatcherTimer? _searchDebounceTimer;
    private string _activeSearchQuery = string.Empty;
    private string _activeDepartmentFilter = string.Empty;
    private bool _filterManagedOnly = true;
    private bool _filterPendingOnly;
    private bool _hideStaleDhcp = true;
    private string _triageFilterMode = "All";
    private List<string> _dhcpCidrs = new();
    private List<string> _staticExceptionRanges = new();
    private bool _isRefreshingDepartments;

    private void RefreshDepartmentOptions()
    {
        if (cmbFilterDepartment is null || cmbEditDepartment is null) return;

        _isRefreshingDepartments = true;
        try
        {
            _savedDepartments = _departmentService.Load();
            List<string> departments = _savedDepartments
                .Concat(_devices.Select(d => d.Department?.Trim() ?? string.Empty))
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            string currentFilter = cmbFilterDepartment.SelectedItem as string ?? "Tất cả bộ phận";
            var filterItems = new List<string> { "Tất cả bộ phận" };
            filterItems.AddRange(departments);
            cmbFilterDepartment.ItemsSource = filterItems;
            cmbFilterDepartment.SelectedItem = filterItems.Contains(currentFilter) ? currentFilter : "Tất cả bộ phận";

            string currentEditText = cmbEditDepartment.Text;
            cmbEditDepartment.ItemsSource = departments;
            cmbEditDepartment.Text = currentEditText;
        }
        finally
        {
            _isRefreshingDepartments = false;
        }
    }

    private void CmbFilterDepartment_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingDepartments || _isLoading) return;
        RefreshDeviceListWithSnapshot();
    }

    private void RefreshDeviceListWithSnapshot()
    {
        _activeSearchQuery = txtDeviceListSearch?.Text?.Trim() ?? string.Empty;
        string? deptSel = cmbFilterDepartment?.SelectedItem as string;
        _activeDepartmentFilter = string.IsNullOrWhiteSpace(deptSel) || deptSel == "Tất cả bộ phận" ? string.Empty : deptSel;
        _filterManagedOnly = rbFilterManaged?.IsChecked == true;
        _filterPendingOnly = rbFilterPending?.IsChecked == true;
        _hideStaleDhcp = chkHideStaleDhcp?.IsChecked == true;
        _triageFilterMode = rbTriageVerify?.IsChecked == true ? "Verify"
            : rbTriageDead?.IsChecked == true ? "Dead"
            : rbTriageUnknownMac?.IsChecked == true ? "UnknownMac"
            : "All";
        _devicesView.Refresh();
        UpdateListCount();
    }

    private void TriageFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading || !IsLoaded) return;
        RefreshDeviceListWithSnapshot();
    }

    private void ChkHideStaleDhcp_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoading || !IsLoaded) return;
        RefreshDeviceListWithSnapshot();
    }

    private async void BtnCleanStaleDhcp_Click(object sender, RoutedEventArgs e)
    {
        AppSettings settings = AppSettingsService.Load();
        _dhcpCidrs = settings.DhcpCidrs ?? new List<string>();
        _staticExceptionRanges = settings.StaticExceptionRanges ?? new List<string>();
        if (_dhcpCidrs.Count == 0)
        {
            await AppDialog.InfoAsync(
                Window.GetWindow(this),
                "Chưa cấu hình dải DHCP",
                "Vào Cài đặt → Dữ liệu & Lưu trữ → Dải mạng cấp phát động (DHCP CIDR) để khai báo dải IP (ví dụ: 192.168.111.0/24).");
            return;
        }

        DateTime now = DateTime.Now;
        List<InventoryDevice> stale = _devices
            .Where(d => DhcpSubnetHelper.IsStaleEmptyDhcpDevice(d, _dhcpCidrs, now, staticExceptionRanges: _staticExceptionRanges))
            .ToList();

        if (stale.Count == 0)
        {
            await AppDialog.InfoAsync(
                Window.GetWindow(this),
                "Danh sách đã sạch",
                $"Không tìm thấy thẻ DHCP rỗng không hoạt động nào trong dải: {string.Join(", ", _dhcpCidrs)}.");
            return;
        }

        bool confirmed = await AppDialog.ConfirmAsync(
            Window.GetWindow(this),
            "Dọn thẻ DHCP rỗng?",
            $"Sẽ xóa {stale.Count:N0} thẻ IP rỗng không hoạt động thuộc dải DHCP ({string.Join(", ", _dhcpCidrs)}).\n\nCác thiết bị đã có Tên máy, Mã tài sản, Người phụ trách, Bộ phận hoặc Loại thiết bị sẽ được giữ nguyên.",
            confirmText: $"Xóa {stale.Count:N0} thẻ",
            cancelText: "Hủy",
            tone: AppDialogTone.Warning);
        if (!confirmed) return;

        var removedIds = stale.Select(d => d.DeviceId).ToHashSet();
        foreach (InventoryDevice item in stale)
        {
            _devices.Remove(item);
            _checkedDeviceIds.Remove(item.DeviceId);
        }

        if (_editingDevice is not null && removedIds.Contains(_editingDevice.DeviceId))
        {
            EnterCreateMode();
        }

        RefreshDuplicateHostnameCounts();
        RefreshDepartmentOptions();
        _devicesView.Refresh();
        UpdateListCount();
        UpdateBatchActionBar();
        await PersistChangesAsync("CleanStaleDhcp");
        ToastHost.Show("Đã dọn thẻ DHCP rỗng", $"Đã xóa {stale.Count:N0} thẻ IP rỗng không hoạt động.", ToastKind.Success);
    }

    private bool FilterDevice(object item)
    {
        if (item is not InventoryDevice d) return false;

        if (_filterManagedOnly)
        {
            if (!d.IsManagedDevice) return false;
        }
        else if (_filterPendingOnly)
        {
            if (!d.IsIpAllocated || d.HasDeviceIdentity) return false;
        }

        DateTime now = DateTime.Now;
        if (_hideStaleDhcp && _dhcpCidrs.Count > 0 &&
            DhcpSubnetHelper.IsStaleEmptyDhcpDevice(d, _dhcpCidrs, now, staticExceptionRanges: _staticExceptionRanges))
        {
            return false;
        }

        if (_triageFilterMode == "Verify" &&
            !DhcpSubnetHelper.IsNeedsVerification(d, _dhcpCidrs, _staticExceptionRanges, now))
        {
            return false;
        }
        if (_triageFilterMode == "Dead" &&
            !DhcpSubnetHelper.IsDeadEmptyNonDhcp(d, _dhcpCidrs, _staticExceptionRanges, now))
        {
            return false;
        }
        if (_triageFilterMode == "UnknownMac" &&
            !DhcpSubnetHelper.HasUnknownMacOrVendor(d))
        {
            return false;
        }

        if (_activeDepartmentFilter.Length > 0 &&
            !string.Equals(d.Department?.Trim(), _activeDepartmentFilter, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string q = _activeSearchQuery;
        if (q.Length == 0) return true;
        return Contains(d.Hostname, q) || Contains(d.AssetTag, q) || Contains(d.DeviceType, q) ||
               Contains(d.Owner, q) || Contains(d.Department, q) || Contains(d.Location, q) ||
               SearchMatchHelper.MatchesMac(d.MacAddress, q) || Contains(d.NetworkCidr, q) || d.AllAssignedIps.Any(ip => Contains(ip, q));
    }

    private static bool Contains(string? value, string query) =>
        !string.IsNullOrWhiteSpace(value) && value.Contains(query, StringComparison.OrdinalIgnoreCase);

    private void UpdateListCount()
    {
        int count = _devicesView is ListCollectionView lcv
            ? lcv.Count
            : _devicesView.Cast<object>().Count();
        txtDeviceListCount.Text = $"{count:N0} thiết bị";
    }

    private void TxtDeviceListSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDebounceTimer is null)
        {
            _searchDebounceTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                RefreshDeviceListWithSnapshot();
            };
        }

        _searchDebounceTimer.Stop();
        if (string.IsNullOrEmpty(txtDeviceListSearch?.Text))
        {
            RefreshDeviceListWithSnapshot();
            return;
        }

        _searchDebounceTimer.Start();
    }

    private void MasterListFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshDeviceListWithSnapshot();
    }

    private async void BtnReload_Click(object sender, RoutedEventArgs e) =>
        await ReloadFromStorageAsync(forceReload: true);

    private async void BtnImportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CsvImportWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.ImportCompleted)
        {
            await ReloadFromStorageAsync(forceReload: true);
            ToastHost.Show("Nhập CSV thành công", dialog.ImportSummaryMessage, ToastKind.Success);
        }
    }

    private void BtnNewDevice_Click(object sender, RoutedEventArgs e)
    {
        lstMasterDevices.SelectedItem = null;
        EnterCreateMode();
    }

    private async void LstMasterDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRevertingSelection) return;

        if (!_isLoading && IsEditorDirty())
        {
            InventoryDevice? targetAfterConfirm = lstMasterDevices.SelectedItem as InventoryDevice;
            bool discard = await AppDialog.ConfirmAsync(
                this,
                "Thay đổi chưa lưu",
                "Bạn có thay đổi chưa lưu trên hồ sơ thiết bị hiện tại. Bạn muốn bỏ qua để chuyển thiết bị khác hay ở lại lưu?",
                confirmText: "Bỏ thay đổi",
                cancelText: "Ở lại",
                tone: AppDialogTone.Warning);

            if (!discard)
            {
                _isRevertingSelection = true;
                try
                {
                    lstMasterDevices.SelectedItem = _editingDevice;
                }
                finally
                {
                    _isRevertingSelection = false;
                }
                return;
            }

            if (targetAfterConfirm is not null)
            {
                LoadDeviceIntoEditor(targetAfterConfirm);
                MotionHelper.EnterPage(svDeviceEditor);
            }
            return;
        }

        if (lstMasterDevices.SelectedItem is InventoryDevice selected)
        {
            LoadDeviceIntoEditor(selected);
            MotionHelper.SlideFadeIn(svDeviceEditor, offsetX: 10, offsetY: 0, fromOpacity: 0.3, duration: TimeSpan.FromMilliseconds(170));
        }
    }

    private void EnterCreateMode()
    {
        _editingDevice = null;
        txtEditorModeTitle.Text = "Chế độ: Thêm thiết bị mới";
        txtEditorModeSubtitle.Text = "Tên thiết bị và mã tài sản là định danh chính; địa chỉ IP có thể gắn 0, 1 hoặc nhiều IP.";
        txtEditorDeviceId.Text = "ID: Mới";
        brdDuplicateNameBadge.Visibility = Visibility.Collapsed;
        pnlPrinterDhcpHint.Visibility = Visibility.Collapsed;
        btnDeleteDevice.IsEnabled = false;
        btnMoveToVpn.IsEnabled = false;
        btnQuickPingDevice.IsEnabled = false;
        btnQuickWolDevice.IsEnabled = false;
        btnQuickHistoryDevice.IsEnabled = false;
        btnDuplicateDevice.IsEnabled = false;

        txtEditHostname.Clear();
        cmbEditDeviceType.SelectedItem = "Chưa phân loại";
        cmbEditAllocationState.SelectedItem = "Đang sử dụng";
        cmbEditIpAssignmentMode.SelectedValue = DhcpSubnetHelper.ModeAuto;
        txtEditAssetTag.Clear();
        txtEditOwner.Clear();
        cmbEditDepartment.Text = DepartmentService.DefaultLabel;
        txtEditLocation.Clear();
        txtEditCidr.Clear();
        txtEditMac.Clear();
        txtEditManufacturer.Clear();
        txtEditNotes.Clear();
        chkEditWatchlist.IsChecked = false;
        txtAddAssignedIp.Clear();
        txtAddComponent.Clear();
        _editingAssignedIps.Clear();
        _editingComponents.Clear();
        _editingAttributes.Clear();
        txtEditHostname.Focus();
        _editorBaselineSignature = BuildEditorSignature();
    }

    private void LoadDeviceIntoEditor(InventoryDevice device)
    {
        _editingDevice = device;
        string displayName = string.IsNullOrWhiteSpace(device.Hostname) || device.Hostname == "—"
            ? (string.IsNullOrWhiteSpace(device.AssetTag) ? device.IpAddress : device.AssetTag)
            : device.Hostname;
        txtEditorModeTitle.Text = $"Hồ sơ: {displayName}";
        txtEditorModeSubtitle.Text = $"Loại: {device.DeviceType} · Trạng thái: {device.CurrentStatus}";
        txtEditorDeviceId.Text = $"ID: {device.DeviceId.ToString()[..8]}";
        if (device.HasDuplicateHostname)
        {
            txtDuplicateNameBadge.Text = device.DuplicateHostnameBadge;
            brdDuplicateNameBadge.Visibility = Visibility.Visible;
            MotionHelper.PopIn(brdDuplicateNameBadge, 0.88, TimeSpan.FromMilliseconds(180));
        }
        else
        {
            brdDuplicateNameBadge.Visibility = Visibility.Collapsed;
        }
        btnDeleteDevice.IsEnabled = true;
        btnMoveToVpn.IsEnabled = true;
        UpdateQuickActionAvailability(device);
        btnQuickHistoryDevice.IsEnabled = true;
        btnQuickHardwareDevice.IsEnabled = true;
        btnDuplicateDevice.IsEnabled = true;

        txtEditHostname.Text = device.Hostname == "—" ? string.Empty : device.Hostname;
        ApplyDeviceTypeSelectionPreservingUnknown(device.DeviceType);
        cmbEditAllocationState.SelectedItem = AllocationStateOptions.Contains(device.AllocationState) ? device.AllocationState : "Đang sử dụng";
        cmbEditIpAssignmentMode.SelectedValue = DhcpSubnetHelper.NormalizeAssignmentMode(device.IpAssignmentMode);
        UpdatePrinterDhcpHint(device);
        txtEditAssetTag.Text = device.AssetTag;
        if (string.IsNullOrWhiteSpace(device.Department) && !string.IsNullOrWhiteSpace(device.Owner) && device.Owner.Contains('/'))
        {
            string[] split = device.Owner.Split('/', 2, StringSplitOptions.TrimEntries);
            txtEditOwner.Text = split[0];
            cmbEditDepartment.Text = DepartmentService.ResolveEffective(split.Length > 1 ? split[1] : null);
        }
        else
        {
            txtEditOwner.Text = device.Owner;
            cmbEditDepartment.Text = DepartmentService.ResolveEffective(device.Department);
        }
        txtEditLocation.Text = device.Location;
        txtEditCidr.Text = device.NetworkCidr;
        txtEditMac.Text = device.MacAddress == "—" ? string.Empty : device.MacAddress;
        txtEditManufacturer.Text = device.Manufacturer == "—" ? string.Empty : device.Manufacturer;
        txtEditNotes.Text = device.Notes;
        chkEditWatchlist.IsChecked = device.IsWatchlisted;
        txtAddAssignedIp.Clear();
        txtAddComponent.Clear();

        _editingAssignedIps.Clear();
        foreach (string ip in device.AllAssignedIps)
        {
            _editingAssignedIps.Add(ip);
        }

        _editingComponents.Clear();
        if (device.AttachedComponents is not null)
        {
            foreach (string component in device.AttachedComponents)
            {
                _editingComponents.Add(component);
            }
        }

        _editingAttributes.Clear();
        if (device.CustomAttributes is not null)
        {
            foreach (var pair in device.CustomAttributes.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                _editingAttributes.Add(new CustomAttrRow(pair.Key, pair.Value));
            }
        }
        _editorBaselineSignature = BuildEditorSignature();
    }

    private async void BtnQuickPingDevice_Click(object sender, RoutedEventArgs e)
    {
        string? ip = _editingAssignedIps.FirstOrDefault() ?? _editingDevice?.IpAddress;
        if (string.IsNullOrWhiteSpace(ip) || ip == "—")
        {
            ToastHost.Show("Chưa có IP để Ping", "Thiết bị này hiện chưa được gắn địa chỉ IP nào.", ToastKind.Warning);
            return;
        }

        btnQuickPingDevice.IsEnabled = false;
        try
        {
            (bool pingOk, string liveMac) = await ProbeIpAndMacAsync(ip);
            string macInfo = string.IsNullOrWhiteSpace(liveMac) ? "Không thấy MAC ARP" : $"MAC: {liveMac}";
            ToastHost.Show(
                pingOk ? $"Ping {ip}: Phản hồi" : $"Ping {ip}: Không phản hồi",
                macInfo,
                pingOk ? ToastKind.Success : ToastKind.Warning);
        }
        finally
        {
            UpdateQuickActionAvailability(_editingDevice);
        }
    }

    private async void BtnQuickWolDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null) return;
        string mac = txtEditMac.Text.Trim();
        string cidr = txtEditCidr.Text.Trim();
        var service = new NetworkDiagnosticsService();
        WolSendResult result = await service.SendWakeOnLanAsync(mac, cidr);
        if (!result.Success)
        {
            new WolErrorWindow($"{_editingDevice.Hostname} ({_editingDevice.IpAddress})", result.ErrorMessage, result.Hint)
            {
                Owner = Window.GetWindow(this)
            }.ShowDialog();
            return;
        }

        ToastHost.Show("Đã gửi Magic Packet (WoL)", $"Gửi tới {mac} qua {result.TargetEndpoint}.", ToastKind.Success);
    }

    private async void BtnQuickHistoryDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null) return;
        InventoryDevice target = _editingDevice;
        List<DeviceAuditLogEntry> auditEntries = await Task.Run(() =>
            _auditLogService.LoadForDevice(target.DeviceId, target.IpAddress));
        IpMacBindingState bindingState = await Task.Run(() => _service.LoadBindingState());
        List<IpMacChangeLog> ipMacLogs = bindingState.ChangeLogs
            .Where(l => string.Equals(l.IpAddress?.Trim(), target.IpAddress?.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var win = new DeviceHistoryWindow(target, auditEntries, ipMacLogs) { Owner = Window.GetWindow(this) };
        if (win.ShowDialog() == true && win.SavedChanges)
        {
            await PersistChangesAsync("DeviceHistoryWindow");
            LoadDeviceIntoEditor(target);
        }
    }

    private void BtnQuickHardwareDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is not null)
        {
            OpenHardwareRequested?.Invoke(_editingDevice);
        }
    }

    private void BtnDuplicateDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null) return;
        string baseHostname = txtEditHostname.Text.Trim();
        string deviceType = cmbEditDeviceType.SelectedItem as string ?? "Chưa phân loại";
        string owner = txtEditOwner.Text.Trim();
        string department = cmbEditDepartment.Text?.Trim() ?? string.Empty;
        string location = txtEditLocation.Text.Trim();
        string cidr = txtEditCidr.Text.Trim();
        string manufacturer = txtEditManufacturer.Text.Trim();
        string notes = txtEditNotes.Text.Trim();
        List<string> components = _editingComponents.ToList();
        List<CustomAttrRow> attrs = _editingAttributes.Select(a => new CustomAttrRow(a.Key, a.Value)).ToList();

        lstMasterDevices.SelectedItem = null;
        EnterCreateMode();

        txtEditHostname.Text = string.IsNullOrWhiteSpace(baseHostname) ? string.Empty : $"{baseHostname}-Copy";
        ApplyDeviceTypeSelectionPreservingUnknown(deviceType);
        txtEditOwner.Text = owner;
        cmbEditDepartment.Text = department;
        txtEditLocation.Text = location;
        txtEditCidr.Text = cidr;
        txtEditManufacturer.Text = manufacturer;
        txtEditNotes.Text = notes;

        foreach (string c in components)
        {
            _editingComponents.Add(c);
        }

        foreach (CustomAttrRow a in attrs)
        {
            _editingAttributes.Add(a);
        }

        txtEditAssetTag.Focus();
        ToastHost.Show("Đã nhân bản cấu hình", "Đã sao chép thông tin phần cứng & vị trí. Hãy nhập IP, MAC và Mã tài sản mới rồi Lưu.", ToastKind.Info);
    }

    private void BtnResetForm_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is not null)
        {
            LoadDeviceIntoEditor(_editingDevice);
        }
        else
        {
            EnterCreateMode();
        }
    }

    private async void BtnAddAssignedIp_Click(object sender, RoutedEventArgs e)
    {
        string ip = txtAddAssignedIp.Text?.Trim() ?? string.Empty;
        if (!IPAddress.TryParse(ip, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            AppDialog.ShowBlocking(this, "IP không hợp lệ", "Địa chỉ IPv4 không hợp lệ.", AppDialogTone.Warning, "Đã hiểu");
            txtAddAssignedIp.Focus();
            return;
        }

        string normalizedIp = parsed.ToString();
        if (_editingAssignedIps.Any(x => string.Equals(x, normalizedIp, StringComparison.OrdinalIgnoreCase)))
        {
            txtAddAssignedIp.Clear();
            return;
        }

        InventoryDevice? conflictOwner = _devices.FirstOrDefault(d =>
            !ReferenceEquals(d, _editingDevice) &&
            d.AllAssignedIps.Any(assigned => string.Equals(assigned, normalizedIp, StringComparison.OrdinalIgnoreCase)));

        if (conflictOwner is not null)
        {
            bool hasRealHostname = !string.IsNullOrWhiteSpace(conflictOwner.Hostname) && conflictOwner.Hostname != "—";
            bool hasProfileMac = !string.IsNullOrWhiteSpace(conflictOwner.MacAddress) && conflictOwner.MacAddress != "—";

            if (!conflictOwner.IsIpAllocated)
            {
                _editingAssignedIps.Add(normalizedIp);
                txtAddAssignedIp.Clear();
                txtAddAssignedIp.Focus();
                ToastHost.Show("Đã gắn IP " + normalizedIp, "IP đang ở trạng thái Rảnh (Available) sẽ được chuyển sang thiết bị này khi Lưu.", ToastKind.Info);
                return;
            }

            (bool livePingOk, string liveMac) = await ProbeIpAndMacAsync(normalizedIp);
            string livePingText = livePingOk ? "Có phản hồi" : "Không phản hồi";
            string liveMacText = string.IsNullOrWhiteSpace(liveMac) ? "Không có MAC" : liveMac;
            string profileMacText = hasProfileMac ? conflictOwner.MacAddress : "Không có MAC";

            if (!hasRealHostname && !livePingOk && string.IsNullOrWhiteSpace(liveMac) && !hasProfileMac)
            {
                _editingAssignedIps.Add(normalizedIp);
                txtAddAssignedIp.Clear();
                txtAddAssignedIp.Focus();
                ToastHost.Show("Đã gắn IP " + normalizedIp, "IP chưa có hostname & không có MAC hoạt động; sẽ áp dụng khi Lưu thiết bị.", ToastKind.Info);
                return;
            }

            string message = hasRealHostname
                ? $"CẢNH BÁO: IP {normalizedIp} đang được gắn cho \"{conflictOwner.Hostname}\" ({conflictOwner.DeviceType}, {conflictOwner.AllocationState}).\n" +
                  $"• MAC trong hồ sơ: {profileMacText}\n" +
                  $"• Ping thực tế: {livePingText} • MAC thực tế: {liveMacText}\n\n" +
                  "Bạn vẫn muốn gắn IP này?"
                : $"IP {normalizedIp} hiện nằm trên bản ghi chưa có Hostname ({conflictOwner.AllocationState}).\n" +
                  $"• MAC trong hồ sơ: {profileMacText}\n" +
                  $"• Ping thực tế: {livePingText} • MAC thực tế: {liveMacText}\n\n" +
                  "Bạn muốn gắn IP này vào thiết bị đang thiết lập và tách khỏi bản ghi trống khi Lưu?";

            bool proceed = AppDialog.ConfirmBlocking(
                this,
                hasRealHostname ? "Cảnh báo trùng IP đang sử dụng" : "Xác nhận chuyển IP từ bản ghi chưa đặt tên",
                message,
                confirmText: "Tiếp tục gán IP",
                cancelText: "Hủy",
                tone: hasRealHostname ? AppDialogTone.Danger : AppDialogTone.Warning);

            if (!proceed)
            {
                return;
            }
        }

        _editingAssignedIps.Add(normalizedIp);
        txtAddAssignedIp.Clear();
        txtAddAssignedIp.Focus();
    }

    private static async Task<(bool PingOk, string LiveMac)> ProbeIpAndMacAsync(string ip)
    {
        bool pingOk = false;
        try
        {
            using var ping = new Ping();
            PingReply reply = await ping.SendPingAsync(ip, 500);
            pingOk = reply.Status == IPStatus.Success;
        }
        catch
        {
            pingOk = false;
        }

        string liveMac = await Task.Run(() =>
        {
            try
            {
                Dictionary<string, string> arp = DeviceDiscoveryService.ReadArpTable();
                return arp.TryGetValue(ip, out string? mac) ? mac : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        });

        return (pingOk, liveMac);
    }

    private void BtnRemoveAssignedIp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string ip })
        {
            _editingAssignedIps.Remove(ip);
        }
    }

    private void BtnAddComponent_Click(object sender, RoutedEventArgs e)
    {
        string component = txtAddComponent.Text?.Trim() ?? string.Empty;
        if (component.Length == 0)
        {
            return;
        }

        _editingComponents.Add(component);
        txtAddComponent.Clear();
        txtAddComponent.Focus();
    }

    private void BtnRemoveComponent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string component })
        {
            _editingComponents.Remove(component);
        }
    }

    private void BtnAddCustomAttr_Click(object sender, RoutedEventArgs e)
    {
        string key = txtNewAttrKey.Text?.Trim() ?? string.Empty;
        string val = txtNewAttrValue.Text?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return;
        }

        CustomAttrRow? existing = _editingAttributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _editingAttributes.Remove(existing);
        }

        _editingAttributes.Add(new CustomAttrRow(key, val));
        txtNewAttrKey.Clear();
        txtNewAttrValue.Clear();
        txtNewAttrKey.Focus();
    }

    private void BtnRemoveCustomAttr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            CustomAttrRow? existing = _editingAttributes.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                _editingAttributes.Remove(existing);
            }
        }
    }

    private async void BtnSaveDevice_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentDeviceAsync(moveToNext: false);

    private async void BtnSaveAndNextDevice_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentDeviceAsync(moveToNext: true);

    private async Task SaveCurrentDeviceAsync(bool moveToNext)
    {
        string hostname = txtEditHostname.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(hostname) && string.IsNullOrWhiteSpace(txtEditAssetTag.Text) && _editingAssignedIps.Count == 0)
        {
            MotionHelper.Shake(txtEditHostname);
            AppDialog.ShowBlocking(this, "Thiếu thông tin", "Hãy nhập ít nhất Tên thiết bị (Hostname), Mã tài sản hoặc 1 địa chỉ IP.", AppDialogTone.Warning, "Đã hiểu");
            txtEditHostname.Focus();
            return;
        }

        string cidr = txtEditCidr.Text?.Trim() ?? string.Empty;
        if (cidr.Length > 0 && !IsValidIpv4Cidr(cidr))
        {
            MotionHelper.Shake(txtEditCidr);
            AppDialog.ShowBlocking(this, "CIDR không hợp lệ", "Dải mạng CIDR phải hợp lệ, ví dụ 192.168.1.0/24.", AppDialogTone.Warning, "Đã hiểu");
            txtEditCidr.Focus();
            return;
        }

        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CustomAttrRow row in _editingAttributes)
        {
            attrs[row.Key] = row.Value;
        }

        bool isNew = _editingDevice is null;
        InventoryDevice target = _editingDevice ?? new InventoryDevice
        {
            DeviceId = Guid.NewGuid(),
            FirstSeen = DateTime.Now,
            LastSeen = DateTime.MinValue,
            OpenTcpPorts = "Not scanned"
        };

        target.IpAddress = _editingAssignedIps.Count > 0 ? _editingAssignedIps[0] : "—";
        target.AdditionalIps = _editingAssignedIps.Skip(1).ToList();
        target.NetworkCidr = cidr.Length > 0 ? NormalizeCidr(cidr) : string.Empty;
        target.Hostname = string.IsNullOrWhiteSpace(hostname) ? "—" : hostname;
        string selectedDeviceType = cmbEditDeviceType.SelectedItem as string ?? DeviceTypeService.ActiveUnclassifiedLabel;
        target.DeviceType = selectedDeviceType;
        target.DeviceTypeId = DeviceTypeService.ResolveTypeId(_cachedTypeDefinitions, selectedDeviceType);
        target.AllocationState = cmbEditAllocationState.SelectedItem as string ?? "Đang sử dụng";
        target.IpAssignmentMode = DhcpSubnetHelper.NormalizeAssignmentMode(cmbEditIpAssignmentMode.SelectedValue as string);
        target.MacAddress = string.IsNullOrWhiteSpace(txtEditMac.Text) ? "—" : txtEditMac.Text.Trim();
        target.Manufacturer = string.IsNullOrWhiteSpace(txtEditManufacturer.Text) ? "—" : txtEditManufacturer.Text.Trim();
        target.AssetTag = txtEditAssetTag.Text?.Trim() ?? string.Empty;
        target.Owner = txtEditOwner.Text?.Trim() ?? string.Empty;
        target.Department = DepartmentService.ResolveEffective(cmbEditDepartment.Text);
        target.Location = txtEditLocation.Text?.Trim() ?? string.Empty;
        target.Notes = txtEditNotes.Text?.Trim() ?? string.Empty;
        bool autoDisableWatchlist = DeviceDeletionHelper.ShouldAutoDisableWatchlist(target.AllocationState);
        target.IsWatchlisted = !autoDisableWatchlist && chkEditWatchlist.IsChecked == true;
        if (autoDisableWatchlist && chkEditWatchlist.IsChecked == true)
        {
            chkEditWatchlist.IsChecked = false;
        }
        target.AttachedComponents = _editingComponents.ToList();
        target.CustomAttributes = attrs;

        if (isNew)
        {
            _devices.Add(target);
        }

        // Áp dụng tách IP khỏi bản ghi Rảnh (Available) hoặc bản ghi quét chưa có Hostname khi lưu thiết bị.
        foreach (string assignedIp in _editingAssignedIps)
        {
            foreach (InventoryDevice other in _devices.ToList())
            {
                if (ReferenceEquals(other, target))
                {
                    continue;
                }

                bool otherUnnamed = string.IsNullOrWhiteSpace(other.Hostname) || other.Hostname == "—";
                if (other.IsIpAllocated && !otherUnnamed)
                {
                    continue;
                }

                bool changed = other.AdditionalIps.RemoveAll(extra => string.Equals(extra, assignedIp, StringComparison.OrdinalIgnoreCase)) > 0;
                if (string.Equals(other.IpAddress, assignedIp, StringComparison.OrdinalIgnoreCase))
                {
                    if (other.AdditionalIps.Count > 0)
                    {
                        other.IpAddress = other.AdditionalIps[0];
                        other.AdditionalIps.RemoveAt(0);
                    }
                    else if (otherUnnamed)
                    {
                        _devices.Remove(other);
                    }
                    else
                    {
                        other.IpAddress = "—";
                    }

                    changed = true;
                }

                _ = changed;
            }
        }

        await PersistChangesAsync(isNew ? "AddDevicePage" : "EditDevicePage");
        _editorBaselineSignature = BuildEditorSignature();
        if (moveToNext)
        {
            MoveSelectionBy(1);
        }
        if (LocalDataProtectionService.LooksLikeContainsSecret(target.Notes))
        {
            ToastHost.Show(
                "Cảnh báo bảo mật ở ô Ghi chú",
                "Ghi chú có chứa từ khóa giống mật khẩu / khóa bí mật. Không nên lưu thông tin đăng nhập tại đây.",
                ToastKind.Warning,
                durationSeconds: 7);
        }
        if (!string.IsNullOrWhiteSpace(target.Department) &&
            !_savedDepartments.Any(d => string.Equals(d, target.Department, StringComparison.OrdinalIgnoreCase)))
        {
            _savedDepartments.Add(target.Department);
            _departmentService.Save(_savedDepartments);
        }
        WatchlistUpdated?.Invoke();
        RefreshDepartmentOptions();
        RefreshDuplicateHostnameCounts();
        _devicesView.Refresh();
        UpdateListCount();
        lstMasterDevices.SelectedItem = target;
        LoadDeviceIntoEditor(target);

        // Save button micro-confirmation + flash saved card in list
        if (btnSaveDevice is not null)
        {
            object originalContent = btnSaveDevice.Content;
            btnSaveDevice.Content = "✓ Đã lưu";
            var restoreTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            restoreTimer.Tick += (_, _) =>
            {
                restoreTimer.Stop();
                btnSaveDevice.Content = originalContent;
            };
            restoreTimer.Start();
        }
        if (lstMasterDevices.ItemContainerGenerator.ContainerFromItem(target) is ListBoxItem savedItem &&
            savedItem.Template?.FindName("RowChrome", savedItem) is Border rowChrome)
        {
            MotionHelper.FlashBorderBrush(rowChrome, System.Windows.Media.Color.FromArgb(90, 52, 211, 153), TimeSpan.FromMilliseconds(550));
        }

        ToastHost.Show(
            isNew ? "Đã thêm thiết bị mới" : "Đã cập nhật thiết bị",
            $"{target.Hostname} ({target.DeviceType}) — {target.AllAssignedIps.Count()} IP đã gắn.",
            ToastKind.Success);

        if (target.HasDuplicateHostname && string.IsNullOrWhiteSpace(target.AssetTag) && string.IsNullOrWhiteSpace(target.Location))
        {
            ToastHost.Show(
                "Lưu ý: Thiết bị trùng tên",
                $"Có {target.DuplicateHostnameCount} thiết bị cùng tên \"{target.Hostname}\". Nên nhập thêm Mã tài sản hoặc Vị trí để dễ phân biệt.",
                ToastKind.Warning);
        }
    }

    private DeleteDevicePlan? _pendingDeletePlan;

    private sealed record ConflictRowView(string IpAddress, InventoryDevice OtherDevice, string HolderSummary);

    private async void BtnDeleteDevice_Click(object sender, RoutedEventArgs e)
    {
        await RequestDeleteCurrentDeviceAsync(alwaysConfirm: false);
    }

    private async Task RequestDeleteCurrentDeviceAsync(bool alwaysConfirm)
    {
        if (_editingDevice is null)
        {
            return;
        }

        DeleteDevicePlan plan = DeviceDeletionHelper.Analyze(_editingDevice, _devices);

        // Trường hợp 1: Thẻ thiết bị không giữ bất kỳ địa chỉ IP nào -> xóa ngay khi bấm nút,
        // hoặc hỏi xác nhận nếu được gọi bằng phím nóng Delete.
        if (!plan.HasAnyIp && !alwaysConfirm)
        {
            await ExecuteDeleteWithPlanAsync(plan, releaseSharedIps: false);
            return;
        }

        _pendingDeletePlan = plan;
        string displayName = string.IsNullOrWhiteSpace(plan.Target.Hostname) || plan.Target.Hostname == "—"
            ? "Thiết bị chưa đặt tên"
            : plan.Target.Hostname;

        if (!plan.HasAnyIp)
        {
            txtDeleteModalTitle.Text = "Xác nhận xóa thiết bị";
            txtDeleteModalSubtitle.Text = $"Bạn có chắc muốn xóa thẻ \"{displayName}\"? Thẻ này hiện không gắn địa chỉ IP nào. (Enter để xác nhận, Esc để hủy)";
            btnDeleteConfirmPrimary.Content = "Xác nhận xóa";
            btnDeleteReleaseAll.Visibility = Visibility.Collapsed;
            pnlDeleteConflictSection.Visibility = Visibility.Collapsed;
        }
        else if (plan.HasSharedConflicts)
        {
            // Trường hợp 3: Có IP đang bị gán trùng ở thẻ khác -> popup cảnh báo kèm 3 hướng xử lý.
            txtDeleteModalTitle.Text = "Phát hiện địa chỉ IP đang gán trùng";
            txtDeleteModalSubtitle.Text = $"Thẻ \"{displayName}\" có {plan.DistinctSharedIps.Count} IP đang xuất hiện trên thẻ thiết bị khác. Hãy chọn hướng xử lý (Enter xác nhận mặc định, Esc hủy):";
            btnDeleteConfirmPrimary.Content = "Xóa & Giữ IP ở thẻ kia";
            btnDeleteReleaseAll.Visibility = Visibility.Visible;

            lstDeleteConflicts.ItemsSource = plan.SharedConflicts
                .Select(c => new ConflictRowView(
                    c.IpAddress,
                    c.OtherDevice,
                    $"Đang giữ bởi: {c.OtherDevice.Hostname} ({c.OtherDevice.DisambiguationLine})"))
                .ToList();
            pnlDeleteConflictSection.Visibility = Visibility.Visible;
        }
        else
        {
            // Trường hợp 2: Thẻ giữ IP riêng (chưa gán ở thẻ khác) -> xác nhận & chuyển IP về Rảnh.
            txtDeleteModalTitle.Text = "Xác nhận xóa thiết bị";
            txtDeleteModalSubtitle.Text = $"Thẻ \"{displayName}\" đang giữ {plan.ExclusiveIps.Count} địa chỉ IP riêng. Khi xóa, các IP này sẽ được chuyển về Rảnh (Available). (Enter để xác nhận, Esc để hủy)";
            btnDeleteConfirmPrimary.Content = "Xóa & Chuyển IP về rảnh";
            btnDeleteReleaseAll.Visibility = Visibility.Collapsed;
            pnlDeleteConflictSection.Visibility = Visibility.Collapsed;
        }

        if (plan.ExclusiveIps.Count > 0)
        {
            lstDeleteExclusiveIps.ItemsSource = plan.ExclusiveIps;
            pnlDeleteExclusiveSection.Visibility = Visibility.Visible;
        }
        else
        {
            pnlDeleteExclusiveSection.Visibility = Visibility.Collapsed;
        }

        OpenHostedModal(DeleteDeviceModalOverlay, DeleteDeviceModalCard);
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (DeleteDeviceModalOverlay.Visibility == Visibility.Visible)
            {
                btnDeleteConfirmPrimary.Focus();
            }
        }));
    }

    private void DeleteDeviceModalOverlay_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_pendingDeletePlan is null) return;

        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            BtnCloseDeleteModal_Click(this, new RoutedEventArgs());
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            e.Handled = true;
            BtnDeleteConfirmPrimary_Click(this, new RoutedEventArgs());
        }
    }

    private void RestoreListFocus()
    {
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
        {
            if (lstMasterDevices.SelectedItem is not null &&
                lstMasterDevices.ItemContainerGenerator.ContainerFromItem(lstMasterDevices.SelectedItem) is ListBoxItem item)
            {
                item.Focus();
            }
            else
            {
                lstMasterDevices.Focus();
            }
        }));
    }

    private async void BtnDeleteConfirmPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingDeletePlan is null) return;
        DeleteDevicePlan plan = _pendingDeletePlan;
        _pendingDeletePlan = null;
        CloseHostedModal(DeleteDeviceModalOverlay, DeleteDeviceModalCard);
        await ExecuteDeleteWithPlanAsync(plan, releaseSharedIps: false);
        RestoreListFocus();
    }

    private async void BtnDeleteReleaseAll_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingDeletePlan is null) return;
        DeleteDevicePlan plan = _pendingDeletePlan;
        _pendingDeletePlan = null;
        CloseHostedModal(DeleteDeviceModalOverlay, DeleteDeviceModalCard);
        await ExecuteDeleteWithPlanAsync(plan, releaseSharedIps: true);
        RestoreListFocus();
    }

    private void BtnCloseDeleteModal_Click(object sender, RoutedEventArgs e)
    {
        _pendingDeletePlan = null;
        CloseHostedModal(DeleteDeviceModalOverlay, DeleteDeviceModalCard);
        RestoreListFocus();
    }

    private void BtnMoveToVpn_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null)
        {
            return;
        }

        string displayName = string.IsNullOrWhiteSpace(_editingDevice.Hostname) || _editingDevice.Hostname == "—"
            ? "Thiết bị chưa đặt tên"
            : _editingDevice.Hostname;
        List<string> currentIps = _editingDevice.AllAssignedIps
            .Where(ip => !string.IsNullOrWhiteSpace(ip) && ip != "—")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        txtVpnModalSubtitle.Text = $"Thiết bị \"{displayName}\" sẽ được chuyển sang trạng thái Từ xa / VPN.";
        txtVpnReleaseList.Text = currentIps.Count > 0 ? string.Join(", ", currentIps) : "Không có IP LAN nào đang giữ.";
        rbVpnDynamic.IsChecked = true;
        txtVpnIp.Clear();
        txtVpnCidr.Clear();
        txtVpnNote.Clear();
        pnlVpnStaticInputs.Visibility = Visibility.Collapsed;

        OpenHostedModal(VpnTransitionModalOverlay, VpnTransitionModalCard);
    }

    private void VpnIpMode_Changed(object sender, RoutedEventArgs e)
    {
        if (pnlVpnStaticInputs is null) return;
        pnlVpnStaticInputs.Visibility = rbVpnStatic.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnCloseVpnModal_Click(object sender, RoutedEventArgs e)
    {
        CloseHostedModal(VpnTransitionModalOverlay, VpnTransitionModalCard);
    }

    private void VpnTransitionModalOverlay_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource == VpnTransitionModalOverlay)
        {
            BtnCloseVpnModal_Click(sender, e);
        }
    }

    private async void BtnConfirmMoveToVpn_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null)
        {
            return;
        }

        string? vpnIp = null;
        string? vpnCidr = null;
        if (rbVpnStatic.IsChecked == true)
        {
            string rawIp = txtVpnIp.Text?.Trim() ?? string.Empty;
            if (!IPAddress.TryParse(rawIp, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
            {
                AppDialog.ShowBlocking(this, "IP VPN không hợp lệ", "Vui lòng nhập địa chỉ IPv4 VPN tĩnh hợp lệ.", AppDialogTone.Warning, "Đã hiểu");
                txtVpnIp.Focus();
                return;
            }

            vpnIp = parsed.ToString();
            vpnCidr = txtVpnCidr.Text?.Trim();
        }

        InventoryDevice target = _editingDevice;
        CloseHostedModal(VpnTransitionModalOverlay, VpnTransitionModalCard);

        List<string> releasedIps = DeviceDeletionHelper.ReleaseLanIpsAndMoveToVpn(
            _devices, target, vpnIp, vpnCidr, txtVpnNote.Text);

        await PersistChangesAsync("MoveToVpn");
        WatchlistUpdated?.Invoke();
        RefreshDuplicateHostnameCounts();
        _devicesView.Refresh();
        UpdateListCount();
        lstMasterDevices.SelectedItem = target;
        LoadDeviceIntoEditor(target);

        string releasedSummary = releasedIps.Count > 0
            ? $"Đã giải phóng {releasedIps.Count} IP LAN ({string.Join(", ", releasedIps)}) về Rảnh (Available)."
            : "Giữ nguyên hồ sơ tài sản và đã tắt Watchlist Auto-Ping.";
        ToastHost.Show("Đã chuyển sang Từ xa / VPN", releasedSummary, ToastKind.Success, durationSeconds: 6);
    }

    private void DeleteDeviceModalOverlay_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource == DeleteDeviceModalOverlay)
        {
            BtnCloseDeleteModal_Click(sender, e);
        }
    }

    private void BtnInspectConflictDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: InventoryDevice conflictDevice })
        {
            return;
        }

        _pendingDeletePlan = null;
        CloseHostedModal(DeleteDeviceModalOverlay, DeleteDeviceModalCard);
        lstMasterDevices.SelectedItem = conflictDevice;
        lstMasterDevices.ScrollIntoView(conflictDevice);
    }

    private async Task ExecuteDeleteWithPlanAsync(DeleteDevicePlan plan, bool releaseSharedIps)
    {
        InventoryDevice toRemove = plan.Target;
        string removedName = string.IsNullOrWhiteSpace(toRemove.Hostname) || toRemove.Hostname == "—"
            ? "Thiết bị chưa đặt tên"
            : toRemove.Hostname;

        async Task ExecuteRemoveAsync()
        {
            List<string> releasedIps = DeviceDeletionHelper.ApplyDelete(_devices, plan, releaseSharedIps);
            await PersistChangesAsync("DeleteDevicePage");
            RefreshDuplicateHostnameCounts();
            _devicesView.Refresh();
            UpdateListCount();
            EnterCreateMode();

            if (releasedIps.Count > 0)
            {
                ToastHost.Show(
                    "Đã xóa thiết bị & giải phóng IP",
                    $"Đã xóa \"{removedName}\" và chuyển {releasedIps.Count} IP ({string.Join(", ", releasedIps)}) về Rảnh (Available).",
                    ToastKind.Success);
            }
            else if (plan.HasSharedConflicts)
            {
                ToastHost.Show(
                    "Đã xóa thiết bị",
                    $"Đã xóa \"{removedName}\" và giữ nguyên các IP đang gán trên thẻ thiết bị khác.",
                    ToastKind.Warning);
            }
            else
            {
                ToastHost.Show(
                    "Đã xóa thiết bị",
                    $"Đã xóa \"{removedName}\" khỏi danh mục và ghi vào AuditLog.",
                    ToastKind.Info);
            }
        }

        if (lstMasterDevices.ItemContainerGenerator.ContainerFromItem(toRemove) is ListBoxItem itemContainer)
        {
            MotionHelper.AnimateCollapseAndRun(itemContainer, () => _ = ExecuteRemoveAsync());
        }
        else
        {
            await ExecuteRemoveAsync();
        }
    }

    private void RefreshDuplicateHostnameCounts()
    {
        var counts = _devices
            .Where(d => !string.IsNullOrWhiteSpace(d.Hostname) && d.Hostname.Trim() != "—")
            .GroupBy(d => d.Hostname.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        AppSettings currentSettings = AppSettingsService.Load();
        _dhcpCidrs = currentSettings.DhcpCidrs ?? new List<string>();
        _staticExceptionRanges = currentSettings.StaticExceptionRanges ?? new List<string>();
        DateTime now = DateTime.Now;
        foreach (InventoryDevice device in _devices)
        {
            string name = device.Hostname?.Trim() ?? string.Empty;
            device.DuplicateHostnameCount = !string.IsNullOrWhiteSpace(name) && name != "—" && counts.TryGetValue(name, out int count)
                ? count
                : 1;
            bool isStatic = DhcpSubnetHelper.IsDeviceEffectivelyStatic(device, _staticExceptionRanges);
            bool needsVerify = !isStatic && DhcpSubnetHelper.IsNeedsVerification(device, _dhcpCidrs, _staticExceptionRanges, now);
            bool isDhcpEmpty = !isStatic && !needsVerify &&
                               DhcpSubnetHelper.IsDeviceInDhcpPool(device, _dhcpCidrs) &&
                               !DhcpSubnetHelper.HasMeaningfulProfile(device);
            device.IsStaticPinned = isStatic;
            device.IsNeedsVerification = needsVerify;
            device.IsInDhcpPoolEmpty = isDhcpEmpty;
        }
    }

    private void UpdatePrinterDhcpHint(InventoryDevice device)
    {
        if (DhcpSubnetHelper.IsPrinterCandidateInDhcp(device, _dhcpCidrs, _staticExceptionRanges))
        {
            txtPrinterDhcpHintDetail.Text = $"Phát hiện cổng TCP ({device.OpenTcpPorts}) trên IP {device.IpAddress} thuộc dải DHCP. Khuyến nghị ghim IP tĩnh để không gián đoạn in ấn/scan.";
            pnlPrinterDhcpHint.Visibility = Visibility.Visible;
        }
        else
        {
            pnlPrinterDhcpHint.Visibility = Visibility.Collapsed;
        }
    }

    private async void BtnApplyPrinterStaticHint_Click(object sender, RoutedEventArgs e)
    {
        if (_editingDevice is null) return;

        cmbEditIpAssignmentMode.SelectedValue = DhcpSubnetHelper.ModeStatic;
        string? printerType = _deviceTypeOptions.FirstOrDefault(t =>
            t.Contains("Printer", StringComparison.OrdinalIgnoreCase) ||
            t.Contains("Máy in", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(printerType))
        {
            cmbEditDeviceType.SelectedItem = printerType;
        }

        pnlPrinterDhcpHint.Visibility = Visibility.Collapsed;
        await SaveCurrentDeviceAsync(moveToNext: false);
        ToastHost.Show("Đã ghim IP tĩnh", "Thiết bị đã được đánh dấu IP tĩnh cố định và bảo vệ khỏi dọn DHCP.", ToastKind.Success);
    }

    private async Task PersistChangesAsync(string source)
    {
        List<InventoryDevice> snapshot = _devices.Select(CloneDevice).ToList();
        List<InventoryDevice> baseline = _baselineSnapshot.Select(CloneDevice).ToList();
        List<DeviceAuditLogEntry> auditEntries = DeviceAuditLogService.DiffDevices(baseline, snapshot, source);

        (string stamp, List<InventoryDevice> merged) = await Task.Run(() =>
        {
            List<InventoryDevice> saved = _service.SaveMerged(baseline, snapshot);
            if (auditEntries.Count > 0)
            {
                _auditLogService.AppendEntries(auditEntries);
            }

            return (_service.GetStorageStamp(), saved);
        });

        _loadedStorageStamp = stamp;
        _baselineSnapshot = merged.Select(CloneDevice).ToList();
    }

    private static bool IsValidIpv4Cidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        if (parts.Length != 2) return false;
        if (!IPAddress.TryParse(parts[0], out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        return int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int prefix) && prefix is >= 0 and <= 32;
    }

    private static string NormalizeCidr(string cidr)
    {
        string[] parts = cidr.Split('/');
        int prefix = int.Parse(parts[1], CultureInfo.InvariantCulture);
        SubnetInfo info = new NetworkCalculator().CalculateSubnet(parts[0], prefix);
        return $"{info.NetworkAddress}/{prefix}";
    }

    private static InventoryDevice CloneDevice(InventoryDevice d) => d.Clone();

    private void RefreshDepartmentModalList()
    {
        _departmentRows.Clear();
        string defaultLabel = DepartmentService.DefaultLabel;
        int defaultCount = _devices.Count(d =>
            string.IsNullOrWhiteSpace(d.Department) ||
            string.Equals(d.Department.Trim(), defaultLabel, StringComparison.OrdinalIgnoreCase));
        _departmentRows.Add(new DepartmentRow(defaultLabel, defaultCount, canModify: false));

        List<string> allDepts = _savedDepartments
            .Concat(_devices.Select(d => d.Department?.Trim() ?? string.Empty))
            .Where(s => !string.IsNullOrEmpty(s) && !DepartmentService.IsSystemDefault(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (string dept in allDepts)
        {
            int count = _devices.Count(d => string.Equals(d.Department?.Trim(), dept, StringComparison.OrdinalIgnoreCase));
            _departmentRows.Add(new DepartmentRow(dept, count, canModify: true));
        }

        txtDepartmentSummary.Text = $"{_departmentRows.Count:N0} bộ phận · \"{defaultLabel}\" sửa tại Cài đặt.";
    }

    private void BtnManageDepartments_Click(object sender, RoutedEventArgs e)
    {
        _savedDepartments = _departmentService.Load();
        UpdateDepartmentModalSize(ActualWidth, ActualHeight);
        RefreshDepartmentModalList();
        txtNewDepartment.Clear();
        OpenHostedModal(DepartmentModalOverlay, DepartmentModalCard);
        txtNewDepartment.Focus();
    }

    private void BtnCloseDepartmentModal_Click(object sender, RoutedEventArgs e)
    {
        CloseHostedModal(DepartmentModalOverlay, DepartmentModalCard);
    }

    private void DepartmentModalOverlay_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, DepartmentModalOverlay))
        {
            CloseHostedModal(DepartmentModalOverlay, DepartmentModalCard);
        }
    }

    private void TxtNewDepartment_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            BtnAddDepartment_Click(sender, e);
            e.Handled = true;
        }
    }

    private void BtnAddDepartment_Click(object sender, RoutedEventArgs e)
    {
        string name = txtNewDepartment.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ToastHost.Show("Thiếu tên bộ phận", "Vui lòng nhập tên bộ phận / phòng ban.", ToastKind.Warning);
            return;
        }

        bool exists = _savedDepartments.Any(d => string.Equals(d, name, StringComparison.OrdinalIgnoreCase)) ||
                      _devices.Any(d => string.Equals(d.Department?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (exists)
        {
            ToastHost.Show("Đã tồn tại", $"Bộ phận \"{name}\" đã có trong danh sách.", ToastKind.Info);
            return;
        }

        _savedDepartments.Add(name);
        _departmentService.Save(_savedDepartments);
        txtNewDepartment.Clear();
        RefreshDepartmentOptions();
        RefreshDepartmentModalList();
        cmbEditDepartment.Text = name;
    }

    private void BtnStartRenameDepartment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DepartmentRow row } || !row.CanModify) return;
        foreach (DepartmentRow item in _departmentRows)
        {
            item.IsEditing = ReferenceEquals(item, row);
            if (item.IsEditing) item.EditText = item.Name;
        }
    }

    private void BtnCancelRenameDepartment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DepartmentRow row }) return;
        row.IsEditing = false;
    }

    private async void BtnConfirmRenameDepartment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DepartmentRow row }) return;
        string oldName = row.Name;
        string newName = row.EditText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(newName))
        {
            ToastHost.Show("Tên không hợp lệ", "Tên bộ phận không được để trống.", ToastKind.Warning);
            return;
        }

        if (string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            row.IsEditing = false;
            return;
        }

        _savedDepartments.RemoveAll(d => string.Equals(d, oldName, StringComparison.OrdinalIgnoreCase));
        if (!_savedDepartments.Any(d => string.Equals(d, newName, StringComparison.OrdinalIgnoreCase)))
        {
            _savedDepartments.Add(newName);
        }
        _departmentService.Save(_savedDepartments);

        int updatedDevices = 0;
        foreach (InventoryDevice dev in _devices)
        {
            if (string.Equals(dev.Department?.Trim(), oldName, StringComparison.OrdinalIgnoreCase))
            {
                dev.Department = newName;
                updatedDevices++;
            }
        }

        if (updatedDevices > 0)
        {
            await PersistChangesAsync("RenameDepartment");
            _devicesView.Refresh();
        }

        if (string.Equals(cmbEditDepartment.Text?.Trim(), oldName, StringComparison.OrdinalIgnoreCase))
        {
            cmbEditDepartment.Text = newName;
        }

        RefreshDepartmentOptions();
        RefreshDepartmentModalList();
        ToastHost.Show("Đã đổi tên bộ phận", $"\"{oldName}\" → \"{newName}\" ({updatedDevices} thiết bị).", ToastKind.Success);
    }

    private async void BtnDeleteDepartment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DepartmentRow row } || !row.CanModify) return;
        if (row.DeviceCount > 0)
        {
            bool confirm = await AppDialog.ConfirmAsync(
                this,
                "Xác nhận xóa bộ phận",
                $"Bộ phận \"{row.Name}\" đang được gắn cho {row.DeviceCount} thiết bị.\nXóa bộ phận này sẽ bỏ trống trường Bộ phận trên các thiết bị đó. Tiếp tục?",
                confirmText: "Xóa bộ phận",
                cancelText: "Hủy",
                tone: AppDialogTone.Danger);
            if (!confirm) return;
        }

        _savedDepartments.RemoveAll(d => string.Equals(d, row.Name, StringComparison.OrdinalIgnoreCase));
        _departmentService.Save(_savedDepartments);

        bool changedDevices = false;
        foreach (InventoryDevice dev in _devices)
        {
            if (string.Equals(dev.Department?.Trim(), row.Name, StringComparison.OrdinalIgnoreCase))
            {
                dev.Department = string.Empty;
                changedDevices = true;
            }
        }

        if (changedDevices)
        {
            await PersistChangesAsync("DeleteDepartment");
            _devicesView.Refresh();
        }

        if (string.Equals(cmbEditDepartment.Text?.Trim(), row.Name, StringComparison.OrdinalIgnoreCase))
        {
            cmbEditDepartment.Text = DepartmentService.DefaultLabel;
        }

        RefreshDepartmentOptions();
        RefreshDepartmentModalList();
        ToastHost.Show("Đã xóa bộ phận", $"Đã xóa \"{row.Name}\" khỏi danh mục.", ToastKind.Info);
    }

    public void FocusSearchBox()
    {
        txtDeviceListSearch?.Focus();
        txtDeviceListSearch?.SelectAll();
    }

    public void TriggerQuickSave() => BtnSaveDevice_Click(this, new RoutedEventArgs());

    public sealed record CustomAttrRow(string Key, string Value);

    public sealed class DepartmentRow : INotifyPropertyChanged
    {
        private bool _isEditing;
        private string _editText;

        public DepartmentRow(string name, int deviceCount, bool canModify = true)
        {
            Name = name;
            DeviceCount = deviceCount;
            CanModify = canModify;
            _editText = name;
        }

        public string Name { get; }
        public int DeviceCount { get; }
        public bool CanModify { get; }
        public Visibility LockBadgeVisibility => CanModify ? Visibility.Collapsed : Visibility.Visible;
        public string CountBadge => $"{DeviceCount} thiết bị";

        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                if (_isEditing == value) return;
                _isEditing = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEditing)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NormalVisibility)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditVisibility)));
            }
        }

        public string EditText
        {
            get => _editText;
            set
            {
                if (_editText == value) return;
                _editText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditText)));
            }
        }

        public Visibility NormalVisibility => IsEditing ? Visibility.Collapsed : Visibility.Visible;
        public Visibility EditVisibility => IsEditing ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
