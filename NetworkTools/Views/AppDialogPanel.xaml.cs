using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NetworkTools;

public enum AppDialogTone
{
    Info,
    Question,
    Warning,
    Danger
}

public enum AppDialogChoice
{
    Cancel = 0,
    Primary = 1,
    Secondary = 2
}

public partial class AppDialogPanel : UserControl
{
    private readonly TaskCompletionSource<AppDialogChoice> _tcs = new();
    private bool _detailsExpanded;
    private bool _isClosing;
    private Action<AppDialogChoice>? _closeCallback;

    public AppDialogPanel()
    {
        InitializeComponent();
    }

    public Task<AppDialogChoice> ResultTask => _tcs.Task;

    public void Configure(
        string title,
        string message,
        AppDialogTone tone,
        string primaryText,
        string? secondaryText,
        string? cancelText,
        string? technicalDetails,
        Action<AppDialogChoice> closeCallback)
    {
        _closeCallback = closeCallback;
        txtTitle.Text = title;
        txtMessage.Text = message;

        btnPrimary.Content = primaryText;
        btnSecondary.Content = secondaryText ?? string.Empty;
        btnSecondary.Visibility = string.IsNullOrWhiteSpace(secondaryText) ? Visibility.Collapsed : Visibility.Visible;
        btnCancel.Content = cancelText ?? "Hủy";
        btnCancel.Visibility = cancelText is null ? Visibility.Collapsed : Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(technicalDetails))
        {
            pnlDetailsToggle.Visibility = Visibility.Visible;
            txtDetails.Text = technicalDetails;
        }
        else
        {
            pnlDetailsToggle.Visibility = Visibility.Collapsed;
        }

        ApplyTone(tone);
        Loaded += (_, _) =>
        {
            if (tone == AppDialogTone.Danger && btnCancel.Visibility == Visibility.Visible)
                btnCancel.Focus();
            else
                btnPrimary.Focus();
        };
    }

    private void ApplyTone(AppDialogTone tone)
    {
        Brush soft;
        Brush fg;
        string glyph;
        switch (tone)
        {
            case AppDialogTone.Danger:
                soft = TryFindResource("ThemeDangerSoftBrush") as Brush ?? Brushes.MistyRose;
                fg = TryFindResource("ThemeDangerBrush") as Brush ?? Brushes.Crimson;
                glyph = "\xE783";
                btnPrimary.Background = fg;
                btnPrimary.BorderBrush = fg;
                break;
            case AppDialogTone.Warning:
                soft = TryFindResource("ThemeWarningSoftBrush") as Brush ?? Brushes.BlanchedAlmond;
                fg = TryFindResource("ThemeWarningBrush") as Brush ?? Brushes.DarkOrange;
                glyph = "\xE7BA";
                break;
            case AppDialogTone.Question:
                soft = TryFindResource("ThemeAccentSoftBrush") as Brush ?? Brushes.AliceBlue;
                fg = TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue;
                glyph = "\xE897";
                break;
            default:
                soft = TryFindResource("ThemeAccentSoftBrush") as Brush ?? Brushes.AliceBlue;
                fg = TryFindResource("ThemeAccentBrush") as Brush ?? Brushes.DodgerBlue;
                glyph = "\xE946";
                break;
        }

        IconBadge.Background = soft;
        txtIconGlyph.Foreground = fg;
        txtIconGlyph.Text = glyph;
    }

    private void Complete(AppDialogChoice choice)
    {
        if (_isClosing) return;
        _isClosing = true;
        _closeCallback?.Invoke(choice);
        _tcs.TrySetResult(choice);
    }

    private void BtnPrimary_Click(object sender, RoutedEventArgs e) => Complete(AppDialogChoice.Primary);
    private void BtnSecondary_Click(object sender, RoutedEventArgs e) => Complete(AppDialogChoice.Secondary);
    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Complete(AppDialogChoice.Cancel);

    private void OverlayRoot_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, OverlayRoot) && btnCancel.Visibility == Visibility.Visible)
        {
            Complete(AppDialogChoice.Cancel);
        }
    }

    private void DialogCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void AppDialogPanel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && btnCancel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            Complete(AppDialogChoice.Cancel);
        }
    }

    private void BtnToggleDetails_Click(object sender, RoutedEventArgs e)
    {
        _detailsExpanded = !_detailsExpanded;
        pnlDetailsBody.Visibility = _detailsExpanded ? Visibility.Visible : Visibility.Collapsed;
        btnToggleDetails.Content = _detailsExpanded ? "Ẩn chi tiết kỹ thuật ▴" : "Xem chi tiết kỹ thuật ▾";
    }

    private void BtnCopyDetails_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(txtDetails.Text);
            ToastHost.Show("Đã sao chép lỗi", "Bạn có thể dán chi tiết lỗi để kiểm tra hoặc gửi hỗ trợ.", ToastKind.Success);
        }
        catch { }
    }
}

/// <summary>
/// Cổng gọi hộp thoại hiện đại dùng chung toàn ứng dụng, tự render bên trong GlobalModalHost
/// của MainWindow để đồng bộ backdrop #660F172A, Dark/Light Mode và không bị lệch animation.
/// </summary>
public static class AppDialog
{
    public static async Task<bool> ConfirmAsync(
        DependencyObject? source,
        string title,
        string message,
        string confirmText = "Xác nhận",
        string cancelText = "Hủy",
        AppDialogTone tone = AppDialogTone.Question)
    {
        AppDialogChoice result = await ShowInternalAsync(source, title, message, tone, confirmText, secondaryText: null, cancelText, technicalDetails: null);
        return result == AppDialogChoice.Primary;
    }

    public static Task<AppDialogChoice> ChoiceAsync(
        DependencyObject? source,
        string title,
        string message,
        string primaryText,
        string secondaryText,
        string cancelText = "Hủy",
        AppDialogTone tone = AppDialogTone.Question) =>
        ShowInternalAsync(source, title, message, tone, primaryText, secondaryText, cancelText, technicalDetails: null);

    public static Task ErrorAsync(
        DependencyObject? source,
        string title,
        string message,
        string? technicalDetails = null,
        string okText = "Đóng") =>
        ShowInternalAsync(source, title, message, AppDialogTone.Danger, okText, secondaryText: null, cancelText: null, technicalDetails);

    public static Task InfoAsync(
        DependencyObject? source,
        string title,
        string message,
        string okText = "Đóng") =>
        ShowInternalAsync(source, title, message, AppDialogTone.Info, okText, secondaryText: null, cancelText: null, technicalDetails: null);

    public static Task WarningAsync(
        DependencyObject? source,
        string title,
        string message,
        string okText = "Đã hiểu") =>
        ShowInternalAsync(source, title, message, AppDialogTone.Warning, okText, secondaryText: null, cancelText: null, technicalDetails: null);

    public static AppDialogChoice ShowBlocking(
        DependencyObject? source,
        string title,
        string message,
        AppDialogTone tone = AppDialogTone.Info,
        string primaryText = "Đóng",
        string? secondaryText = null,
        string? cancelText = null,
        string? technicalDetails = null)
    {
        Window? owner = source is not null ? Window.GetWindow(source) : Application.Current?.MainWindow;
        var panel = new AppDialogPanel();
        var hostWindow = new Window
        {
            Title = title,
            Owner = owner is not null && owner.IsVisible ? owner : null,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = owner is not null && owner.IsVisible
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Content = panel
        };
        panel.Configure(title, message, tone, primaryText, secondaryText, cancelText, technicalDetails,
            _ => hostWindow.Close());
        hostWindow.ShowDialog();
        return panel.ResultTask.IsCompleted ? panel.ResultTask.Result : AppDialogChoice.Cancel;
    }

    public static bool ConfirmBlocking(
        DependencyObject? source,
        string title,
        string message,
        string confirmText = "Xác nhận",
        string cancelText = "Hủy",
        AppDialogTone tone = AppDialogTone.Question) =>
        ShowBlocking(source, title, message, tone, confirmText, secondaryText: null, cancelText, technicalDetails: null)
        == AppDialogChoice.Primary;

    private static Task<AppDialogChoice> ShowInternalAsync(
        DependencyObject? source,
        string title,
        string message,
        AppDialogTone tone,
        string primaryText,
        string? secondaryText,
        string? cancelText,
        string? technicalDetails)
    {
        Window? sourceWindow = source is not null ? Window.GetWindow(source) : null;
        if (sourceWindow is MainWindow mainWindow)
        {
            var panel = new AppDialogPanel();
            panel.Configure(title, message, tone, primaryText, secondaryText, cancelText, technicalDetails,
                _ => mainWindow.HideHostedModal(panel, panel.DialogCard, () =>
                {
                    if (panel.Parent is Panel parent) parent.Children.Remove(panel);
                }));
            mainWindow.ShowHostedModal(panel, panel.DialogCard);
            return panel.ResultTask;
        }

        if (sourceWindow is null && Application.Current?.MainWindow is MainWindow fallbackMain && fallbackMain.IsVisible)
        {
            var panel = new AppDialogPanel();
            panel.Configure(title, message, tone, primaryText, secondaryText, cancelText, technicalDetails,
                _ => fallbackMain.HideHostedModal(panel, panel.DialogCard, () =>
                {
                    if (panel.Parent is Panel parent) parent.Children.Remove(panel);
                }));
            fallbackMain.ShowHostedModal(panel, panel.DialogCard);
            return panel.ResultTask;
        }

        // Fallback an toàn cho cửa sổ độc lập (SettingsWindow, TcpPortTesterWindow, ...).
        AppDialogChoice choice = ShowBlocking(source, title, message, tone, primaryText, secondaryText, cancelText, technicalDetails);
        return Task.FromResult(choice);
    }
}
