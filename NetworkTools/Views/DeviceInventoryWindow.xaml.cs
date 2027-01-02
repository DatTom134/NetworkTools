using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NetworkTools;

public partial class DeviceInventoryWindow : Window
{
    private readonly DeviceInventoryService _service = new();
    private readonly ObservableCollection<InventoryDevice> _inventory = new();
    private List<InventoryDevice> _baselineSnapshot = new();
    private readonly List<HostScanResult> _latestScan;
    private bool _isLoading;
    private bool _isUpdatingSort;
    private bool _sortDescending;

    public DeviceInventoryWindow(IEnumerable<HostScanResult> latestScan)
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);
        _isLoading = true;
        _latestScan = latestScan.ToList();
        List<InventoryDevice> loaded = _service.Load();
        _baselineSnapshot = loaded.Select(d => d.Clone()).ToList();
        foreach (InventoryDevice device in loaded) _inventory.Add(device);
        DeviceInventoryService.MergeScanResults(_inventory, _latestScan);
        cboScanIpSort.SelectedIndex = 0;
        cboInventoryIpSort.SelectedIndex = 0;
        RefreshDisplayedLists();
        RefreshCounters();
        _isLoading = false;
        if (_latestScan.Count > 0) SaveInventory(false);
        ShowDeviceInventory();
    }

    private void BtnScanList_Click(object sender, RoutedEventArgs e)
    {
        ScanListView.Visibility = Visibility.Visible;
        DeviceCardsView.Visibility = Visibility.Collapsed;
        txtPageTitle.Text = "Danh sách scan";
        txtPageDescription.Text = "Các IP được quan sát trong lần quét gần nhất và lịch sử đã lưu.";
        RefreshCounters();
    }

    private void BtnDeviceInventory_Click(object sender, RoutedEventArgs e) => ShowDeviceInventory();

    private void ShowDeviceInventory()
    {
        ScanListView.Visibility = Visibility.Collapsed;
        DeviceCardsView.Visibility = Visibility.Visible;
        txtPageTitle.Text = "Thông tin thiết bị";
        txtPageDescription.Text = "Danh mục thiết bị mạng nội bộ được lưu qua nhiều lần quét.";
        RefreshCounters();
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshDisplayedLists();
    }

    private void IpSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || _isUpdatingSort || !IsLoaded || sender is not ComboBox sortComboBox) return;

        _sortDescending = sortComboBox.SelectedIndex == 1;
        _isUpdatingSort = true;
        cboScanIpSort.SelectedIndex = _sortDescending ? 1 : 0;
        cboInventoryIpSort.SelectedIndex = _sortDescending ? 1 : 0;
        _isUpdatingSort = false;
        RefreshDisplayedLists();
    }

    private void RefreshDisplayedLists()
    {
        dgScanList.ItemsSource = GetFilteredInventory(txtScanSearch?.Text);
        itemsDeviceCards.ItemsSource = GetFilteredInventory(txtDeviceSearch?.Text);
    }

    private List<InventoryDevice> GetFilteredInventory(string? searchText)
    {
        string query = searchText?.Trim() ?? string.Empty;
        IEnumerable<InventoryDevice> filtered = _inventory.Where(device =>
            string.IsNullOrWhiteSpace(query) ||
            device.IpAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.Hostname.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            SearchMatchHelper.MatchesMac(device.MacAddress, query) ||
            device.DeviceType.Contains(query, StringComparison.OrdinalIgnoreCase));

        return (_sortDescending
                ? filtered.OrderByDescending(device => device.Ipv4SortKey)
                : filtered.OrderBy(device => device.Ipv4SortKey))
            .ToList();
    }

    private void DeviceType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || !IsLoaded) return;
        RefreshCounters();
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e) => SaveInventory(true);

    private void SaveInventory(bool showMessage)
    {
        try
        {
            _service.SaveMerged(_baselineSnapshot, _inventory);
            _baselineSnapshot = _inventory.Select(d => d.Clone()).ToList();
            RefreshCounters();
            if (showMessage) AppDialog.ShowBlocking(this, "Đã lưu danh mục", "Danh mục thiết bị đã được lưu.", AppDialogTone.Info, "Đóng");
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi lưu dữ liệu", "Không thể lưu danh mục thiết bị.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void RefreshCounters()
    {
        txtTotalCount.Text = _inventory.Count.ToString("N0");
        txtOnlineCount.Text = _inventory.Count(x => x.Status == "Online").ToString("N0");
        txtMacCount.Text = _inventory.Count(x => !string.IsNullOrWhiteSpace(x.MacAddress) && x.MacAddress != "—").ToString("N0");
        txtUnclassifiedCount.Text = _inventory.Count(x => x.DeviceType == "Chưa phân loại").ToString("N0");
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Xuất danh mục thiết bị", Filter = "CSV UTF-8 (*.csv)|*.csv", FileName = $"NetworkTools_Inventory_{DateTime.Now:yyyyMMdd_HHmmss}.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var lines = new List<string> { "IP,AdditionalIps,Hostname,MAC,Manufacturer,DeviceType,Status,PingMs,OpenTcpPorts,FirstSeen,LastSeen,Notes" };
            lines.AddRange(_inventory.Select(x => string.Join(",", new[] { x.IpAddress, string.Join("; ", x.SecondaryIps), x.Hostname, x.MacAddress, x.Manufacturer, x.DeviceType, x.Status, x.PingMs?.ToString() ?? string.Empty, x.OpenTcpPorts, x.FirstSeen.ToString("O"), x.LastSeen.ToString("O"), x.Notes }.Select(CsvExportService.EscapeField))));
            File.WriteAllText(dialog.FileName, "\uFEFF" + string.Join(Environment.NewLine, lines), new UTF8Encoding(true));
            AppDialog.ShowBlocking(this, "Đã xuất CSV", "Đã xuất danh mục thiết bị.", AppDialogTone.Info, "Đóng");
        }
        catch (Exception ex) { AppDialog.ShowBlocking(this, "Không thể xuất CSV", ex.Message, AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString()); }
    }
}
