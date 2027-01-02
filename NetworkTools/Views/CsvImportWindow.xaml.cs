using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using Microsoft.Win32;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

public partial class CsvImportWindow : Window
{
    private readonly CsvDeviceImportService _importService = new();
    private readonly DeviceInventoryService _inventoryService = new();
    private readonly DeviceAuditLogService _auditLogService = new();
    private readonly ObservableCollection<ColumnMappingRow> _mappings = new();
    private CsvImportTable? _table;

    public bool ImportCompleted { get; private set; }
    public string ImportSummaryMessage { get; private set; } = string.Empty;

    public CsvImportWindow()
    {
        InitializeComponent();
        MotionHelper.AttachWindowContentFadeIn(this);
        dgColumnMappings.ItemsSource = _mappings;
    }

    private void BtnBrowseCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            Title = "Chọn tệp CSV xuất từ Excel hoặc hệ thống khác"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            _table = _importService.ParseFile(dialog.FileName);
            _mappings.Clear();
            IReadOnlyList<string>? firstRow = _table.Rows.FirstOrDefault();

            for (int i = 0; i < _table.Headers.Count; i++)
            {
                string header = _table.Headers[i];
                string sample = firstRow is not null && i < firstRow.Count ? firstRow[i] : string.Empty;
                _mappings.Add(new ColumnMappingRow
                {
                    ColumnIndex = i,
                    CsvHeader = header,
                    SampleValue = sample,
                    AvailableTargets = CsvDeviceImportService.TargetFields,
                    SelectedTarget = CsvDeviceImportService.SuggestTargetField(header)
                });
            }

            txtImportFileInfo.Text = $"Tệp: {dialog.FileName}";
            txtImportSummary.Text = $"Tìm thấy {_table.Headers.Count:N0} cột và {_table.Rows.Count:N0} dòng dữ liệu.";
            btnExecuteImport.IsEnabled = _table.Rows.Count > 0;
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi đọc CSV", "Không thể đọc tệp CSV.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void BtnExecuteImport_Click(object sender, RoutedEventArgs e)
    {
        if (_table is null || _table.Rows.Count == 0)
        {
            return;
        }

        try
        {
            Dictionary<int, string> map = _mappings.ToDictionary(m => m.ColumnIndex, m => m.SelectedTarget);
            List<InventoryDevice> existing = _inventoryService.Load();
            CsvImportResult result = _importService.ImportAndMerge(_table, map, existing);

            _inventoryService.Save(result.MergedDevices);
            List<DeviceAuditLogEntry> auditEntries = DeviceAuditLogService.DiffDevices(existing, result.MergedDevices, "CsvImport");
            if (auditEntries.Count > 0)
            {
                _auditLogService.AppendEntries(auditEntries);
            }

            ImportCompleted = true;
            ImportSummaryMessage = $"Thêm mới {result.AddedCount:N0}, cập nhật {result.UpdatedCount:N0}, bỏ qua {result.SkippedCount:N0} dòng.";
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppDialog.ShowBlocking(this, "Lỗi nhập CSV", "Không thể nhập dữ liệu CSV.", AppDialogTone.Danger, "Đóng", technicalDetails: ex.ToString());
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();

    public sealed class ColumnMappingRow : INotifyPropertyChanged
    {
        private string _selectedTarget = "(Bỏ qua)";
        public int ColumnIndex { get; init; }
        public string CsvHeader { get; init; } = string.Empty;
        public string SampleValue { get; init; } = string.Empty;
        public IReadOnlyList<string> AvailableTargets { get; init; } = Array.Empty<string>();

        public string SelectedTarget
        {
            get => _selectedTarget;
            set
            {
                if (_selectedTarget != value)
                {
                    _selectedTarget = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTarget)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
