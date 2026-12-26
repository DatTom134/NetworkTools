using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace NetworkTools;

/// <summary>
/// Thanh tiêu đề tùy chỉnh dùng chung cho toàn bộ cửa sổ mở riêng,
/// đồng bộ phong cách với CustomCaptionBar của MainWindow (logo, nút cửa sổ, Win 11 Snap Layouts).
/// </summary>
public partial class AppCaptionBar : UserControl
{
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(
        nameof(Subtitle), typeof(string), typeof(AppCaptionBar),
        new PropertyMetadata(string.Empty, OnSubtitleChanged));

    public static readonly DependencyProperty ShowMinimizeProperty = DependencyProperty.Register(
        nameof(ShowMinimize), typeof(bool), typeof(AppCaptionBar),
        new PropertyMetadata(true, OnButtonVisibilityChanged));

    public static readonly DependencyProperty ShowMaximizeProperty = DependencyProperty.Register(
        nameof(ShowMaximize), typeof(bool), typeof(AppCaptionBar),
        new PropertyMetadata(true, OnButtonVisibilityChanged));

    private Window? _hostWindow;
    private bool _isAttached;

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public bool ShowMinimize
    {
        get => (bool)GetValue(ShowMinimizeProperty);
        set => SetValue(ShowMinimizeProperty, value);
    }

    public bool ShowMaximize
    {
        get => (bool)GetValue(ShowMaximizeProperty);
        set => SetValue(ShowMaximizeProperty, value);
    }

    public AppCaptionBar()
    {
        InitializeComponent();
    }

    private static void OnSubtitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppCaptionBar bar)
        {
            bar.ApplySubtitle();
        }
    }

    private static void OnButtonVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppCaptionBar bar)
        {
            bar.ApplyButtonVisibility();
        }
    }

    private void AppCaptionBar_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isAttached)
        {
            return;
        }

        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is null)
        {
            return;
        }

        _isAttached = true;
        ApplySubtitle();
        ApplyButtonVisibility();

        if (!_hostWindow.AllowsTransparency)
        {
            AttachWindowChrome(_hostWindow);
        }

        _hostWindow.StateChanged += (_, _) => SyncMaximizeGlyph();
        SyncMaximizeGlyph();
    }

    private void AttachWindowChrome(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource source)
        {
            source.AddHook(CaptionWndProc);
        }
        else
        {
            window.SourceInitialized += (_, _) =>
            {
                if (PresentationSource.FromVisual(window) is HwndSource src)
                {
                    src.AddHook(CaptionWndProc);
                }
            };
        }

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 38,
            ResizeBorderThickness = window.ResizeMode == ResizeMode.NoResize ? new Thickness(0) : new Thickness(6),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(1),
            UseAeroCaptionButtons = false
        });
    }

    private void ApplySubtitle()
    {
        string raw = Subtitle;
        if (string.IsNullOrWhiteSpace(raw) && _hostWindow is not null)
        {
            raw = _hostWindow.Title ?? string.Empty;
        }

        raw = raw.Trim();
        if (raw.StartsWith("NetworkTools |", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw["NetworkTools |".Length..].Trim();
        }
        else if (raw.StartsWith("NetworkTools -", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw["NetworkTools -".Length..].Trim();
        }
        else if (string.Equals(raw, "NetworkTools", StringComparison.OrdinalIgnoreCase))
        {
            raw = string.Empty;
        }

        txtSubtitle.Text = string.IsNullOrWhiteSpace(raw) ? string.Empty : $" · {raw}";
    }

    private void ApplyButtonVisibility()
    {
        bool canMinimize = ShowMinimize && (_hostWindow?.ResizeMode != ResizeMode.NoResize);
        bool canMaximize = ShowMaximize && (_hostWindow?.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip);
        btnMinimize.Visibility = canMinimize ? Visibility.Visible : Visibility.Collapsed;
        btnMaxRestore.Visibility = canMaximize ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncMaximizeGlyph()
    {
        if (_hostWindow is null)
        {
            return;
        }

        bool isMaximized = _hostWindow.WindowState == WindowState.Maximized;
        MaxRestoreGlyph.Data = Geometry.Parse(isMaximized
            ? "M 2,0 L 9,0 L 9,7 M 0,2 L 7,2 L 7,9 L 0,9 Z"
            : "M 0,0 L 9,0 L 9,9 L 0,9 Z");
        btnMaxRestore.ToolTip = isMaximized ? "Thu gọn" : "Phóng to";
    }

    private void CaptionChrome_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_hostWindow is null || !_hostWindow.AllowsTransparency)
        {
            return;
        }

        if (e.ClickCount == 2 && _hostWindow.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip)
        {
            BtnMaxRestore_Click(sender, e);
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { _hostWindow.DragMove(); } catch { }
        }
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e)
    {
        if (_hostWindow is not null)
        {
            SystemCommands.MinimizeWindow(_hostWindow);
        }
    }

    private void BtnMaxRestore_Click(object sender, RoutedEventArgs e)
    {
        if (_hostWindow is null)
        {
            return;
        }

        if (_hostWindow.WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(_hostWindow);
        else
            SystemCommands.MaximizeWindow(_hostWindow);
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        if (_hostWindow is not null)
        {
            SystemCommands.CloseWindow(_hostWindow);
        }
    }

    private IntPtr CaptionWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x0084;
        const int WM_NCLBUTTONDOWN = 0x00A1;
        const int WM_NCLBUTTONUP = 0x00A2;
        const int WM_NCMOUSELEAVE = 0x02A2;
        const int HTMAXBUTTON = 9;

        if (_hostWindow is null || btnMaxRestore.Visibility != Visibility.Visible)
        {
            return IntPtr.Zero;
        }

        if (msg == WM_NCHITTEST && btnMaxRestore.IsVisible)
        {
            long lp = lParam.ToInt64();
            int screenX = unchecked((short)(lp & 0xFFFF));
            int screenY = unchecked((short)((lp >> 16) & 0xFFFF));
            try
            {
                Point pt = btnMaxRestore.PointFromScreen(new Point(screenX, screenY));
                if (new Rect(0, 0, btnMaxRestore.ActualWidth, btnMaxRestore.ActualHeight).Contains(pt))
                {
                    btnMaxRestore.Tag = "Win11Hover";
                    handled = true;
                    return new IntPtr(HTMAXBUTTON);
                }
            }
            catch
            {
                // Visual may not be connected yet.
            }

            if (btnMaxRestore.Tag as string == "Win11Hover")
            {
                btnMaxRestore.Tag = null;
            }
        }
        else if (msg == WM_NCMOUSELEAVE)
        {
            btnMaxRestore.Tag = null;
        }
        else if (msg == WM_NCLBUTTONDOWN && wParam.ToInt32() == HTMAXBUTTON)
        {
            handled = true;
            return IntPtr.Zero;
        }
        else if (msg == WM_NCLBUTTONUP && wParam.ToInt32() == HTMAXBUTTON)
        {
            handled = true;
            BtnMaxRestore_Click(this, new RoutedEventArgs());
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }
}
