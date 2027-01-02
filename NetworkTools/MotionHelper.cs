using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetworkTools;

/// <summary>
/// Centralized animation tokens, reusable transitions, and attached behaviors
/// (SmoothScroll, FadeOnTextChange) for NetworkTools. Respects Windows client-area animation setting.
/// </summary>
public static class MotionHelper
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(110);
    public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(280);

    public static IEasingFunction EaseOut() => new CubicEase { EasingMode = EasingMode.EaseOut };
    public static IEasingFunction EaseIn() => new CubicEase { EasingMode = EasingMode.EaseIn };
    public static IEasingFunction EaseInOut() => new CubicEase { EasingMode = EasingMode.EaseInOut };

    /// <summary>
    /// Cho phép bật/tắt hoạt ảnh chủ động trong ứng dụng. Mặc định bật (true) để các hoạt ảnh
    /// hoạt động ổn định kể cả khi Windows tắt hiệu ứng ClientAreaAnimation.
    /// </summary>
    public static bool AnimationsEnabled { get; set; } = true;

    public static bool IsAnimationEnabled => AnimationsEnabled;

    private static readonly ConditionalWeakTable<TextBlock, object?> HookedTextBlocks = new();
    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> SmoothScrollStates = new();
    private static readonly ConditionalWeakTable<FrameworkElement, SpinState> SpinStates = new();
    private static readonly ConditionalWeakTable<TextBlock, TweenState> TweenStates = new();

    #region Attached Property: FadeOnTextChange

    public static readonly DependencyProperty FadeOnTextChangeProperty =
        DependencyProperty.RegisterAttached(
            "FadeOnTextChange",
            typeof(bool),
            typeof(MotionHelper),
            new PropertyMetadata(false, OnFadeOnTextChangeChanged));

    public static void SetFadeOnTextChange(DependencyObject obj, bool value) =>
        obj.SetValue(FadeOnTextChangeProperty, value);

    public static bool GetFadeOnTextChange(DependencyObject obj) =>
        (bool)obj.GetValue(FadeOnTextChangeProperty);

    private static void OnFadeOnTextChangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        DependencyPropertyDescriptor? desc = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        if (desc is null) return;

        if ((bool)e.NewValue)
        {
            if (HookedTextBlocks.TryGetValue(tb, out _)) return;
            HookedTextBlocks.Add(tb, null);
            EventHandler handler = (_, _) => PlayTextFade(tb);
            desc.AddValueChanged(tb, handler);
            tb.Unloaded += (_, _) =>
            {
                desc.RemoveValueChanged(tb, handler);
                HookedTextBlocks.Remove(tb);
            };
        }
    }

    private static void PlayTextFade(TextBlock tb)
    {
        if (!IsAnimationEnabled || !tb.IsLoaded) return;
        var tt = EnsureTranslateTransform(tb);
        tt.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(3, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        tb.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
    }

    #endregion

    #region Attached Property: SmoothScroll

    public static readonly DependencyProperty SmoothScrollProperty =
        DependencyProperty.RegisterAttached(
            "SmoothScroll",
            typeof(bool),
            typeof(MotionHelper),
            new PropertyMetadata(false, OnSmoothScrollChanged));

    public static void SetSmoothScroll(DependencyObject obj, bool value) =>
        obj.SetValue(SmoothScrollProperty, value);

    public static bool GetSmoothScroll(DependencyObject obj) =>
        (bool)obj.GetValue(SmoothScrollProperty);

    private static void OnSmoothScrollChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        if ((bool)e.NewValue)
        {
            sv.PreviewMouseWheel -= ScrollViewer_PreviewMouseWheel;
            sv.PreviewMouseWheel += ScrollViewer_PreviewMouseWheel;
            sv.ScrollChanged -= ScrollViewer_ScrollChangedSync;
            sv.ScrollChanged += ScrollViewer_ScrollChangedSync;
        }
        else
        {
            sv.PreviewMouseWheel -= ScrollViewer_PreviewMouseWheel;
            sv.ScrollChanged -= ScrollViewer_ScrollChangedSync;
            SmoothScrollStates.Remove(sv);
        }
    }

    private static void ScrollViewer_ScrollChangedSync(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (!SmoothScrollStates.TryGetValue(sv, out SmoothScrollState? state)) return;
        if (!state.IsAnimating && Math.Abs(e.VerticalChange) > 0.5)
        {
            state.TargetOffset = sv.VerticalOffset;
        }
    }

    private static void ScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (!IsAnimationEnabled || sv.CanContentScroll) return;
        if (sv.ScrollableHeight <= 0) return;

        // Ignore wheel completely if pointer is inside any open Popup / ComboBox dropdown
        // (Popup has a separate visual tree, so VisualTreeHelper.GetParent stops at PopupRoot).
        if (e.OriginalSource is DependencyObject src)
        {
            if (IsInsidePopup(src))
            {
                return;
            }
            if (FindInnerScrollableAncestor(src, sv, e.Delta) is not null)
            {
                return;
            }
        }

        e.Handled = true;
        SmoothScrollState state = SmoothScrollStates.GetValue(sv, s => new SmoothScrollState { TargetOffset = s.VerticalOffset });

        double step = -e.Delta * 0.85;
        double baseOffset = state.IsAnimating ? state.TargetOffset : sv.VerticalOffset;
        double target = Math.Clamp(baseOffset + step, 0, sv.ScrollableHeight);
        state.TargetOffset = target;
        state.StartOffset = sv.VerticalOffset;
        state.StartTime = Environment.TickCount64;
        state.DurationMs = 190;

        if (!state.IsAnimating)
        {
            state.IsAnimating = true;
            EventHandler? tick = null;
            tick = (_, _) =>
            {
                double elapsed = Environment.TickCount64 - state.StartTime;
                double t = Math.Clamp(elapsed / state.DurationMs, 0, 1);
                double eased = 1 - Math.Pow(1 - t, 3);
                double next = state.StartOffset + (state.TargetOffset - state.StartOffset) * eased;
                sv.ScrollToVerticalOffset(next);
                if (t >= 1)
                {
                    sv.ScrollToVerticalOffset(state.TargetOffset);
                    state.IsAnimating = false;
                    CompositionTarget.Rendering -= tick;
                }
            };
            CompositionTarget.Rendering += tick;
        }
    }

    private static bool IsInsidePopup(DependencyObject source)
    {
        DependencyObject? cur = source;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.Primitives.Popup)
            {
                return true;
            }
            if (cur is FrameworkElement fe && fe.GetType().Name == "PopupRoot")
            {
                return true;
            }
            DependencyObject? parent = (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D)
                ? VisualTreeHelper.GetParent(cur)
                : null;
            if (parent is null)
            {
                parent = LogicalTreeHelper.GetParent(cur);
            }
            cur = parent;
        }
        return false;
    }

    private static ScrollViewer? FindInnerScrollableAncestor(DependencyObject source, ScrollViewer outer, int delta)
    {
        DependencyObject? cur = source;
        while (cur is not null && !ReferenceEquals(cur, outer))
        {
            if (cur is ScrollViewer inner && inner.ScrollableHeight > 0)
            {
                bool scrollingDown = delta < 0;
                if ((scrollingDown && inner.VerticalOffset < inner.ScrollableHeight - 0.5) ||
                    (!scrollingDown && inner.VerticalOffset > 0.5))
                {
                    return inner;
                }
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private sealed class SmoothScrollState
    {
        public double StartOffset { get; set; }
        public double TargetOffset { get; set; }
        public long StartTime { get; set; }
        public double DurationMs { get; set; }
        public bool IsAnimating { get; set; }
    }

    #endregion

    #region Transform & Entrance / Exit Helpers

    public static TranslateTransform EnsureTranslateTransform(UIElement element)
    {
        if (element.RenderTransform is TranslateTransform tt && !tt.IsFrozen) return tt;
        if (element.RenderTransform is TransformGroup tg && !tg.IsFrozen)
        {
            foreach (Transform t in tg.Children)
            {
                if (t is TranslateTransform existing && !existing.IsFrozen) return existing;
            }
            var added = new TranslateTransform();
            tg.Children.Add(added);
            return added;
        }
        var created = new TranslateTransform();
        element.RenderTransform = created;
        return created;
    }

    public static (ScaleTransform Scale, TranslateTransform Translate) EnsureScaleAndTranslate(
        FrameworkElement element,
        Point? origin = null)
    {
        if (origin.HasValue) element.RenderTransformOrigin = origin.Value;
        if (element.RenderTransform is TransformGroup tg && !tg.IsFrozen)
        {
            ScaleTransform? st = null;
            TranslateTransform? tt = null;
            foreach (Transform t in tg.Children)
            {
                if (t is ScaleTransform s && !s.IsFrozen) st = s;
                else if (t is TranslateTransform tr && !tr.IsFrozen) tt = tr;
            }
            if (st is null) { st = new ScaleTransform(1, 1); tg.Children.Insert(0, st); }
            if (tt is null) { tt = new TranslateTransform(); tg.Children.Add(tt); }
            return (st, tt);
        }
        var group = new TransformGroup();
        var scale = new ScaleTransform(1, 1);
        var translate = new TranslateTransform();
        group.Children.Add(scale);
        group.Children.Add(translate);
        element.RenderTransform = group;
        return (scale, translate);
    }

    public static RotateTransform EnsureRotateTransform(FrameworkElement element, Point? origin = null)
    {
        element.RenderTransformOrigin = origin ?? new Point(0.5, 0.5);
        if (element.RenderTransform is RotateTransform rt && !rt.IsFrozen) return rt;
        var created = new RotateTransform();
        element.RenderTransform = created;
        return created;
    }

    /// <summary>
    /// Chuyển cảnh kiểu macOS Crisp: nhanh (130–150ms), không nháy nền (Opacity 0.82 -> 1.0),
    /// dịch chuyển trục dọc cực tinh tế (4px -> 0) và tự thay thế mượt nếu bấm nhanh liên tiếp.
    /// </summary>
    public static void EnterPage(UIElement element)
    {
        if (!IsAnimationEnabled)
        {
            element.Opacity = 1;
            if (element.RenderTransform is TranslateTransform t && !t.IsFrozen) { t.X = 0; t.Y = 0; }
            return;
        }

        var tt = EnsureTranslateTransform(element);
        tt.BeginAnimation(TranslateTransform.XProperty, null);
        tt.X = 0;
        tt.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(4, 0, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.82, 1.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
    }

    public static void SlideFadeIn(UIElement element, double offsetX = 0, double offsetY = 8, double fromOpacity = 0, TimeSpan? duration = null)
    {
        if (!IsAnimationEnabled)
        {
            element.Opacity = 1;
            if (element.RenderTransform is TranslateTransform t && !t.IsFrozen) { t.X = 0; t.Y = 0; }
            return;
        }
        TimeSpan dur = duration ?? Normal;
        var tt = EnsureTranslateTransform(element);
        element.Opacity = fromOpacity;
        if (Math.Abs(offsetX) > 0.01)
        {
            tt.X = offsetX;
            tt.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(offsetX, 0, dur) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
        }
        if (Math.Abs(offsetY) > 0.01)
        {
            tt.Y = offsetY;
            tt.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(offsetY, 0, dur) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
        }
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(fromOpacity, 1, dur) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
    }

    public static void Fade(UIElement element, double toOpacity, TimeSpan? duration = null, Action? onCompleted = null)
    {
        if (!IsAnimationEnabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = toOpacity;
            onCompleted?.Invoke();
            return;
        }
        var anim = new DoubleAnimation(toOpacity, duration ?? Fast) { EasingFunction = EaseOut() };
        if (onCompleted is not null) anim.Completed += (_, _) => onCompleted();
        element.BeginAnimation(UIElement.OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void OpenModal(UIElement overlay, FrameworkElement card)
    {
        overlay.Visibility = Visibility.Visible;
        if (!IsAnimationEnabled)
        {
            overlay.Opacity = 1;
            card.Opacity = 1;
            return;
        }
        var (scale, translate) = EnsureScaleAndTranslate(card, new Point(0.5, 0.5));
        overlay.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        card.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
    }

    public static void CloseModal(UIElement overlay, FrameworkElement card, Action? afterClosed = null)
    {
        if (overlay.Visibility != Visibility.Visible)
        {
            afterClosed?.Invoke();
            return;
        }
        if (!IsAnimationEnabled)
        {
            overlay.Visibility = Visibility.Collapsed;
            afterClosed?.Invoke();
            return;
        }
        var (scale, translate) = EnsureScaleAndTranslate(card, new Point(0.5, 0.5));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.96, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseIn() },
            HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.96, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseIn() },
            HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseIn() },
            HandoffBehavior.SnapshotAndReplace);
        card.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(140)) { EasingFunction = EaseIn() },
            HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)) { EasingFunction = EaseIn() };
        fade.Completed += (_, _) =>
        {
            overlay.Visibility = Visibility.Collapsed;
            overlay.BeginAnimation(UIElement.OpacityProperty, null);
            card.BeginAnimation(UIElement.OpacityProperty, null);
            overlay.Opacity = 1;
            card.Opacity = 1;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            scale.ScaleX = 1;
            scale.ScaleY = 1;
            translate.Y = 0;
            afterClosed?.Invoke();
        };
        overlay.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    public static void PopIn(FrameworkElement element, double fromScale = 0.88, TimeSpan? duration = null)
    {
        if (!IsAnimationEnabled)
        {
            element.Opacity = 1;
            return;
        }
        TimeSpan dur = duration ?? TimeSpan.FromMilliseconds(180);
        var (scale, _) = EnsureScaleAndTranslate(element, new Point(0.5, 0.5));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(fromScale, 1.0, dur) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(fromScale, 1.0, dur) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, dur) { EasingFunction = EaseOut() },
            HandoffBehavior.SnapshotAndReplace);
    }

    public static void Shake(UIElement element)
    {
        if (!IsAnimationEnabled) return;
        var tt = EnsureTranslateTransform(element);
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(260) };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-5, KeyTime.FromPercent(0.18)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(5, KeyTime.FromPercent(0.38)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-3, KeyTime.FromPercent(0.58)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(3, KeyTime.FromPercent(0.78)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));
        tt.BeginAnimation(TranslateTransform.XProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void FlashBorderBrush(Border? border, Color flashColor, TimeSpan? duration = null)
    {
        if (border is null || !IsAnimationEnabled) return;
        Brush? original = border.Background;
        Color startBack = Colors.Transparent;
        if (original is SolidColorBrush sb) startBack = sb.Color;
        var temp = new SolidColorBrush(flashColor);
        border.Background = temp;
        var anim = new ColorAnimation(flashColor, startBack, duration ?? TimeSpan.FromMilliseconds(550))
        {
            EasingFunction = EaseOut()
        };
        anim.Completed += (_, _) => border.ClearValue(Border.BackgroundProperty);
        temp.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    public static void PulseSpinOnce(FrameworkElement element, int milliseconds = 420)
    {
        if (!IsAnimationEnabled) return;
        RotateTransform rt = EnsureRotateTransform(element);
        var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = EaseInOut()
        };
        anim.Completed += (_, _) =>
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            rt.Angle = 0;
        };
        rt.BeginAnimation(RotateTransform.AngleProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void StartSpin(FrameworkElement element)
    {
        if (!IsAnimationEnabled) return;
        RotateTransform rt = EnsureRotateTransform(element);
        SpinState state = SpinStates.GetValue(element, _ => new SpinState());
        state.IsSpinning = true;
        var anim = new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(750))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        rt.BeginAnimation(RotateTransform.AngleProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void StopSpin(FrameworkElement element)
    {
        if (SpinStates.TryGetValue(element, out SpinState? state)) state.IsSpinning = false;
        if (element.RenderTransform is RotateTransform rt && !rt.IsFrozen)
        {
            rt.BeginAnimation(RotateTransform.AngleProperty, null);
            rt.Angle = 0;
        }
    }

    public static void AnimateCollapseAndRun(FrameworkElement container, Action removeAction, int durationMs = 190)
    {
        if (!IsAnimationEnabled || !container.IsLoaded)
        {
            removeAction();
            return;
        }

        var scale = new ScaleTransform(1, 1);
        var translate = EnsureTranslateTransform(container);
        container.LayoutTransform = scale;

        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, -16, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = EaseIn() });
        container.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = EaseIn() });

        var collapse = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = EaseIn() };
        collapse.Completed += (_, _) =>
        {
            container.LayoutTransform = Transform.Identity;
            container.BeginAnimation(UIElement.OpacityProperty, null);
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            removeAction();
        };
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, collapse);
    }

    public static void TweenIntText(TextBlock? tb, int targetValue, string format = "N0", int durationMs = 320)
    {
        if (tb is null) return;
        if (!IsAnimationEnabled || !tb.IsLoaded)
        {
            tb.Text = targetValue.ToString(format);
            return;
        }

        TweenState state = TweenStates.GetValue(tb, _ => new TweenState());
        int current = state.CurrentValue;
        if (int.TryParse(tb.Text.Replace(",", "").Replace(".", "").Trim(), out int parsed))
        {
            current = parsed;
        }
        if (current == targetValue)
        {
            tb.Text = targetValue.ToString(format);
            return;
        }

        state.StartValue = current;
        state.TargetValue = targetValue;
        state.Format = format;
        state.StartTime = Environment.TickCount64;
        state.DurationMs = durationMs;

        if (!state.IsActive)
        {
            state.IsActive = true;
            EventHandler? tick = null;
            tick = (_, _) =>
            {
                double elapsed = Environment.TickCount64 - state.StartTime;
                double t = Math.Clamp(elapsed / state.DurationMs, 0, 1);
                double eased = 1 - Math.Pow(1 - t, 3);
                int val = (int)Math.Round(state.StartValue + (state.TargetValue - state.StartValue) * eased);
                state.CurrentValue = val;
                tb.Text = val.ToString(state.Format);
                if (t >= 1)
                {
                    state.CurrentValue = state.TargetValue;
                    tb.Text = state.TargetValue.ToString(state.Format);
                    state.IsActive = false;
                    CompositionTarget.Rendering -= tick;
                }
            };
            CompositionTarget.Rendering += tick;
        }
    }

    /// <summary>
    /// Attaches smooth scale + fade entrance and fade-out close to a frameless transparent Window
    /// (e.g. SettingsWindow, WolErrorWindow). Do NOT use on windows hosting WebView2.
    /// </summary>
    public static void AttachTransparentWindowMotion(Window window, FrameworkElement rootSurface)
    {
        bool closingHandled = false;
        window.Loaded += (_, _) =>
        {
            if (!IsAnimationEnabled) return;
            var (scale, translate) = EnsureScaleAndTranslate(rootSurface, new Point(0.5, 0.5));
            rootSurface.Opacity = 0;
            rootSurface.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut() },
                HandoffBehavior.SnapshotAndReplace);
        };

        window.Closing += (_, e) =>
        {
            if (closingHandled || !IsAnimationEnabled || e.Cancel) return;
            closingHandled = true;

            // Preserve DialogResult before cancelling Closing; WPF resets DialogResult when
            // e.Cancel = true, so calling window.Close() afterward would make ShowDialog() return false!
            bool? savedDialogResult = null;
            try
            {
                savedDialogResult = window.DialogResult;
            }
            catch (InvalidOperationException)
            {
                // Window was shown with Show(), not ShowDialog().
            }

            e.Cancel = true;

            var (scale, _) = EnsureScaleAndTranslate(rootSurface, new Point(0.5, 0.5));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.97, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseIn() },
                HandoffBehavior.SnapshotAndReplace);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.97, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseIn() },
                HandoffBehavior.SnapshotAndReplace);
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)) { EasingFunction = EaseIn() };
            fade.Completed += (_, _) =>
            {
                if (savedDialogResult.HasValue)
                {
                    try
                    {
                        window.DialogResult = savedDialogResult;
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        // Fallback if window state changed during animation.
                    }
                }

                window.Close();
            };
            rootSurface.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        };
    }

    /// <summary>
    /// Attaches lightweight content fade + vertical slide entrance to an OS-framed Window.
    /// Avoids AllowsTransparency so Aero Snap & resizing stay fast.
    /// </summary>
    public static void AttachWindowContentFadeIn(Window window)
    {
        window.Loaded += (_, _) =>
        {
            if (window.Content is UIElement content)
            {
                SlideFadeIn(content, offsetX: 0, offsetY: 8, fromOpacity: 0, duration: TimeSpan.FromMilliseconds(160));
            }
        };
    }

    private static int _themeCrossFadeToken;

    /// <summary>
    /// Chuyển màu theme dần mượt mà bằng kỹ thuật Snapshot Cross-Fade:
    /// chụp giao diện hiện tại vào RenderTargetBitmap, thay mới toàn bộ brush sang theme mới,
    /// rồi làm mờ ảnh màu cũ từ 1.0 → 0.0 (base value = 0.0, token chống chồng chéo).
    /// </summary>
    public static void RunThemeCrossFade(
        FrameworkElement captureTarget,
        Image overlayImage,
        Action applyNewTheme,
        int durationMs = 280)
    {
        if (!IsAnimationEnabled || captureTarget.ActualWidth < 2 || captureTarget.ActualHeight < 2)
        {
            applyNewTheme();
            return;
        }

        int token = ++_themeCrossFadeToken;
        try
        {
            overlayImage.BeginAnimation(UIElement.OpacityProperty, null);
            overlayImage.Visibility = Visibility.Collapsed;
            overlayImage.Opacity = 0.0;
            overlayImage.Source = null;

            captureTarget.UpdateLayout();
            DpiScale dpi = VisualTreeHelper.GetDpi(captureTarget);
            int pxWidth = Math.Max(1, (int)Math.Round(captureTarget.ActualWidth * dpi.DpiScaleX));
            int pxHeight = Math.Max(1, (int)Math.Round(captureTarget.ActualHeight * dpi.DpiScaleY));

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                pxWidth, pxHeight, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(captureTarget);
            rtb.Freeze();

            applyNewTheme();

            // Base value = 0.0 để nếu animation bị hủy/kết thúc sớm thì overlay không bao giờ
            // bật ngược về ảnh chụp theme cũ (Opacity = 1.0).
            overlayImage.Source = rtb;
            overlayImage.Opacity = 0.0;
            overlayImage.Visibility = Visibility.Visible;

            var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(Math.Max(120, durationMs)))
            {
                EasingFunction = EaseOut(),
                FillBehavior = FillBehavior.HoldEnd
            };
            fadeOut.Completed += (_, _) =>
            {
                if (token != _themeCrossFadeToken)
                {
                    return;
                }

                overlayImage.BeginAnimation(UIElement.OpacityProperty, null);
                overlayImage.Opacity = 0.0;
                overlayImage.Visibility = Visibility.Collapsed;
                overlayImage.Source = null;
            };
            overlayImage.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }
        catch
        {
            overlayImage.BeginAnimation(UIElement.OpacityProperty, null);
            overlayImage.Opacity = 0.0;
            overlayImage.Visibility = Visibility.Collapsed;
            overlayImage.Source = null;
            applyNewTheme();
        }
    }

    private sealed class SpinState { public bool IsSpinning { get; set; } }

    private sealed class TweenState
    {
        public int StartValue { get; set; }
        public int CurrentValue { get; set; }
        public int TargetValue { get; set; }
        public string Format { get; set; } = "N0";
        public long StartTime { get; set; }
        public double DurationMs { get; set; }
        public bool IsActive { get; set; }
    }

    #endregion
}
