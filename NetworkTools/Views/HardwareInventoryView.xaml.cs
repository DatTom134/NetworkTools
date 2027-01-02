using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class HardwareInventoryView : UserControl
{
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly DeviceAuditLogService _auditLogService = new();
    private readonly DeviceTypeService _typeService = new();
    private readonly BatchObservableCollection<HardwareCardVm> _cards = new();
    private readonly HashSet<Guid> _checkedDeviceIds = new();
    private List<InventoryDevice> _allDevices = new();
    private List<InventoryDevice> _baselineSnapshot = new();
    private List<DeviceTypeDefinition> _typeDefinitions = new();
    private InventoryDevice? _selectedDevice;
    private HardwareProfile? _copiedHardwareClipboard;
    private string? _lastStorageStamp;
    private Guid? _pendingSelectDeviceId;
    private string _quickChip = "All";
    private bool _isMultiSelectMode;
    private bool _isSyncingDriveControls;
    private long _lastStoragePopupClosedTick;
    private bool _isLoading;
    private bool _isSaving;
    private bool _isRevertingSelection;
    private string _hardwareBaselineSignature = string.Empty;

    private string BuildHardwareEditorSignature() => string.Join("\x1f",
        txtCpu?.Text?.Trim() ?? string.Empty,
        txtOs?.Text?.Trim() ?? string.Empty,
        txtRamGb?.Text?.Trim() ?? string.Empty,
        txtRamDetail?.Text?.Trim() ?? string.Empty,
        txtGpu?.Text?.Trim() ?? string.Empty,
        txtNvmeCount?.Text?.Trim() ?? string.Empty,
        cboNvmeCap?.Text?.Trim() ?? string.Empty,
        txtSataCount?.Text?.Trim() ?? string.Empty,
        cboSataCap?.Text?.Trim() ?? string.Empty,
        txtHddCount?.Text?.Trim() ?? string.Empty,
        cboHddCap?.Text?.Trim() ?? string.Empty,
        txtStorageDetail?.Text?.Trim() ?? string.Empty,
        txtModel?.Text?.Trim() ?? string.Empty,
        txtDesktopLabel?.Text?.Trim() ?? string.Empty,
        txtSerial?.Text?.Trim() ?? string.Empty,
        txtMainboard?.Text?.Trim() ?? string.Empty,
        txtDisplaySpec?.Text?.Trim() ?? string.Empty,
        txtBatteryPercent?.Text?.Trim() ?? string.Empty,
        dpPurchaseDate?.SelectedDate?.ToString("yyyy-MM-dd") ?? string.Empty,
        dpWarrantyUntil?.SelectedDate?.ToString("yyyy-MM-dd") ?? string.Empty,
        txtUpgradeNotes?.Text?.Trim() ?? string.Empty);

    private bool IsHardwareEditorDirty() =>
        _selectedDevice is not null &&
        pnlEditorScroll.Visibility == Visibility.Visible &&
        !string.IsNullOrEmpty(_hardwareBaselineSignature) &&
        !string.Equals(BuildHardwareEditorSignature(), _hardwareBaselineSignature, StringComparison.Ordinal);
    private DispatcherTimer? _searchDebounceTimer;

    public event Action<InventoryDevice>? OpenDeviceProfileRequested;

    public HardwareInventoryView()
    {
        InitializeComponent();
        lstDevices.ItemsSource = _cards;
        cboDeptFilter.ItemsSource = new[] { "Tất cả bộ phận" };
        cboDeptFilter.SelectedIndex = 0;
        cboNvmeCap.ItemsSource = HardwareProfile.CommonDriveCapacityOptions;
        cboSataCap.ItemsSource = HardwareProfile.CommonDriveCapacityOptions;
        cboHddCap.ItemsSource = HardwareProfile.CommonDriveCapacityOptions;
        PopupTransitionAnimation.Configure(StoragePickerPopup);
        StoragePickerPopup.Closed += (_, _) => _lastStoragePopupClosedTick = Environment.TickCount64;
        ApplyChipStyles();
        PreviewKeyDown += HardwareInventoryView_PreviewKeyDown;
        DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        Loaded += (_, _) =>
        {
            DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
            DeviceTypeService.DeviceTypesChanged += OnDeviceTypesChanged;
        };
        Unloaded += (_, _) => DeviceTypeService.DeviceTypesChanged -= OnDeviceTypesChanged;
    }

    private void OnDeviceTypesChanged()
    {
        Dispatcher.InvokeAsync(() =>
        {
            _typeDefinitions = _typeService.LoadDefinitions();
            if (IsVisible && IsLoaded)
            {
                ApplyFiltersAndSummary();
                if (_selectedDevice is not null)
                {
                    ApplyFormFactorLayout(ClassifyFormFactor(_selectedDevice));
                }
            }
        });
    }

    public void FocusSearchBox()
    {
        txtSearch.Focus();
        txtSearch.SelectAll();
    }

    public void RefreshThemeBrushes()
    {
        ApplyChipStyles();
        if (IsLoaded)
        {
            ApplyFiltersAndSummary();
        }
    }

    public void TriggerQuickSave()
    {
        if (_selectedDevice is null || _isSaving) return;
        _ = SaveCurrentAsync(moveToNext: false);
    }

    private async void HardwareInventoryView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_selectedDevice is null || _isSaving) return;
        // Ctrl+S được điều phối tập trung qua MainWindow theo phím tắt QuickSave người dùng thiết lập.
        if (e.Key == System.Windows.Input.Key.S &&
            (System.Windows.Input.Keyboard.Modifiers & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
                == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift))
        {
            e.Handled = true;
            await SaveCurrentAsync(moveToNext: true);
        }
    }

    private async void HardwareInventoryView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            await RefreshAsync(forceReload: false);
        }
    }

    public async Task SelectDeviceAsync(Guid deviceId)
    {
        _pendingSelectDeviceId = deviceId;
        await RefreshAsync(forceReload: false);
        ApplyPendingSelection();
    }

    public async Task RefreshAsync(bool forceReload = false)
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        bool showSkeleton = _allDevices.Count == 0;
        if (showSkeleton)
        {
            skeletonHardware.ScheduleShow(delayMs: 150);
        }

        try
        {
            string stamp = await Task.Run(() => _inventoryService.GetStorageStamp());
            if (!forceReload && string.Equals(stamp, _lastStorageStamp, StringComparison.Ordinal) && _allDevices.Count > 0)
            {
                ApplyPendingSelection();
                return;
            }

            List<InventoryDevice> loaded = await Task.Run(() => _inventoryService.Load());
            List<DeviceTypeDefinition> defs = await Task.Run(() => _typeService.LoadDefinitions());
            _allDevices = loaded;
            _baselineSnapshot = loaded.Select(d => d.Clone()).ToList();
            _typeDefinitions = defs;
            _lastStorageStamp = stamp;

            RebuildDepartmentFilter(loaded);
            RebuildAutoSuggestLists(loaded);
            ApplyFiltersAndSummary();
            ApplyPendingSelection();
            txtStatusHint.Text = $"Cập nhật {DateTime.Now:HH:mm:ss}";
        }
        finally
        {
            if (showSkeleton)
            {
                skeletonHardware.HideAndReveal(HardwareContentGrid);
            }
            _isLoading = false;
        }
    }

    private void RebuildDepartmentFilter(IReadOnlyList<InventoryDevice> devices)
    {
        string? current = cboDeptFilter.SelectedItem as string;
        var items = new List<string> { "Tất cả bộ phận" };
        items.AddRange(devices
            .Select(d => d.Department?.Trim() ?? string.Empty)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase));
        cboDeptFilter.ItemsSource = items;
        cboDeptFilter.SelectedItem = current is not null && items.Contains(current) ? current : "Tất cả bộ phận";
    }

    /// <summary>
    /// Gom gợi ý tự động từ chính dữ liệu đã nhập (xếp theo tần suất dùng nhiều nhất lên đầu).
    /// Chỉ tính lại khi tải hoặc sau khi lưu để tránh tốn CPU khi gõ phím.
    /// </summary>
    private void RebuildAutoSuggestLists(IReadOnlyList<InventoryDevice> devices)
    {
        static List<string> TopValues(IEnumerable<string?> values) => values
            .Select(v => v?.Trim() ?? string.Empty)
            .Where(v => v.Length > 0)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => g.First())
            .Take(40)
            .ToList();

        IEnumerable<HardwareProfile> profiles = devices.Where(d => d.Hardware is not null).Select(d => d.Hardware!);
        txtCpu.ItemsSource = TopValues(profiles.Select(h => h.Cpu));
        txtOs.ItemsSource = TopValues(profiles.Select(h => h.OperatingSystem));
        txtRamDetail.ItemsSource = TopValues(profiles.Select(h => h.RamDetail));
        txtGpu.ItemsSource = TopValues(profiles.Select(h => h.Gpu));
        txtStorageDetail.ItemsSource = TopValues(profiles.Select(h => h.StorageDetail));
        txtModel.ItemsSource = TopValues(profiles.Select(h => h.Model));
        txtMainboard.ItemsSource = TopValues(profiles.Select(h => h.Mainboard));
        txtDisplaySpec.ItemsSource = TopValues(profiles.Select(h => h.DisplaySpec));
    }

    private void ApplyPendingSelection()
    {
        if (!_pendingSelectDeviceId.HasValue) return;
        Guid targetId = _pendingSelectDeviceId.Value;
        HardwareCardVm? card = _cards.FirstOrDefault(c => c.DeviceId == targetId);
        if (card is null && chkShowAllTypes.IsChecked != true)
        {
            chkShowAllTypes.IsChecked = true;
            ApplyFiltersAndSummary();
            card = _cards.FirstOrDefault(c => c.DeviceId == targetId);
        }

        if (card is not null)
        {
            lstDevices.SelectedItem = card;
            lstDevices.ScrollIntoView(card);
            _pendingSelectDeviceId = null;
        }
    }

    private void ApplyFiltersAndSummary()
    {
        if (!IsLoaded) return;

        bool showAllTypes = chkShowAllTypes.IsChecked == true;
        DateTime now = DateTime.Now;
        List<InventoryDevice> scoped = _allDevices
            .Where(d => d.IsManagedDevice &&
                        (showAllTypes ||
                         DeviceTypeService.ResolveHardwareRole(_typeDefinitions, d.DeviceTypeId, d.DeviceType) != HardwareFormFactorRole.None))
            .ToList();

        int total = scoped.Count;
        int missingCount = scoped.Count(d => d.Hardware is null || !d.Hardware.HasAnyData);
        int completedCount = total - missingCount;
        int lowRamCount = scoped.Count(d => d.Hardware?.NeedsRamUpgrade == true);
        int hddCount = scoped.Count(d => d.Hardware?.UsesHdd == true);
        int warrantyAlert = scoped.Count(d =>
            d.Hardware is not null && (d.Hardware.IsWarrantyExpired(now) || d.Hardware.IsWarrantyExpiringSoon(now)));

        static void SetGauge(DonutGauge gauge, int value, int denom)
        {
            double pct = denom > 0 ? Math.Round(value * 100.0 / denom, 0) : 0;
            gauge.Percentage = pct;
            gauge.CenterText = $"{pct:0}%";
        }

        SetGauge(gaugeCompleted, completedCount, total);
        txtKpiCompletedCount.Text = $"{completedCount:N0}/{total:N0}";

        SetGauge(gaugeMissing, missingCount, total);
        txtKpiMissingCount.Text = missingCount.ToString("N0");

        SetGauge(gaugeLowRam, lowRamCount, total);
        txtKpiLowRamCount.Text = lowRamCount.ToString("N0");

        SetGauge(gaugeHdd, hddCount, total);
        txtKpiHddCount.Text = hddCount.ToString("N0");

        SetGauge(gaugeWarranty, warrantyAlert, total);
        txtKpiWarrantyCount.Text = warrantyAlert.ToString("N0");

        string query = txtSearch.Text?.Trim() ?? string.Empty;
        string dept = cboDeptFilter.SelectedItem as string ?? "Tất cả bộ phận";
        Guid? prevSelectedId = _selectedDevice?.DeviceId;

        Brush accent = TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue;
        Brush warning = TryFindResource("ThemeWarningBrush") as Brush ?? Brushes.DarkOrange;
        Brush success = TryFindResource("ThemeSuccessBrush") as Brush ?? Brushes.SeaGreen;

        List<HardwareCardVm> filtered = scoped
            .Where(d =>
            {
                HardwareProfile? hw = d.Hardware;

                if (dept != "Tất cả bộ phận" && !string.Equals(d.Department?.Trim(), dept, StringComparison.OrdinalIgnoreCase))
                    return false;

                bool chipMatch = _quickChip switch
                {
                    "Missing" => hw is null || !hw.HasAnyData,
                    "LowRam" => hw?.NeedsRamUpgrade == true,
                    "Hdd" => hw?.UsesHdd == true,
                    "Warranty" => hw is not null && (hw.IsWarrantyExpired(now) || hw.IsWarrantyExpiringSoon(now)),
                    _ => true
                };
                if (!chipMatch) return false;

                if (query.Length == 0) return true;
                return Contains(d.Hostname, query) ||
                       Contains(d.IpAddress, query) ||
                       Contains(d.Owner, query) ||
                       Contains(d.Department, query) ||
                       Contains(d.AssetTag, query) ||
                       Contains(hw?.Model, query) ||
                       Contains(hw?.SerialNumber, query) ||
                       Contains(hw?.Cpu, query) ||
                       Contains(hw?.Mainboard, query) ||
                       Contains(hw?.OperatingSystem, query);
            })
            .OrderBy(d => d.Hardware is null || !d.Hardware.HasAnyData ? 0 : 1)
            .ThenBy(d => d.Hostname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Ipv4SortKey)
            .Select(d =>
            {
                HardwareProfile? hw = d.Hardware;
                bool hasData = hw?.HasAnyData == true;
                string badge = !hasData ? "Chưa nhập"
                    : hw!.NeedsRamUpgrade ? "RAM ≤ 8G"
                    : hw.UsesHdd ? "HDD"
                    : "Đã nhập";
                Brush badgeFg = !hasData ? warning : (hw!.NeedsRamUpgrade || hw.UsesHdd ? accent : success);

                string name = string.IsNullOrWhiteSpace(d.Hostname) || d.Hostname == "—" ? d.IpAddress : d.Hostname;
                string sub = $"{d.IpAddress} · {d.DeviceType}";
                if (!string.IsNullOrWhiteSpace(d.Department)) sub += $" · {d.Department}";

                string preview = hasData
                    ? BuildCompactPreview(hw!)
                    : "Bấm để nhập cấu hình phần cứng...";

                return new HardwareCardVm(
                    d.DeviceId, name, sub, preview, badge, badgeFg,
                    _isMultiSelectMode ? Visibility.Visible : Visibility.Collapsed,
                    _checkedDeviceIds.Contains(d.DeviceId));
            })
            .ToList();

        // Giữ danh sách tích chọn chỉ trong phạm vi đang hiển thị để tránh áp dụng nhầm máy bị ẩn bởi bộ lọc.
        var visibleIds = new HashSet<Guid>(filtered.Select(c => c.DeviceId));
        _checkedDeviceIds.RemoveWhere(id => !visibleIds.Contains(id));

        _cards.ReplaceAll(filtered);
        UpdateBatchActionBar();

        if (prevSelectedId.HasValue)
        {
            HardwareCardVm? keep = _cards.FirstOrDefault(c => c.DeviceId == prevSelectedId.Value);
            if (keep is not null)
            {
                lstDevices.SelectedItem = keep;
            }
        }
    }

    private static string BuildCompactPreview(HardwareProfile hw)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(hw.Cpu)) parts.Add(hw.Cpu.Trim());
        if (hw.RamGb.HasValue && hw.RamGb.Value > 0) parts.Add($"{hw.RamGb.Value}GB RAM");
        var (nvme, sata, hdd) = hw.GetEffectiveDriveCounts();
        var drv = new List<string>(3);
        if (nvme > 0) drv.Add($"{nvme}× NVMe");
        if (sata > 0) drv.Add($"{sata}× SATA");
        if (hdd > 0) drv.Add($"{hdd}× HDD");
        if (drv.Count > 0)
            parts.Add(string.Join(" + ", drv));
        else if (!string.IsNullOrWhiteSpace(hw.StorageType) && hw.StorageType != "Chưa rõ")
            parts.Add(hw.StorageGb.HasValue ? $"{hw.StorageGb.Value}GB {hw.StorageType}" : hw.StorageType);
        else if (!string.IsNullOrWhiteSpace(hw.Model))
            parts.Add(hw.Model.Trim());
        return parts.Count > 0 ? string.Join(" · ", parts) : "Đã có ghi chú cấu hình";
    }

    private async void LstDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRevertingSelection) return;

        if (!_isLoading && !_isSaving && IsHardwareEditorDirty())
        {
            HardwareCardVm? targetCard = lstDevices.SelectedItem as HardwareCardVm;
            bool discard = await AppDialog.ConfirmAsync(
                this,
                "Thay đổi chưa lưu",
                "Bạn có thay đổi cấu hình phần cứng chưa lưu. Bạn muốn bỏ qua để chuyển máy khác hay ở lại lưu?",
                confirmText: "Bỏ thay đổi",
                cancelText: "Ở lại",
                tone: AppDialogTone.Warning);

            if (!discard)
            {
                _isRevertingSelection = true;
                try
                {
                    lstDevices.SelectedItem = _cards.FirstOrDefault(c => c.DeviceId == _selectedDevice?.DeviceId);
                }
                finally
                {
                    _isRevertingSelection = false;
                }
                return;
            }

            if (targetCard is null)
            {
                _selectedDevice = null;
                _hardwareBaselineSignature = string.Empty;
                pnlEditorScroll.Visibility = Visibility.Collapsed;
                pnlEmptySelection.Visibility = Visibility.Visible;
                return;
            }

            _selectedDevice = _allDevices.FirstOrDefault(d => d.DeviceId == targetCard.DeviceId);
            if (_selectedDevice is not null) LoadDeviceIntoEditor(_selectedDevice);
            return;
        }

        if (lstDevices.SelectedItem is not HardwareCardVm card)
        {
            _selectedDevice = null;
            _hardwareBaselineSignature = string.Empty;
            pnlEditorScroll.Visibility = Visibility.Collapsed;
            pnlEmptySelection.Visibility = Visibility.Visible;
            return;
        }

        _selectedDevice = _allDevices.FirstOrDefault(d => d.DeviceId == card.DeviceId);
        if (_selectedDevice is null) return;

        LoadDeviceIntoEditor(_selectedDevice);
    }

    private DeviceFormFactor ClassifyFormFactor(InventoryDevice device)
    {
        HardwareFormFactorRole role = DeviceTypeService.ResolveHardwareRole(_typeDefinitions, device.DeviceTypeId, device.DeviceType);
        return role switch
        {
            HardwareFormFactorRole.Laptop => DeviceFormFactor.Laptop,
            HardwareFormFactorRole.DesktopModular => DeviceFormFactor.DesktopModular,
            _ => DeviceFormFactor.PrebuiltBox
        };
    }

    private void ApplyFormFactorLayout(DeviceFormFactor formFactor)
    {
        switch (formFactor)
        {
            case DeviceFormFactor.DesktopModular:
                txtFormFactorBadge.Text = "Desktop lắp ráp";
                txtAdaptiveTitle.Text = "THÔNG TIN MÁY ĐỂ BÀN (LINH KIỆN LINH ĐỘNG)";
                txtAdaptiveHint.Text = "Đã ẩn Model OEM / Màn hình / Pin không cần thiết cho PC để bàn.";
                pnlOemIdentity.Visibility = Visibility.Collapsed;
                pnlLaptopOnly.Visibility = Visibility.Collapsed;
                pnlDesktopModular.Visibility = Visibility.Visible;
                break;

            case DeviceFormFactor.Laptop:
                txtFormFactorBadge.Text = "Laptop";
                txtAdaptiveTitle.Text = "THÔNG TIN ĐẶC TRƯNG LAPTOP";
                txtAdaptiveHint.Text = "Hiển thị mã máy OEM, Service Tag, màn hình và sức khỏe pin.";
                pnlOemIdentity.Visibility = Visibility.Visible;
                pnlLaptopOnly.Visibility = Visibility.Visible;
                pnlDesktopModular.Visibility = Visibility.Collapsed;
                break;

            default:
                txtFormFactorBadge.Text = "Máy dựng sẵn / Đóng hộp";
                txtAdaptiveTitle.Text = "THÔNG TIN MÁY DỰNG SẴN (MINI PC / IPC / SERVER)";
                txtAdaptiveHint.Text = "Đã ẩn Màn hình & Pin — ưu tiên mã Model và Serial / Service Tag.";
                pnlOemIdentity.Visibility = Visibility.Visible;
                pnlLaptopOnly.Visibility = Visibility.Collapsed;
                pnlDesktopModular.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void LoadDeviceIntoEditor(InventoryDevice device)
    {
        pnlEmptySelection.Visibility = Visibility.Collapsed;
        pnlEditorScroll.Visibility = Visibility.Visible;

        string name = string.IsNullOrWhiteSpace(device.Hostname) || device.Hostname == "—" ? device.IpAddress : device.Hostname;
        txtSelectedTitle.Text = name;
        string ownerDept = string.IsNullOrWhiteSpace(device.OwnerDepartmentLine) ? "Chưa gán bộ phận / người dùng" : device.OwnerDepartmentLine;
        txtSelectedSub.Text = $"{device.IpAddress}  ·  {device.DeviceType}  ·  {ownerDept}";

        DeviceFormFactor formFactor = ClassifyFormFactor(device);
        ApplyFormFactorLayout(formFactor);

        HardwareProfile hw = device.Hardware ?? new HardwareProfile();
        txtCpu.Text = hw.Cpu;
        txtOs.Text = hw.OperatingSystem;
        txtRamGb.Text = hw.RamGb?.ToString() ?? string.Empty;
        txtRamDetail.Text = hw.RamDetail;
        txtGpu.Text = hw.Gpu;
        var (nvme, sata, hdd) = hw.GetEffectiveDriveCounts();
        SetDriveControls(nvme, hw.SsdNvmePerDriveGb, sata, hw.SsdSataPerDriveGb, hdd, hw.HddPerDriveGb);
        txtStorageDetail.Text = hw.StorageDetail;

        txtModel.Text = hw.Model;
        txtDesktopLabel.Text = hw.Model;
        txtSerial.Text = hw.SerialNumber;
        txtMainboard.Text = hw.Mainboard;
        txtDisplaySpec.Text = hw.DisplaySpec;
        txtBatteryPercent.Text = hw.BatteryHealthPercent?.ToString() ?? string.Empty;
        dpPurchaseDate.SelectedDate = hw.PurchaseDate;
        dpWarrantyUntil.SelectedDate = hw.WarrantyUntil;
        txtUpgradeNotes.Text = hw.UpgradeNotes;

        txtAttachedComponents.Text = device.AttachedComponents is { Count: > 0 }
            ? string.Join("  ·  ", device.AttachedComponents)
            : "Không có";
        _hardwareBaselineSignature = BuildHardwareEditorSignature();
    }

    private void BtnStoragePicker_Click(object sender, RoutedEventArgs e)
    {
        if (StoragePickerPopup.IsOpen)
        {
            StoragePickerPopup.IsOpen = false;
            return;
        }
        if (Environment.TickCount64 - _lastStoragePopupClosedTick < 220)
        {
            return;
        }
        StoragePickerPopup.IsOpen = true;
    }

    private void BtnStoragePopupDone_Click(object sender, RoutedEventArgs e)
    {
        UpdateStorageSummaryLabel();
        StoragePickerPopup.IsOpen = false;
    }

    private void SetDriveControls(int nvme, int? nvmeGb, int sata, int? sataGb, int hdd, int? hddGb)
    {
        _isSyncingDriveControls = true;
        try
        {
            nvme = Math.Clamp(nvme, 0, 16);
            sata = Math.Clamp(sata, 0, 16);
            hdd = Math.Clamp(hdd, 0, 16);
            chkNvme.IsChecked = nvme > 0;
            txtNvmeCount.Text = nvme.ToString();
            cboNvmeCap.Text = HardwareProfile.FormatCapacityLabel(nvmeGb);
            chkSata.IsChecked = sata > 0;
            txtSataCount.Text = sata.ToString();
            cboSataCap.Text = HardwareProfile.FormatCapacityLabel(sataGb);
            chkHdd.IsChecked = hdd > 0;
            txtHddCount.Text = hdd.ToString();
            cboHddCap.Text = HardwareProfile.FormatCapacityLabel(hddGb);
        }
        finally
        {
            _isSyncingDriveControls = false;
        }
        UpdateStorageSummaryLabel();
    }

    private void UpdateStorageSummaryLabel()
    {
        int nvme = ReadClampedDriveCount(txtNvmeCount);
        int sata = ReadClampedDriveCount(txtSataCount);
        int hdd = ReadClampedDriveCount(txtHddCount);
        int? nvmeGb = HardwareProfile.ParseCapacityToGb(cboNvmeCap.Text);
        int? sataGb = HardwareProfile.ParseCapacityToGb(cboSataCap.Text);
        int? hddGb = HardwareProfile.ParseCapacityToGb(cboHddCap.Text);

        var parts = new List<string>(3);
        if (nvme > 0) parts.Add(nvmeGb > 0 ? $"{nvme}× NVMe ({HardwareProfile.FormatCapacityLabel(nvmeGb)})" : $"{nvme}× NVMe");
        if (sata > 0) parts.Add(sataGb > 0 ? $"{sata}× SSD SATA ({HardwareProfile.FormatCapacityLabel(sataGb)})" : $"{sata}× SSD SATA");
        if (hdd > 0) parts.Add(hddGb > 0 ? $"{hdd}× HDD ({HardwareProfile.FormatCapacityLabel(hddGb)})" : $"{hdd}× HDD");

        int totalDrives = nvme + sata + hdd;
        int? totalGb = HardwareProfile.ComputeTotalStorageGb(nvme, nvmeGb, sata, sataGb, hdd, hddGb);

        if (parts.Count == 0)
        {
            txtStoragePickerSummary.Text = "Chưa chọn ổ cứng";
            txtPopupStorageTotal.Text = "Tổng tự tính: 0 GB (0 ổ)";
            return;
        }

        string capSuffix = totalGb.HasValue ? $" · {totalGb.Value:N0} GB" : string.Empty;
        txtStoragePickerSummary.Text = string.Join(" + ", parts) + capSuffix;
        txtPopupStorageTotal.Text = totalGb.HasValue
            ? $"Tổng tự tính: {totalGb.Value:N0} GB ({totalDrives} ổ)"
            : $"Đã chọn {totalDrives} ổ (chưa nhập dung lượng/ổ)";
    }

    private void DriveCapacity_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingDriveControls || !IsLoaded) return;
        Dispatcher.BeginInvoke(new Action(UpdateStorageSummaryLabel));
    }

    private void DriveCapacity_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isSyncingDriveControls || !IsLoaded) return;
        UpdateStorageSummaryLabel();
    }

    private static int ReadClampedDriveCount(TextBox box) =>
        int.TryParse(box.Text?.Trim(), out int v) ? Math.Clamp(v, 0, 16) : 0;

    private (CheckBox Chk, TextBox Box) ResolveDrivePair(string key) => key switch
    {
        "Nvme" => (chkNvme, txtNvmeCount),
        "Sata" => (chkSata, txtSataCount),
        _ => (chkHdd, txtHddCount)
    };

    private void DriveCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isSyncingDriveControls || sender is not CheckBox { Tag: string key } chk) return;
        _isSyncingDriveControls = true;
        try
        {
            (_, TextBox box) = ResolveDrivePair(key);
            if (chk.IsChecked == true)
            {
                if (ReadClampedDriveCount(box) == 0) box.Text = "1";
            }
            else
            {
                box.Text = "0";
            }
        }
        finally
        {
            _isSyncingDriveControls = false;
        }
        UpdateStorageSummaryLabel();
    }

    private void BtnDriveStep_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        string[] parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out int delta)) return;

        _isSyncingDriveControls = true;
        try
        {
            (CheckBox chk, TextBox box) = ResolveDrivePair(parts[0]);
            int next = Math.Clamp(ReadClampedDriveCount(box) + delta, 0, 16);
            box.Text = next.ToString();
            chk.IsChecked = next > 0;
        }
        finally
        {
            _isSyncingDriveControls = false;
        }
        UpdateStorageSummaryLabel();
    }

    private void DriveCount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSyncingDriveControls || !IsLoaded || sender is not TextBox { Tag: string key } box) return;
        _isSyncingDriveControls = true;
        try
        {
            (CheckBox chk, _) = ResolveDrivePair(key);
            chk.IsChecked = ReadClampedDriveCount(box) > 0;
        }
        finally
        {
            _isSyncingDriveControls = false;
        }
        UpdateStorageSummaryLabel();
    }

    private void BtnCopySpec_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null) return;
        HardwareProfile? snapshot = BuildProfileFromEditor(prev: _selectedDevice.Hardware, out bool isValid);
        if (!isValid || snapshot is null) return;

        // Quy tắc an toàn: tuyệt đối KHÔNG sao chép Serial / Service Tag và Sức khỏe Pin (%).
        snapshot.SerialNumber = string.Empty;
        snapshot.BatteryHealthPercent = null;
        _copiedHardwareClipboard = snapshot;
        btnPasteSpec.IsEnabled = true;
        string srcName = _selectedDevice.Hostname == "—" ? _selectedDevice.IpAddress : _selectedDevice.Hostname;
        txtStatusHint.Text = $"Đã sao chép cấu hình mẫu từ {srcName} (trừ Serial & Pin)";
        ToastHost.Show("Đã sao chép cấu hình", $"Đã sao chép thông số dùng chung từ {srcName} (không gồm Serial & Pin).", ToastKind.Info);
    }

    private void BtnPasteSpec_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is null || _copiedHardwareClipboard is null) return;

        if (_selectedDevice.Hardware?.HasAnyData == true)
        {
            bool confirm = AppDialog.ConfirmBlocking(
                this,
                "Xác nhận dán cấu hình",
                "Thiết bị này đã có dữ liệu phần cứng. Bạn có muốn dán đè cấu hình mẫu lên không?\n(Serial / Service Tag và Sức khỏe Pin sẽ được giữ nguyên.)",
                confirmText: "Dán đè",
                cancelText: "Hủy",
                tone: AppDialogTone.Warning);
            if (!confirm) return;
        }

        HardwareProfile clip = _copiedHardwareClipboard;
        txtCpu.Text = clip.Cpu;
        txtOs.Text = clip.OperatingSystem;
        txtRamGb.Text = clip.RamGb?.ToString() ?? string.Empty;
        txtRamDetail.Text = clip.RamDetail;
        txtGpu.Text = clip.Gpu;
        var (nvme, sata, hdd) = clip.GetEffectiveDriveCounts();
        SetDriveControls(nvme, clip.SsdNvmePerDriveGb, sata, clip.SsdSataPerDriveGb, hdd, clip.HddPerDriveGb);
        txtStorageDetail.Text = clip.StorageDetail;
        txtModel.Text = clip.Model;
        txtDesktopLabel.Text = clip.Model;
        txtMainboard.Text = clip.Mainboard;
        txtDisplaySpec.Text = clip.DisplaySpec;
        dpPurchaseDate.SelectedDate = clip.PurchaseDate;
        dpWarrantyUntil.SelectedDate = clip.WarrantyUntil;
        txtUpgradeNotes.Text = clip.UpgradeNotes;
        txtStatusHint.Text = "Đã dán cấu hình mẫu (đã giữ nguyên Serial & Pin) — bấm Lưu để xác nhận.";
        ToastHost.Show("Đã dán cấu hình", "Đã giữ nguyên Serial / Service Tag và Pin. Bấm Lưu để xác nhận.", ToastKind.Info);
    }

    private HardwareProfile? BuildProfileFromEditor(HardwareProfile? prev, out bool isValid)
    {
        isValid = false;
        if (_selectedDevice is null) return null;

        int? ramGb = ParseOptionalPositiveInt(txtRamGb.Text, "RAM (GB)", 1, 2048);
        if (ramGb == -1) return null;
        int? batteryPct = pnlLaptopOnly.Visibility == Visibility.Visible
            ? ParseOptionalPositiveInt(txtBatteryPercent.Text, "Pin (%)", 0, 100)
            : prev?.BatteryHealthPercent;
        if (batteryPct == -1) return null;

        int nvmeCount = ReadClampedDriveCount(txtNvmeCount);
        int sataCount = ReadClampedDriveCount(txtSataCount);
        int hddCount = ReadClampedDriveCount(txtHddCount);
        int? nvmeGb = HardwareProfile.ParseCapacityToGb(cboNvmeCap.Text);
        int? sataGb = HardwareProfile.ParseCapacityToGb(cboSataCap.Text);
        int? hddGb = HardwareProfile.ParseCapacityToGb(cboHddCap.Text);
        int? computedStorageGb = HardwareProfile.ComputeTotalStorageGb(nvmeCount, nvmeGb, sataCount, sataGb, hddCount, hddGb);

        DeviceFormFactor formFactor = ClassifyFormFactor(_selectedDevice);
        isValid = true;
        return new HardwareProfile
        {
            Cpu = txtCpu.Text?.Trim() ?? string.Empty,
            OperatingSystem = txtOs.Text?.Trim() ?? string.Empty,
            RamGb = ramGb,
            RamDetail = txtRamDetail.Text?.Trim() ?? string.Empty,
            Gpu = txtGpu.Text?.Trim() ?? string.Empty,
            SsdNvmeCount = nvmeCount,
            SsdNvmePerDriveGb = nvmeGb,
            SsdSataCount = sataCount,
            SsdSataPerDriveGb = sataGb,
            HddCount = hddCount,
            HddPerDriveGb = hddGb,
            StorageType = HardwareProfile.DeriveStorageType(nvmeCount, sataCount, hddCount),
            StorageGb = computedStorageGb ?? prev?.StorageGb,
            StorageDetail = txtStorageDetail.Text?.Trim() ?? string.Empty,
            Model = formFactor == DeviceFormFactor.DesktopModular
                ? (txtDesktopLabel.Text?.Trim() ?? string.Empty)
                : (txtModel.Text?.Trim() ?? string.Empty),
            SerialNumber = formFactor == DeviceFormFactor.DesktopModular
                ? (prev?.SerialNumber ?? string.Empty)
                : (txtSerial.Text?.Trim() ?? string.Empty),
            Mainboard = formFactor == DeviceFormFactor.DesktopModular
                ? (txtMainboard.Text?.Trim() ?? string.Empty)
                : (prev?.Mainboard ?? string.Empty),
            DisplaySpec = formFactor == DeviceFormFactor.Laptop
                ? (txtDisplaySpec.Text?.Trim() ?? string.Empty)
                : (prev?.DisplaySpec ?? string.Empty),
            BatteryHealthPercent = batteryPct,
            PurchaseDate = dpPurchaseDate.SelectedDate,
            WarrantyUntil = dpWarrantyUntil.SelectedDate,
            UpgradeNotes = txtUpgradeNotes.Text?.Trim() ?? string.Empty
        };
    }

    private async void BtnSaveHardware_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentAsync(moveToNext: false);

    private async void BtnSaveAndNext_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentAsync(moveToNext: true);

    private async Task SaveCurrentAsync(bool moveToNext)
    {
        if (_selectedDevice is null || _isSaving) return;

        HardwareProfile? updated = BuildProfileFromEditor(_selectedDevice.Hardware, out bool isValid);
        if (!isValid || updated is null) return;

        Guid savedId = _selectedDevice.DeviceId;
        int currentIndex = _cards.ToList().FindIndex(c => c.DeviceId == savedId);
        _selectedDevice.Hardware = updated.HasAnyData ? updated : null;

        _isSaving = true;
        btnSaveHardware.IsEnabled = false;
        btnSaveAndNext.IsEnabled = false;
        try
        {
            List<InventoryDevice> baseline = _baselineSnapshot;
            List<InventoryDevice> current = _allDevices;
            await Task.Run(() =>
            {
                _inventoryService.SaveMerged(baseline, current);
                List<DeviceAuditLogEntry> diff = DeviceAuditLogService.DiffDevices(baseline, current, "HardwareProfile");
                if (diff.Count > 0)
                {
                    _auditLogService.AppendEntries(diff);
                }
            });

            _baselineSnapshot = _allDevices.Select(d => d.Clone()).ToList();
            _lastStorageStamp = await Task.Run(() => _inventoryService.GetStorageStamp());
            _hardwareBaselineSignature = BuildHardwareEditorSignature();
            RebuildAutoSuggestLists(_allDevices);
            ApplyFiltersAndSummary();
            txtStatusHint.Text = $"Đã lưu cấu hình lúc {DateTime.Now:HH:mm:ss}";
            ToastHost.Show("Đã lưu phần cứng", moveToNext ? "Đã lưu và chuyển sang máy tiếp theo." : "Đã cập nhật cấu hình phần cứng.", ToastKind.Success);

            if (moveToNext && _cards.Count > 0)
            {
                // Ưu tiên nhảy tới máy "Chưa nhập" tiếp theo; nếu không còn thì nhảy sang thẻ kế tiếp.
                HardwareCardVm? next = _cards.FirstOrDefault(c => c.DeviceId != savedId && c.ProfileBadge == "Chưa nhập")
                    ?? (currentIndex >= 0 && currentIndex + 1 < _cards.Count ? _cards[currentIndex + 1] : _cards.FirstOrDefault(c => c.DeviceId != savedId));
                if (next is not null)
                {
                    lstDevices.SelectedItem = next;
                    lstDevices.ScrollIntoView(next);
                }
            }
        }
        catch (Exception ex)
        {
            await AppDialog.ErrorAsync(this, "Lỗi lưu dữ liệu", "Không thể lưu cấu hình phần cứng.", ex.ToString());
        }
        finally
        {
            _isSaving = false;
            btnSaveHardware.IsEnabled = true;
            btnSaveAndNext.IsEnabled = true;
        }
    }

    private int? ParseOptionalPositiveInt(string? raw, string label, int min, int max)
    {
        string text = raw?.Trim() ?? string.Empty;
        if (text.Length == 0) return null;
        if (!int.TryParse(text, out int value) || value < min || value > max)
        {
            AppDialog.ShowBlocking(this, "Dữ liệu chưa hợp lệ", $"{label} phải là số nguyên từ {min} đến {max}.", AppDialogTone.Warning, "Đã hiểu");
            return -1;
        }
        return value;
    }

    private void BtnOpenNetworkProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedDevice is not null)
        {
            OpenDeviceProfileRequested?.Invoke(_selectedDevice);
        }
    }

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) =>
        await RefreshAsync(forceReload: true);

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_searchDebounceTimer is null)
        {
            _searchDebounceTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(180)
            };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                ApplyFiltersAndSummary();
            };
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void FilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ApplyFiltersAndSummary();

    private void ChkShowAllTypes_Changed(object sender, RoutedEventArgs e) =>
        ApplyFiltersAndSummary();

    private void BtnQuickChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            _quickChip = tag;
            ApplyChipStyles();
            ApplyFiltersAndSummary();
        }
    }

    private void ApplyChipStyles()
    {
        Brush accent = TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue;
        Brush border = TryFindResource("ThemeBorderBrush") as Brush ?? Brushes.Gray;

        var cards = new (Border Card, string Key)[]
        {
            (cardKpiAll, "All"),
            (cardKpiMissing, "Missing"),
            (cardKpiLowRam, "LowRam"),
            (cardKpiHdd, "Hdd"),
            (cardKpiWarranty, "Warranty")
        };

        foreach (var (card, key) in cards)
        {
            bool active = string.Equals(_quickChip, key, StringComparison.OrdinalIgnoreCase);
            card.BorderBrush = active ? accent : border;
            card.BorderThickness = new Thickness(active ? 1.8 : 1);
        }
    }

    private static bool Contains(string? source, string query) =>
        !string.IsNullOrWhiteSpace(source) && source.Contains(query, StringComparison.OrdinalIgnoreCase);

    private enum DeviceFormFactor
    {
        DesktopModular,
        Laptop,
        PrebuiltBox
    }

    private void BtnToggleMultiSelect_Click(object sender, RoutedEventArgs e)
    {
        _isMultiSelectMode = !_isMultiSelectMode;
        if (!_isMultiSelectMode)
        {
            _checkedDeviceIds.Clear();
        }
        btnToggleMultiSelect.Content = _isMultiSelectMode ? "Đóng chọn nhiều" : "Chọn nhiều";
        pnlBatchSelectTools.Visibility = _isMultiSelectMode ? Visibility.Visible : Visibility.Collapsed;
        pnlBatchActionBar.Visibility = _isMultiSelectMode ? Visibility.Visible : Visibility.Collapsed;
        ApplyFiltersAndSummary();
    }

    private void BtnCancelBatch_Click(object sender, RoutedEventArgs e)
    {
        _isMultiSelectMode = false;
        _checkedDeviceIds.Clear();
        btnToggleMultiSelect.Content = "Chọn nhiều";
        pnlBatchSelectTools.Visibility = Visibility.Collapsed;
        pnlBatchActionBar.Visibility = Visibility.Collapsed;
        ApplyFiltersAndSummary();
    }

    private void BatchCardCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HardwareCardVm card })
        {
            if (card.IsChecked) _checkedDeviceIds.Add(card.DeviceId);
            else _checkedDeviceIds.Remove(card.DeviceId);
            UpdateBatchActionBar();
        }
        e.Handled = true;
    }

    private void BtnBatchSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (HardwareCardVm card in _cards)
        {
            card.IsChecked = true;
            _checkedDeviceIds.Add(card.DeviceId);
        }
        UpdateBatchActionBar();
    }

    private void BtnBatchClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (HardwareCardVm card in _cards)
        {
            card.IsChecked = false;
        }
        _checkedDeviceIds.Clear();
        UpdateBatchActionBar();
    }

    private void UpdateBatchActionBar()
    {
        int count = _checkedDeviceIds.Count;
        txtBatchCount.Text = $"Đã chọn {count:N0} máy";
        btnApplyBatch.IsEnabled = count > 0 && !_isSaving;
    }

    private async void BtnApplyBatch_Click(object sender, RoutedEventArgs e)
    {
        if (_checkedDeviceIds.Count == 0 || _isSaving) return;

        HardwareProfile? template = null;
        if (_selectedDevice is not null && pnlEditorScroll.Visibility == Visibility.Visible)
        {
            template = BuildProfileFromEditor(_selectedDevice.Hardware, out bool isValid);
            if (!isValid) return;
        }
        else if (_copiedHardwareClipboard is not null)
        {
            template = _copiedHardwareClipboard.Clone();
        }

        if (template is null || !template.HasAnyData)
        {
            await AppDialog.InfoAsync(
                this,
                "Chưa có cấu hình mẫu",
                "Hãy chọn 1 máy mẫu đã nhập cấu hình (hoặc bấm Sao chép cấu hình) trước khi áp dụng hàng loạt.");
            return;
        }

        int count = _checkedDeviceIds.Count;
        string sourceLabel = _selectedDevice is not null && pnlEditorScroll.Visibility == Visibility.Visible
            ? $"máy đang mở ({(_selectedDevice.Hostname == "—" ? _selectedDevice.IpAddress : _selectedDevice.Hostname)})"
            : "cấu hình đã sao chép";
        AppDialogChoice choice = await AppDialog.ChoiceAsync(
            this,
            "Áp dụng cấu hình hàng loạt",
            $"Áp dụng cấu hình từ {sourceLabel} cho {count:N0} thiết bị đã tích chọn.\n\nLuôn giữ nguyên Serial / Service Tag và Sức khỏe Pin của từng máy.",
            primaryText: "Chỉ điền ô trống",
            secondaryText: "Ghi đè dùng chung",
            cancelText: "Hủy",
            tone: AppDialogTone.Question);

        if (choice == AppDialogChoice.Cancel) return;
        bool overwrite = choice == AppDialogChoice.Secondary;

        _isSaving = true;
        btnApplyBatch.IsEnabled = false;
        btnSaveHardware.IsEnabled = false;
        btnSaveAndNext.IsEnabled = false;
        try
        {
            var targetIds = new HashSet<Guid>(_checkedDeviceIds);
            foreach (InventoryDevice dev in _allDevices)
            {
                if (!targetIds.Contains(dev.DeviceId)) continue;
                HardwareProfile merged = HardwareProfile.ApplySharedTemplate(dev.Hardware, template, dev.DeviceType, overwrite);
                dev.Hardware = merged.HasAnyData ? merged : null;
            }

            if (_selectedDevice is not null && targetIds.Contains(_selectedDevice.DeviceId))
            {
                LoadDeviceIntoEditor(_selectedDevice);
            }

            List<InventoryDevice> baseline = _baselineSnapshot;
            List<InventoryDevice> current = _allDevices;
            await Task.Run(() =>
            {
                _inventoryService.SaveMerged(baseline, current);
                List<DeviceAuditLogEntry> diff = DeviceAuditLogService.DiffDevices(baseline, current, "HardwareBatchApply");
                if (diff.Count > 0)
                {
                    _auditLogService.AppendEntries(diff);
                }
            });

            _baselineSnapshot = _allDevices.Select(d => d.Clone()).ToList();
            _lastStorageStamp = await Task.Run(() => _inventoryService.GetStorageStamp());
            RebuildAutoSuggestLists(_allDevices);

            _isMultiSelectMode = false;
            _checkedDeviceIds.Clear();
            btnToggleMultiSelect.Content = "Chọn nhiều";
            pnlBatchSelectTools.Visibility = Visibility.Collapsed;
            pnlBatchActionBar.Visibility = Visibility.Collapsed;
            ApplyFiltersAndSummary();
            txtStatusHint.Text = $"Đã áp dụng cấu hình cho {count:N0} máy ({(overwrite ? "ghi đè" : "chỉ ô trống")})";
            ToastHost.Show("Áp dụng hàng loạt thành công", $"Đã cập nhật {count:N0} thiết bị ({(overwrite ? "ghi đè dùng chung" : "chỉ điền ô trống")}).", ToastKind.Success);
        }
        catch (Exception ex)
        {
            await AppDialog.ErrorAsync(
                this,
                "Lỗi lưu dữ liệu",
                "Không thể áp dụng cấu hình hàng loạt cho các thiết bị đã chọn.",
                ex.ToString());
        }
        finally
        {
            _isSaving = false;
            btnSaveHardware.IsEnabled = true;
            btnSaveAndNext.IsEnabled = true;
            UpdateBatchActionBar();
        }
    }

    private sealed class HardwareCardVm : INotifyPropertyChanged
    {
        private bool _isChecked;
        public Guid DeviceId { get; }
        public string Hostname { get; }
        public string Subtitle { get; }
        public string SpecPreview { get; }
        public string ProfileBadge { get; }
        public Brush BadgeFg { get; }
        public Visibility CheckVisibility { get; }
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public HardwareCardVm(
            Guid deviceId,
            string hostname,
            string subtitle,
            string specPreview,
            string profileBadge,
            Brush badgeFg,
            Visibility checkVisibility,
            bool isChecked)
        {
            DeviceId = deviceId;
            Hostname = hostname;
            Subtitle = subtitle;
            SpecPreview = specPreview;
            ProfileBadge = profileBadge;
            BadgeFg = badgeFg;
            CheckVisibility = checkVisibility;
            _isChecked = isChecked;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class BatchObservableCollection<T> : ObservableCollection<T>
    {
        public void ReplaceAll(IEnumerable<T> items)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (T item in items) Items.Add(item);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
