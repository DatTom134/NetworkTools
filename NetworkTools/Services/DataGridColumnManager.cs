using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using NetworkTools.Models;
using NetworkTools.Services;

namespace NetworkTools;

/// <summary>
/// Helper dùng chung để ẩn/hiện cột DataGrid, lưu cấu hình theo người dùng trong AppSettings
/// và gắn menu chuột phải lên tiêu đề cột.
/// </summary>
public static class DataGridColumnManager
{
    public static string GetColumnKey(DataGridColumn column)
        => column.Header?.ToString()?.Trim() ?? string.Empty;

    public static void ApplySavedVisibility(
        DataGrid grid,
        string gridKey,
        IReadOnlySet<string>? lockedHeaders = null)
    {
        AppSettings settings = AppSettingsService.Load();
        if (!settings.HiddenGridColumns.TryGetValue(gridKey, out List<string>? hiddenList) || hiddenList.Count == 0)
        {
            return;
        }

        var hiddenSet = new HashSet<string>(hiddenList, StringComparer.OrdinalIgnoreCase);
        foreach (DataGridColumn col in grid.Columns)
        {
            string key = GetColumnKey(col);
            if (key.Length == 0 || (lockedHeaders?.Contains(key) ?? false))
            {
                col.Visibility = Visibility.Visible;
                continue;
            }

            col.Visibility = hiddenSet.Contains(key) ? Visibility.Collapsed : Visibility.Visible;
        }

        // Luôn bảo đảm còn ít nhất 1 cột hiển thị
        if (grid.Columns.Count > 0 && grid.Columns.All(c => c.Visibility != Visibility.Visible))
        {
            grid.Columns[0].Visibility = Visibility.Visible;
        }
    }

    public static void SaveVisibility(DataGrid grid, string gridKey)
    {
        try
        {
            AppSettings settings = AppSettingsService.Load();
            List<string> hidden = grid.Columns
                .Where(c => c.Visibility != Visibility.Visible)
                .Select(GetColumnKey)
                .Where(k => k.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (hidden.Count == 0)
            {
                settings.HiddenGridColumns.Remove(gridKey);
            }
            else
            {
                settings.HiddenGridColumns[gridKey] = hidden;
            }

            AppSettingsService.Save(settings);
        }
        catch
        {
            // Bỏ qua lỗi ghi settings phụ để không gián đoạn thao tác UI.
        }
    }

    public static HashSet<string> GetVisibleHeaders(DataGrid grid) =>
        grid.Columns
            .Where(c => c.Visibility == Visibility.Visible)
            .Select(GetColumnKey)
            .Where(k => k.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static void ShowAllColumns(
        DataGrid grid,
        string gridKey,
        StackPanel? listHost = null,
        TextBlock? summaryText = null,
        IReadOnlySet<string>? lockedHeaders = null)
    {
        foreach (DataGridColumn col in grid.Columns)
        {
            col.Visibility = Visibility.Visible;
        }

        SaveVisibility(grid, gridKey);
        if (listHost is not null)
        {
            PopulatePopupList(grid, gridKey, listHost, summaryText, lockedHeaders);
        }
    }

    public static void PopulatePopupList(
        DataGrid grid,
        string gridKey,
        StackPanel listHost,
        TextBlock? summaryText = null,
        IReadOnlySet<string>? lockedHeaders = null)
    {
        listHost.Children.Clear();
        UpdateSummary(grid, summaryText);

        foreach (DataGridColumn column in grid.Columns)
        {
            string key = GetColumnKey(column);
            if (key.Length == 0)
            {
                continue;
            }

            bool isLocked = lockedHeaders?.Contains(key) ?? false;
            var checkBox = new CheckBox
            {
                Content = isLocked ? $"{key} (Cố định)" : key,
                IsChecked = column.Visibility == Visibility.Visible,
                IsEnabled = !isLocked,
                Margin = new Thickness(0, 0, 0, 6),
                FontSize = 12.5,
                Cursor = isLocked ? Cursors.Arrow : Cursors.Hand
            };
            checkBox.SetResourceReference(Control.ForegroundProperty, isLocked ? "ThemeTextMutedBrush" : "ThemeTextPrimaryBrush");

            checkBox.Checked += (_, _) =>
            {
                column.Visibility = Visibility.Visible;
                SaveVisibility(grid, gridKey);
                UpdateSummary(grid, summaryText);
            };

            checkBox.Unchecked += (_, _) =>
            {
                int visibleCount = grid.Columns.Count(c => c.Visibility == Visibility.Visible);
                if (visibleCount <= 1)
                {
                    checkBox.IsChecked = true;
                    ToastHost.Show("Giữ tối thiểu 1 cột", "Bảng cần hiển thị ít nhất một cột dữ liệu.", ToastKind.Warning, durationSeconds: 3);
                    return;
                }

                column.Visibility = Visibility.Collapsed;
                SaveVisibility(grid, gridKey);
                UpdateSummary(grid, summaryText);
            };

            listHost.Children.Add(checkBox);
        }
    }

    public static void AttachHeaderContextMenu(
        DataGrid grid,
        string gridKey,
        Action openManagerAction,
        IReadOnlySet<string>? lockedHeaders = null)
    {
        grid.PreviewMouseRightButtonUp += (_, e) =>
        {
            DataGridColumnHeader? header = FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject);
            if (header?.Column is null)
            {
                return;
            }

            DataGridColumn targetColumn = header.Column;
            string key = GetColumnKey(targetColumn);
            bool isLocked = lockedHeaders?.Contains(key) ?? false;
            int visibleCount = grid.Columns.Count(c => c.Visibility == Visibility.Visible);

            var menu = new ContextMenu();

            var hideItem = new MenuItem
            {
                Header = string.IsNullOrEmpty(key) ? "Ẩn cột này" : $"Ẩn cột \"{key}\"",
                IsEnabled = !isLocked && visibleCount > 1
            };
            hideItem.Click += (_, _) =>
            {
                targetColumn.Visibility = Visibility.Collapsed;
                SaveVisibility(grid, gridKey);
                ToastHost.Show(
                    "Đã ẩn cột",
                    $"Cột \"{key}\" đã được ẩn. Bấm \"Cột ▾\" để hiển thị lại.",
                    ToastKind.Info,
                    durationSeconds: 3);
            };
            menu.Items.Add(hideItem);

            menu.Items.Add(new Separator());

            var manageItem = new MenuItem { Header = "Quản lý cột hiển thị..." };
            manageItem.Click += (_, _) => openManagerAction();
            menu.Items.Add(manageItem);

            var showAllItem = new MenuItem
            {
                Header = "Hiện tất cả cột",
                IsEnabled = grid.Columns.Any(c => c.Visibility != Visibility.Visible)
            };
            showAllItem.Click += (_, _) => ShowAllColumns(grid, gridKey, lockedHeaders: lockedHeaders);
            menu.Items.Add(showAllItem);

            header.ContextMenu = menu;
            menu.PlacementTarget = header;
            menu.IsOpen = true;
            e.Handled = true;
        };
    }

    private static void UpdateSummary(DataGrid grid, TextBlock? summaryText)
    {
        if (summaryText is null)
        {
            return;
        }

        int total = grid.Columns.Count;
        int visible = grid.Columns.Count(c => c.Visibility == Visibility.Visible);
        summaryText.Text = $"Đang hiện {visible}/{total} cột";
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
