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
    private readonly List<HostScanResult> _latestScan;
    private bool _isLoading;

    public DeviceInventoryWindow(IEnumerable<HostScanResult> latestScan)
    {
        InitializeComponent();
        _latestScan = latestScan.ToList();
        foreach (InventoryDevice device in _service.Load()) _inventory.Add(device);
        DeviceInventoryService.MergeScanResults(_inventory, _latestScan);
        dgScanList.ItemsSource = _inventory;
        itemsDeviceCards.ItemsSource = _inventory;
        _isLoading = true;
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
        string query = sender is TextBox box ? box.Text.Trim() : string.Empty;
        IEnumerable<InventoryDevice> filtered = _inventory.Where(device =>
            string.IsNullOrWhiteSpace(query) ||
            device.IpAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.Hostname.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.MacAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            device.DeviceType.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (sender == txtScanSearch) dgScanList.ItemsSource = filtered.ToList();
        else itemsDeviceCards.ItemsSource = filtered.ToList();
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
            _service.Save(_inventory);
            RefreshCounters();
            if (showMessage) MessageBox.Show(this, "Danh mục thiết bị đã được lưu.", "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể lưu danh mục thiết bị.\n{ex.Message}", "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Error);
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
            static string Esc(string? value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
            var lines = new List<string> { "IP,Hostname,MAC,Manufacturer,DeviceType,Status,PingMs,OpenTcpPorts,FirstSeen,LastSeen,Notes" };
            lines.AddRange(_inventory.Select(x => string.Join(",", new[] { x.IpAddress, x.Hostname, x.MacAddress, x.Manufacturer, x.DeviceType, x.Status, x.PingMs?.ToString() ?? string.Empty, x.OpenTcpPorts, x.FirstSeen.ToString("O"), x.LastSeen.ToString("O"), x.Notes }.Select(Esc))));
            File.WriteAllText(dialog.FileName, "\uFEFF" + string.Join(Environment.NewLine, lines), new UTF8Encoding(true));
            MessageBox.Show(this, "Đã xuất danh mục thiết bị.", "NetworkTools", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Không thể xuất CSV", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
