using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetworkTools;

/// <summary>
/// Crisp Scale + Slide + Fade dropdown animation for ComboBox (no BlurEffect).
/// </summary>
public static class ComboBoxDropDownAnimation
{
    private static readonly ConditionalWeakTable<ComboBox, AnimationState> States = new();
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(170);
    private const double SlideOffset = 8;
    private const double StartScale = 0.97;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ComboBoxDropDownAnimation),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        if (dependencyObject is not ComboBox comboBox) return;

        if ((bool)e.NewValue)
        {
            comboBox.Loaded += ComboBox_Loaded;
            comboBox.Unloaded += ComboBox_Unloaded;
            if (comboBox.IsLoaded) InitializeComboBox(comboBox);
        }
        else
        {
            comboBox.Loaded -= ComboBox_Loaded;
            comboBox.Unloaded -= ComboBox_Unloaded;
            DetachComboBox(comboBox);
        }
    }

    private static void ComboBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox comboBox) InitializeComboBox(comboBox);
    }

    private static void ComboBox_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox comboBox) DetachComboBox(comboBox);
    }

    private static void InitializeComboBox(ComboBox comboBox)
    {
        comboBox.ApplyTemplate();
        Popup? popup = comboBox.Template.FindName("PART_Popup", comboBox) as Popup;
        Border? chrome = popup?.Child as Border;
        Border? surface = chrome?.Child as Border;

        if (popup is null || chrome is null || surface is null)
        {
            throw new InvalidOperationException(
                "The shared ComboBox template must include PART_Popup with its animation surfaces.");
        }

        AnimationState state = States.GetValue(comboBox, _ => new AnimationState());
        if (ReferenceEquals(state.Popup, popup))
        {
            AttachHandlers(comboBox);
            return;
        }

        DetachHandlers(comboBox);
        StopAnimations(state);

        var scaleTransform = new ScaleTransform(StartScale, StartScale);
        var slideTransform = new TranslateTransform(0, -SlideOffset);
        var group = new TransformGroup();
        group.Children.Add(scaleTransform);
        group.Children.Add(slideTransform);
        chrome.RenderTransformOrigin = new Point(0.5, 0.0);
        chrome.RenderTransform = group;

        state.Popup = popup;
        state.Chrome = chrome;
        state.Surface = surface;
        state.BackdropHost = comboBox.Template.FindName("PART_BackdropBlurHost", comboBox) as System.Windows.Shapes.Rectangle;
        state.ScaleTransform = scaleTransform;
        state.SlideTransform = slideTransform;
        AttachWheelTrap(chrome);
        AttachHandlers(comboBox);
        ResetClosedState(state);

        if (comboBox.IsDropDownOpen)
        {
            AttachAnchorTracking(comboBox, state);
            AnimateOpen(state);
        }
    }

    private static void AttachWheelTrap(Border chrome)
    {
        chrome.RemoveHandler(UIElement.MouseWheelEvent, (MouseWheelEventHandler)OnPopupMouseWheelBubble);
        chrome.AddHandler(UIElement.MouseWheelEvent, (MouseWheelEventHandler)OnPopupMouseWheelBubble, handledEventsToo: false);
    }

    private static void OnPopupMouseWheelBubble(object sender, MouseWheelEventArgs e)
    {
        // Stop unhandled wheel events at the popup boundary so scrolling past top/bottom
        // never leaks out to scroll parent ScrollViewers.
        e.Handled = true;
    }

    private static void AttachAnchorTracking(ComboBox comboBox, AnimationState state)
    {
        DetachAnchorTracking(state);

        state.TrackedComboBox = comboBox;
        var initialOffsets = new System.Collections.Generic.Dictionary<ScrollViewer, (double V, double H)>();
        state.ScrollChangedHandler = (senderObj, e) =>
        {
            if (senderObj is not ScrollViewer trackedSv) return;
            // ScrollChanged bubbles up from nested ScrollViewers (including the ComboBox's own dropdown
            // or a TextBox inside the page). Only close when the ancestor ScrollViewer itself moved.
            if (!ReferenceEquals(e.OriginalSource, trackedSv)) return;
            if (!initialOffsets.TryGetValue(trackedSv, out var start)) return;
            if (Math.Abs(trackedSv.VerticalOffset - start.V) > 1.0 ||
                Math.Abs(trackedSv.HorizontalOffset - start.H) > 1.0)
            {
                comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            }
        };
        state.WindowChangedHandler = (_, _) =>
        {
            comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        };
        state.WindowSizeChangedHandler = (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1.0 ||
                Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 1.0)
            {
                comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            }
        };

        DependencyObject? cur = VisualTreeHelper.GetParent(comboBox);
        while (cur is not null)
        {
            if (cur is ScrollViewer sv)
            {
                initialOffsets[sv] = (sv.VerticalOffset, sv.HorizontalOffset);
                sv.ScrollChanged += state.ScrollChangedHandler;
                state.TrackedScrollViewers.Add(sv);
            }
            cur = VisualTreeHelper.GetParent(cur);
        }

        Window? owner = Window.GetWindow(comboBox);
        if (owner is not null)
        {
            owner.LocationChanged += state.WindowChangedHandler;
            owner.SizeChanged += state.WindowSizeChangedHandler;
            state.TrackedWindow = owner;
        }
    }

    private static void DetachAnchorTracking(AnimationState state)
    {
        if (state.ScrollChangedHandler is not null)
        {
            foreach (ScrollViewer sv in state.TrackedScrollViewers)
            {
                sv.ScrollChanged -= state.ScrollChangedHandler;
            }
        }
        state.TrackedScrollViewers.Clear();

        if (state.TrackedWindow is not null)
        {
            if (state.WindowChangedHandler is not null)
                state.TrackedWindow.LocationChanged -= state.WindowChangedHandler;
            if (state.WindowSizeChangedHandler is not null)
                state.TrackedWindow.SizeChanged -= state.WindowSizeChangedHandler;
            state.TrackedWindow = null;
        }

        state.TrackedComboBox = null;
        state.ScrollChangedHandler = null;
        state.WindowChangedHandler = null;
        state.WindowSizeChangedHandler = null;
    }

    private static void AttachHandlers(ComboBox comboBox)
    {
        comboBox.DropDownOpened -= ComboBox_DropDownOpened;
        comboBox.DropDownOpened += ComboBox_DropDownOpened;
        comboBox.DropDownClosed -= ComboBox_DropDownClosed;
        comboBox.DropDownClosed += ComboBox_DropDownClosed;
    }

    private static void DetachHandlers(ComboBox comboBox)
    {
        comboBox.DropDownOpened -= ComboBox_DropDownOpened;
        comboBox.DropDownClosed -= ComboBox_DropDownClosed;
    }

    private static void DetachComboBox(ComboBox comboBox)
    {
        if (!States.TryGetValue(comboBox, out AnimationState? state)) return;

        DetachAnchorTracking(state);
        DetachHandlers(comboBox);
        comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        StopAnimations(state);
        ResetClosedState(state);
        state.Popup = null;
        state.Chrome = null;
        state.Surface = null;
        if (state.BackdropHost is not null)
        {
            state.BackdropHost.Fill = null;
            state.BackdropHost = null;
        }
        state.ScaleTransform = null;
        state.SlideTransform = null;
    }

    private static void ComboBox_DropDownOpened(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox && States.TryGetValue(comboBox, out AnimationState? state))
        {
            AttachAnchorTracking(comboBox, state);
            ScheduleBackdropCapture(comboBox, state);
            AnimateOpen(state);
        }
    }

    private static void ComboBox_DropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox && States.TryGetValue(comboBox, out AnimationState? state))
        {
            state.BackdropCaptureToken++;
            if (state.BackdropHost is not null)
            {
                state.BackdropHost.Fill = null;
            }
            DetachAnchorTracking(state);
            StopAnimations(state);
            ResetClosedState(state);
        }
    }

    private static void ScheduleBackdropCapture(ComboBox comboBox, AnimationState state)
    {
        if (state.BackdropHost is null || state.Surface is null)
        {
            return;
        }

        int token = ++state.BackdropCaptureToken;
        state.BackdropHost.Fill = null;

        comboBox.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token != state.BackdropCaptureToken || !comboBox.IsDropDownOpen)
            {
                return;
            }

            CaptureBackdropSnapshot(comboBox, state);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static void CaptureBackdropSnapshot(ComboBox comboBox, AnimationState state)
    {
        if (state.BackdropHost is null || state.Surface is null || !state.Surface.IsVisible)
        {
            return;
        }

        Window? owner = Window.GetWindow(comboBox);
        state.BackdropHost.Fill = CaptureBackdropBrush(state.Surface, owner);
    }

    /// <summary>
    /// Chụp đúng vùng phía sau popup từ cửa sổ cha ở tỷ lệ 0.5x thành ImageBrush đã Freeze()
    /// để dùng chung cho hiệu ứng kính mờ trên cả ComboBox lẫn toàn bộ Popup trong ứng dụng.
    /// </summary>
    internal static ImageBrush? CaptureBackdropBrush(FrameworkElement targetSurface, Window? owner)
    {
        if (!targetSurface.IsVisible ||
            owner?.Content is not FrameworkElement ownerContent ||
            ownerContent.ActualWidth < 2 || ownerContent.ActualHeight < 2)
        {
            return null;
        }

        double surfaceW = targetSurface.ActualWidth;
        double surfaceH = targetSurface.ActualHeight;
        if (surfaceW < 4 || surfaceH < 4)
        {
            return null;
        }

        try
        {
            Point topLeftScreen = targetSurface.PointToScreen(new Point(0, 0));
            Point bottomRightScreen = targetSurface.PointToScreen(new Point(surfaceW, surfaceH));
            Point topLeftInOwner = ownerContent.PointFromScreen(topLeftScreen);
            Point bottomRightInOwner = ownerContent.PointFromScreen(bottomRightScreen);

            double x = Math.Clamp(topLeftInOwner.X, 0, ownerContent.ActualWidth);
            double y = Math.Clamp(topLeftInOwner.Y, 0, ownerContent.ActualHeight);
            double right = Math.Clamp(bottomRightInOwner.X, 0, ownerContent.ActualWidth);
            double bottom = Math.Clamp(bottomRightInOwner.Y, 0, ownerContent.ActualHeight);
            double cropW = right - x;
            double cropH = bottom - y;
            if (cropW < 4 || cropH < 4)
            {
                return null;
            }

            // Chụp tỷ lệ 0.5x đúng vùng dưới popup để siêu nhẹ (không tốn RAM/CPU khi mở/tắt).
            const double scale = 0.5;
            int pxW = Math.Max(1, (int)Math.Round(cropW * scale));
            int pxH = Math.Max(1, (int)Math.Round(cropH * scale));

            var visualBrush = new VisualBrush(ownerContent)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(x, y, cropW, cropH),
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };

            var drawingVisual = new DrawingVisual();
            using (DrawingContext dc = drawingVisual.RenderOpen())
            {
                dc.DrawRectangle(visualBrush, null, new Rect(0, 0, pxW, pxH));
            }

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                pxW, pxH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(drawingVisual);
            rtb.Freeze();

            var imageBrush = new ImageBrush(rtb)
            {
                Stretch = Stretch.Fill
            };
            imageBrush.Freeze();
            return imageBrush;
        }
        catch
        {
            return null;
        }
    }

    private static void AnimateOpen(AnimationState state)
    {
        if (state.Chrome is null || state.ScaleTransform is null || state.SlideTransform is null) return;

        StopAnimations(state);
        if (!MotionHelper.IsAnimationEnabled)
        {
            ResetClosedState(state);
            return;
        }

        state.Chrome.Opacity = 0;
        state.ScaleTransform.ScaleX = StartScale;
        state.ScaleTransform.ScaleY = StartScale;
        state.SlideTransform.Y = -SlideOffset;

        Animate(state.Chrome, UIElement.OpacityProperty, 0, 1, EaseOut());
        Animate(state.ScaleTransform, ScaleTransform.ScaleXProperty, StartScale, 1, EaseOut());
        Animate(state.ScaleTransform, ScaleTransform.ScaleYProperty, StartScale, 1, EaseOut());
        Animate(state.SlideTransform, TranslateTransform.YProperty, -SlideOffset, 0, EaseOut());
    }

    private static void ResetClosedState(AnimationState state)
    {
        if (state.Chrome is not null) state.Chrome.Opacity = 1;
        if (state.ScaleTransform is not null)
        {
            state.ScaleTransform.ScaleX = 1;
            state.ScaleTransform.ScaleY = 1;
        }
        if (state.SlideTransform is not null) state.SlideTransform.Y = 0;
    }

    private static void StopAnimations(AnimationState state)
    {
        state.Chrome?.BeginAnimation(UIElement.OpacityProperty, null);
        if (state.ScaleTransform is { IsFrozen: false } scaleTransform)
        {
            scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }
        if (state.SlideTransform is { IsFrozen: false } slideTransform)
            slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private static void Animate(
        IAnimatable target,
        DependencyProperty property,
        double from,
        double to,
        IEasingFunction easingFunction)
    {
        var animation = new DoubleAnimation(from, to, new Duration(AnimationDuration))
        {
            EasingFunction = easingFunction
        };
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static IEasingFunction EaseOut() => new CubicEase { EasingMode = EasingMode.EaseOut };

    private sealed class AnimationState
    {
        public Popup? Popup { get; set; }
        public Border? Chrome { get; set; }
        public Border? Surface { get; set; }
        public System.Windows.Shapes.Rectangle? BackdropHost { get; set; }
        public int BackdropCaptureToken { get; set; }
        public ScaleTransform? ScaleTransform { get; set; }
        public TranslateTransform? SlideTransform { get; set; }
        public ComboBox? TrackedComboBox { get; set; }
        public Window? TrackedWindow { get; set; }
        public System.Collections.Generic.List<ScrollViewer> TrackedScrollViewers { get; } = new();
        public ScrollChangedEventHandler? ScrollChangedHandler { get; set; }
        public EventHandler? WindowChangedHandler { get; set; }
        public SizeChangedEventHandler? WindowSizeChangedHandler { get; set; }
    }
}
