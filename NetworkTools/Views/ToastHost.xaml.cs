using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace NetworkTools;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Vùng hiển thị thông báo dạng Toast dùng chung:
/// - Thanh ngang đếm ngược ở đáy theo thời gian hiển thị; hết giờ tự đóng.
/// - Di chuột vào bất kỳ Toast nào sẽ tạm dừng bộ đếm của TẤT CẢ Toast đang bật.
/// - Hỗ trợ nhiều preset hoạt ảnh (mặc định: phóng to từ nhỏ lên ~107% rồi thu về 100%).
/// </summary>
public partial class ToastHost : UserControl
{
    public const string PresetOvershootPop = "OvershootPop";
    public const string PresetSmoothZoom = "SmoothZoom";
    public const string PresetSlideRight = "SlideRight";
    public const string PresetSlideUp = "SlideUp";
    public const string PresetFade = "Fade";

    private const int MaxVisibleToasts = 4;
    private static readonly List<ToastHost> ActiveHosts = new();
    private readonly List<ActiveToastEntry> _activeToasts = new();
    private bool _isAnyToastPaused;

    /// <summary>
    /// Preset hoạt ảnh đang dùng toàn ứng dụng (lưu trong AppSettings.ToastAnimationStyle).
    /// </summary>
    public static string DefaultAnimationStyle { get; set; } = PresetOvershootPop;

    /// <summary>
    /// Nếu true, ToastHost này là bản xem trước cục bộ (không đăng ký làm host mặc định toàn app).
    /// </summary>
    public bool IsPreviewHost { get; set; }

    public ToastHost()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!IsPreviewHost && !ActiveHosts.Contains(this))
            {
                ActiveHosts.Add(this);
            }
        };
        Unloaded += (_, _) =>
        {
            ActiveHosts.Remove(this);
            foreach (ActiveToastEntry entry in _activeToasts.ToList())
            {
                entry.CountdownClock.Controller?.Stop();
            }
            _activeToasts.Clear();
            _isAnyToastPaused = false;
        };
    }

    /// <summary>
    /// Hiển thị một Toast thông báo dùng chung toàn ứng dụng.
    /// </summary>
    public static void Show(
        string title,
        string message,
        ToastKind kind = ToastKind.Info,
        string? details = null,
        Action? onViewDetails = null,
        int durationSeconds = 5,
        string? animationStyleOverride = null,
        string? actionText = null,
        Action? onAction = null)
    {
        ToastHost? host = ActiveHosts.LastOrDefault();
        if (host is null)
        {
            return;
        }

        if (!host.Dispatcher.CheckAccess())
        {
            host.Dispatcher.BeginInvoke(new Action(() =>
                Show(title, message, kind, details, onViewDetails, durationSeconds, animationStyleOverride, actionText, onAction)));
            return;
        }

        host.AddToast(title, message, kind, details, onViewDetails, durationSeconds, animationStyleOverride, actionText, onAction);
    }

    /// <summary>
    /// Mở Windows Explorer tại thư mục chứa tệp và chọn sẵn tệp nếu còn tồn tại.
    /// </summary>
    public static void OpenContainingFolder(string filePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            if (System.IO.File.Exists(filePath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"")
                {
                    UseShellExecute = true
                });
                return;
            }

            string? directory = System.IO.Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory) && System.IO.Directory.Exists(directory))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory)
                {
                    UseShellExecute = true
                });
                return;
            }

            Show("Không tìm thấy thư mục", $"Đường dẫn không còn tồn tại:\n{filePath}", ToastKind.Warning);
        }
        catch (Exception ex)
        {
            Show("Không thể mở thư mục", ex.Message, ToastKind.Error);
        }
    }

    /// <summary>
    /// Hiển thị Toast trực tiếp trên instance này (dùng cho bản xem trước trong Cài đặt).
    /// </summary>
    public void ShowLocal(
        string title,
        string message,
        ToastKind kind = ToastKind.Info,
        string? details = null,
        Action? onViewDetails = null,
        int durationSeconds = 5,
        string? animationStyleOverride = null,
        string? actionText = null,
        Action? onAction = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() =>
                ShowLocal(title, message, kind, details, onViewDetails, durationSeconds, animationStyleOverride, actionText, onAction)));
            return;
        }

        AddToast(title, message, kind, details, onViewDetails, durationSeconds, animationStyleOverride, actionText, onAction);
    }

    private void PauseAllToasts()
    {
        if (_isAnyToastPaused) return;
        _isAnyToastPaused = true;
        foreach (ActiveToastEntry entry in _activeToasts)
        {
            if (!entry.IsClosed)
            {
                entry.CountdownClock.Controller?.Pause();
            }
        }
    }

    private void ResumeAllIfPointerLeft()
    {
        if (_activeToasts.Any(entry => !entry.IsClosed && entry.Card.IsMouseOver))
        {
            return;
        }

        _isAnyToastPaused = false;
        foreach (ActiveToastEntry entry in _activeToasts)
        {
            if (!entry.IsClosed)
            {
                entry.CountdownClock.Controller?.Resume();
            }
        }
    }

    private void AddToast(
        string title,
        string message,
        ToastKind kind,
        string? details,
        Action? onViewDetails,
        int durationSeconds,
        string? animationStyleOverride,
        string? actionText,
        Action? onAction)
    {
        while (_activeToasts.Count >= MaxVisibleToasts)
        {
            ForceRemoveEntry(_activeToasts[0]);
        }

        Color accentColor = kind switch
        {
            ToastKind.Success => Color.FromRgb(5, 150, 105),
            ToastKind.Warning => Color.FromRgb(217, 119, 6),
            ToastKind.Error => Color.FromRgb(225, 29, 72),
            _ => Color.FromRgb(37, 99, 235)
        };

        string style = NormalizeStyle(animationStyleOverride ?? DefaultAnimationStyle);

        var scaleTransform = new ScaleTransform(1, 1);
        var translateTransform = new TranslateTransform(0, 0);
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(scaleTransform);
        transformGroup.Children.Add(translateTransform);

        var card = new Border
        {
            Margin = new Thickness(20, 12, 20, 22),
            Padding = new Thickness(14, 12, 12, 12),
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            ClipToBounds = false,
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = transformGroup,
            Effect = new DropShadowEffect
            {
                Color = Color.FromRgb(15, 23, 42),
                BlurRadius = 16,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = 0.20
            }
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemePopupBgBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var accentBar = new Border
        {
            Background = new SolidColorBrush(accentColor),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Grid.SetColumn(accentBar, 0);
        rootGrid.Children.Add(accentBar);

        var contentStack = new StackPanel();
        Grid.SetColumn(contentStack, 2);

        // Header row: Title + vector Dismiss button
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimaryBrush");
        Grid.SetColumn(titleText, 0);
        headerGrid.Children.Add(titleText);

        var dismissButton = CreateDismissVectorButton();
        Grid.SetColumn(dismissButton, 1);
        headerGrid.Children.Add(dismissButton);
        contentStack.Children.Add(headerGrid);

        // Body message
        var messageText = new TextBlock
        {
            Text = message,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 8, 0)
        };
        messageText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondaryBrush");
        contentStack.Children.Add(messageText);

        // Progress bar at bottom of toast (colored horizontal bar shrinking over durationSeconds)
        var progressScale = new ScaleTransform(1, 1);
        var progressBar = new Border
        {
            Height = 3,
            Margin = new Thickness(0, 10, 0, -4),
            CornerRadius = new CornerRadius(1.5),
            Background = new SolidColorBrush(accentColor),
            Opacity = 0.82,
            RenderTransformOrigin = new Point(0, 0.5),
            RenderTransform = progressScale
        };

        int safeDuration = Math.Max(1, durationSeconds);
        var progressAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(safeDuration));
        AnimationClock countdownClock = progressAnim.CreateClock();

        var entry = new ActiveToastEntry
        {
            Card = card,
            Scale = scaleTransform,
            Translate = translateTransform,
            CountdownClock = countdownClock,
            AnimationStyle = style
        };

        void CloseEntry() => CloseToastEntry(entry);

        // Optional action button (e.g. "Mở thư mục") + "Xem chi tiết" text button
        bool hasAction = !string.IsNullOrWhiteSpace(actionText) && onAction is not null;
        bool hasDetails = onViewDetails is not null || !string.IsNullOrWhiteSpace(details);
        if (hasAction || hasDetails)
        {
            var actionsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left
            };

            if (hasAction)
            {
                var actionButton = CreateDetailsTextButton(accentColor, actionText!, isPrimary: true);
                actionButton.Margin = new Thickness(0, 0, hasDetails ? 8 : 0, 0);
                actionButton.Click += (_, _) =>
                {
                    CloseEntry();
                    onAction!();
                };
                actionsPanel.Children.Add(actionButton);
            }

            if (hasDetails)
            {
                var detailsButton = CreateDetailsTextButton(accentColor, "Xem chi tiết", isPrimary: false);
                detailsButton.Click += (_, _) =>
                {
                    CloseEntry();
                    if (onViewDetails is not null)
                    {
                        onViewDetails();
                    }
                    else if (!string.IsNullOrWhiteSpace(details))
                    {
                        AppDialog.ShowBlocking(Application.Current?.MainWindow, title, details, AppDialogTone.Info, "Đóng");
                    }
                };
                actionsPanel.Children.Add(detailsButton);
            }

            contentStack.Children.Add(actionsPanel);
        }

        rootGrid.Children.Add(contentStack);

        var outerStack = new StackPanel();
        outerStack.Children.Add(rootGrid);
        outerStack.Children.Add(progressBar);
        card.Child = outerStack;

        _activeToasts.Add(entry);
        ToastContainer.Children.Add(card);

        countdownClock.Completed += (_, _) => CloseEntry();
        dismissButton.Click += (_, _) => CloseEntry();

        card.MouseEnter += (_, _) => PauseAllToasts();
        card.MouseLeave += (_, _) => ResumeAllIfPointerLeft();

        PlayEntranceAnimation(entry);
        progressScale.ApplyAnimationClock(ScaleTransform.ScaleXProperty, countdownClock);

        // Nếu người dùng đang rê chuột lên một toast khác lúc toast mới bật lên thì dừng luôn toast mới.
        if (_isAnyToastPaused || _activeToasts.Any(t => !t.IsClosed && t.Card.IsMouseOver))
        {
            _isAnyToastPaused = true;
            countdownClock.Controller?.Pause();
        }
    }

    private void CloseToastEntry(ActiveToastEntry entry)
    {
        if (entry.IsClosed)
        {
            return;
        }

        entry.IsClosed = true;
        entry.CountdownClock.Controller?.Stop();
        _activeToasts.Remove(entry);
        PlayExitAnimation(entry);
        ResumeAllIfPointerLeft();
    }

    private void ForceRemoveEntry(ActiveToastEntry entry)
    {
        entry.IsClosed = true;
        entry.CountdownClock.Controller?.Stop();
        _activeToasts.Remove(entry);
        ToastContainer.Children.Remove(entry.Card);
    }

    private static string NormalizeStyle(string? style) => style?.Trim() switch
    {
        PresetSmoothZoom => PresetSmoothZoom,
        PresetSlideRight => PresetSlideRight,
        PresetSlideUp => PresetSlideUp,
        PresetFade => PresetFade,
        _ => PresetOvershootPop
    };

    private static void PlayEntranceAnimation(ActiveToastEntry entry)
    {
        if (!MotionHelper.IsAnimationEnabled)
        {
            entry.Card.Opacity = 1;
            entry.Scale.ScaleX = 1;
            entry.Scale.ScaleY = 1;
            entry.Translate.X = 0;
            entry.Translate.Y = 0;
            return;
        }

        switch (entry.AnimationStyle)
        {
            case PresetOvershootPop:
            {
                // Từ nhỏ -> vượt ~7% (1.07) -> thu lại kích thước chuẩn (1.0)
                var scaleAnim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(320) };
                scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.76, KeyTime.FromPercent(0.0)));
                scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.07, KeyTime.FromPercent(0.68),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0),
                    new CubicEase { EasingMode = EasingMode.EaseInOut }));

                entry.Card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = MotionHelper.EaseOut() });
                entry.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                entry.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim.Clone());
                break;
            }
            case PresetSmoothZoom:
            {
                var dur = TimeSpan.FromMilliseconds(210);
                entry.Card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, dur) { EasingFunction = MotionHelper.EaseOut() });
                entry.Scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.88, 1.0, dur) { EasingFunction = MotionHelper.EaseOut() });
                entry.Scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.88, 1.0, dur) { EasingFunction = MotionHelper.EaseOut() });
                break;
            }
            case PresetSlideRight:
            {
                entry.Card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = MotionHelper.EaseOut() });
                entry.Translate.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = MotionHelper.EaseOut() });
                break;
            }
            case PresetSlideUp:
            {
                entry.Card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = MotionHelper.EaseOut() });
                entry.Translate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = MotionHelper.EaseOut() });
                break;
            }
            case PresetFade:
            default:
            {
                entry.Card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = MotionHelper.EaseOut() });
                break;
            }
        }
    }

    private void PlayExitAnimation(ActiveToastEntry entry)
    {
        if (!MotionHelper.IsAnimationEnabled)
        {
            ToastContainer.Children.Remove(entry.Card);
            return;
        }

        var dur = TimeSpan.FromMilliseconds(150);
        var ease = MotionHelper.EaseIn();
        var fadeOut = new DoubleAnimation(entry.Card.Opacity, 0, dur) { EasingFunction = ease };
        fadeOut.Completed += (_, _) => ToastContainer.Children.Remove(entry.Card);
        entry.Card.BeginAnimation(OpacityProperty, fadeOut);

        switch (entry.AnimationStyle)
        {
            case PresetOvershootPop:
            case PresetSmoothZoom:
                entry.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, dur) { EasingFunction = ease });
                entry.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, dur) { EasingFunction = ease });
                break;
            case PresetSlideRight:
                entry.Translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(22, dur) { EasingFunction = ease });
                break;
            case PresetSlideUp:
                entry.Translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, dur) { EasingFunction = ease });
                break;
        }
    }

    private static Button CreateDismissVectorButton()
    {
        var closeIcon = new Path
        {
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform,
            Data = Geometry.Parse("M 1,1 L 9,9 M 9,1 L 1,9"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        closeIcon.SetResourceReference(Shape.StrokeProperty, "ThemeTextMutedBrush");

        var chromeTemplate = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "DismissChrome";
        borderFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetValue(Border.WidthProperty, 24.0);
        borderFactory.SetValue(Border.HeightProperty, 24.0);

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        chromeTemplate.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        Brush hoverBrush = Application.Current?.TryFindResource("ThemeGridRowHoverBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(40, 148, 163, 184));
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBrush, "DismissChrome"));
        chromeTemplate.Triggers.Add(hoverTrigger);

        return new Button
        {
            Content = closeIcon,
            Template = chromeTemplate,
            Cursor = Cursors.Hand,
            ToolTip = "Bỏ qua",
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, -2, -2, 0)
        };
    }

    private static Button CreateDetailsTextButton(Color accentColor, string label, bool isPrimary)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "DetailsChrome";
        borderFactory.SetValue(Border.BackgroundProperty, isPrimary
            ? new SolidColorBrush(Color.FromArgb(26, accentColor.R, accentColor.G, accentColor.B))
            : Brushes.Transparent);
        borderFactory.SetValue(Border.BorderBrushProperty, isPrimary
            ? new SolidColorBrush(Color.FromArgb(110, accentColor.R, accentColor.G, accentColor.B))
            : Brushes.Transparent);
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(isPrimary ? 1 : 0));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(isPrimary ? 9 : 6, 3, isPrimary ? 9 : 6, 3));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(
            Border.BackgroundProperty,
            new SolidColorBrush(Color.FromArgb((byte)(isPrimary ? 46 : 24), accentColor.R, accentColor.G, accentColor.B)),
            "DetailsChrome"));
        template.Triggers.Add(hoverTrigger);

        return new Button
        {
            Content = label,
            Template = template,
            Foreground = new SolidColorBrush(accentColor),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Cursor = Cursors.Hand
        };
    }

    private sealed class ActiveToastEntry
    {
        public Border Card { get; init; } = null!;
        public ScaleTransform Scale { get; init; } = null!;
        public TranslateTransform Translate { get; init; } = null!;
        public AnimationClock CountdownClock { get; init; } = null!;
        public string AnimationStyle { get; init; } = PresetOvershootPop;
        public bool IsClosed { get; set; }
    }
}
