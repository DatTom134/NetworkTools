using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetworkTools;

/// <summary>
/// Crisp Scale + Slide + Fade animation for shared Popups (no BlurEffect, no white veil overlay).
/// </summary>
public static class PopupTransitionAnimation
{
    private static readonly ConditionalWeakTable<Popup, AnimationState> States = new();
    private static WeakReference<Popup>? _activePopup;
    private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(130);
    private const double SlideOffset = 8;
    private const double StartScale = 0.97;

    public static void Configure(Popup popup)
    {
        if (States.TryGetValue(popup, out _)) return;
        if (popup.Child is not UIElement content)
            throw new InvalidOperationException("The popup must have a visual child before it is configured.");

        var scale = new ScaleTransform(StartScale, StartScale);
        var translate = new TranslateTransform(0, -SlideOffset);
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(scale);
        transformGroup.Children.Add(translate);

        var layer = new Grid
        {
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.0),
            RenderTransform = transformGroup
        };
        layer.AddHandler(UIElement.MouseWheelEvent,
            new System.Windows.Input.MouseWheelEventHandler((_, e) => e.Handled = true),
            handledEventsToo: false);

        Border? glassSurface = null;
        System.Windows.Shapes.Rectangle? backdropHost = null;
        if (content is Border rootBorder && rootBorder.Child is UIElement innerContent)
        {
            double outerRadius = rootBorder.CornerRadius.TopLeft;
            double innerRadius = Math.Max(0, outerRadius - 1);
            Thickness originalPadding = rootBorder.Padding;

            backdropHost = new System.Windows.Shapes.Rectangle
            {
                RadiusX = innerRadius,
                RadiusY = innerRadius,
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.BlurEffect
                {
                    Radius = 12,
                    RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                }
            };

            var tintLayer = new Border
            {
                CornerRadius = new CornerRadius(innerRadius),
                IsHitTestVisible = false
            };
            tintLayer.SetResourceReference(Border.BackgroundProperty, "ThemePopupGlassBgBrush");

            var contentHost = new Border
            {
                Padding = originalPadding,
                Background = Brushes.Transparent,
                Child = null
            };

            rootBorder.Child = null;
            contentHost.Child = innerContent;

            var surfaceGrid = new Grid();
            surfaceGrid.Children.Add(backdropHost);
            surfaceGrid.Children.Add(tintLayer);
            surfaceGrid.Children.Add(contentHost);

            glassSurface = new Border
            {
                CornerRadius = new CornerRadius(innerRadius),
                ClipToBounds = true,
                Child = surfaceGrid
            };

            rootBorder.Padding = new Thickness(0);
            rootBorder.Background = Brushes.Transparent;
            rootBorder.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(2, 6, 23),
                BlurRadius = 22,
                ShadowDepth = 8,
                Opacity = 0.30
            };
            rootBorder.Child = glassSurface;
        }

        popup.Child = null;
        layer.Children.Add(content);
        popup.Child = layer;

        var state = new AnimationState
        {
            Popup = popup,
            Layer = layer,
            GlassSurface = glassSurface,
            BackdropHost = backdropHost,
            Scale = scale,
            Translate = translate
        };
        States.Add(popup, state);
        popup.Closed += Popup_Closed;
    }

    public static void Open(Popup popup)
    {
        Configure(popup);
        if (!States.TryGetValue(popup, out AnimationState? state))
            throw new InvalidOperationException("The popup animation state could not be initialized.");

        if (_activePopup is not null &&
            _activePopup.TryGetTarget(out Popup? activePopup) &&
            !ReferenceEquals(activePopup, popup))
        {
            Close(activePopup);
        }

        _activePopup = new WeakReference<Popup>(popup);
        state.AnimationVersion++;
        state.IsClosing = false;
        StopAnimations(state);

        if (!MotionHelper.IsAnimationEnabled)
        {
            state.Layer.Opacity = 1;
            state.Scale.ScaleX = 1;
            state.Scale.ScaleY = 1;
            state.Translate.Y = 0;
            popup.IsOpen = true;
            return;
        }

        state.Layer.Opacity = 0;
        state.Scale.ScaleX = StartScale;
        state.Scale.ScaleY = StartScale;
        state.Translate.Y = -SlideOffset;
        popup.IsOpen = true;
        ScheduleBackdropCapture(popup, state);

        Animate(state.Layer, UIElement.OpacityProperty, 0, 1, OpenDuration, EaseOut());
        Animate(state.Scale, ScaleTransform.ScaleXProperty, StartScale, 1, OpenDuration, EaseOut());
        Animate(state.Scale, ScaleTransform.ScaleYProperty, StartScale, 1, OpenDuration, EaseOut());
        Animate(state.Translate, TranslateTransform.YProperty, -SlideOffset, 0, OpenDuration, EaseOut());
    }

    public static void Close(Popup popup)
    {
        if (!States.TryGetValue(popup, out AnimationState? state) || !popup.IsOpen) return;
        if (state.IsClosing) return;

        if (!MotionHelper.IsAnimationEnabled)
        {
            FinishClose(state);
            return;
        }

        state.IsClosing = true;
        state.AnimationVersion++;
        int animationVersion = state.AnimationVersion;
        double opacityFrom = state.Layer.Opacity;
        double scaleFrom = state.Scale.ScaleX;
        double slideFrom = state.Translate.Y;
        StopAnimations(state);

        Animate(state.Scale, ScaleTransform.ScaleXProperty, scaleFrom, StartScale, CloseDuration, EaseIn());
        Animate(state.Scale, ScaleTransform.ScaleYProperty, scaleFrom, StartScale, CloseDuration, EaseIn());
        Animate(state.Translate, TranslateTransform.YProperty, slideFrom, -SlideOffset, CloseDuration, EaseIn());
        var closeAnimation = new DoubleAnimation(opacityFrom, 0, new Duration(CloseDuration))
        {
            EasingFunction = EaseIn()
        };
        closeAnimation.Completed += (_, _) =>
        {
            if (state.AnimationVersion == animationVersion && state.IsClosing)
                FinishClose(state);
        };
        state.Layer.BeginAnimation(UIElement.OpacityProperty, closeAnimation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void Popup_Closed(object? sender, EventArgs e)
    {
        if (sender is Popup popup && States.TryGetValue(popup, out AnimationState? state))
            ResetClosedState(state);
    }

    private static void FinishClose(AnimationState state)
    {
        state.AnimationVersion++;
        state.IsClosing = false;
        state.Popup.IsOpen = false;
        ResetClosedState(state);
    }

    private static void ResetClosedState(AnimationState state)
    {
        state.AnimationVersion++;
        state.BackdropCaptureToken++;
        state.IsClosing = false;
        if (state.BackdropHost is not null)
        {
            state.BackdropHost.Fill = null;
        }
        StopAnimations(state);
        state.Layer.Opacity = 1;
        state.Scale.ScaleX = 1;
        state.Scale.ScaleY = 1;
        state.Translate.Y = 0;

        if (_activePopup is not null &&
            _activePopup.TryGetTarget(out Popup? activePopup) &&
            ReferenceEquals(activePopup, state.Popup))
        {
            _activePopup = null;
        }
    }

    private static void StopAnimations(AnimationState state)
    {
        state.Layer.BeginAnimation(UIElement.OpacityProperty, null);
        if (!state.Scale.IsFrozen)
        {
            state.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            state.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }
        if (!state.Translate.IsFrozen)
            state.Translate.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private static void Animate(
        IAnimatable target,
        DependencyProperty property,
        double from,
        double to,
        TimeSpan duration,
        IEasingFunction easingFunction)
    {
        var animation = new DoubleAnimation(from, to, new Duration(duration))
        {
            EasingFunction = easingFunction
        };
        target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static IEasingFunction EaseIn() => new CubicEase { EasingMode = EasingMode.EaseIn };
    private static IEasingFunction EaseOut() => new CubicEase { EasingMode = EasingMode.EaseOut };

    private static void ScheduleBackdropCapture(Popup popup, AnimationState state)
    {
        if (state.BackdropHost is null || state.GlassSurface is null)
        {
            return;
        }

        int token = ++state.BackdropCaptureToken;
        state.BackdropHost.Fill = null;

        popup.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token != state.BackdropCaptureToken || !popup.IsOpen || state.IsClosing)
            {
                return;
            }

            Window? owner = popup.PlacementTarget is DependencyObject target
                ? Window.GetWindow(target)
                : Window.GetWindow(popup);
            state.BackdropHost.Fill = ComboBoxDropDownAnimation.CaptureBackdropBrush(state.GlassSurface, owner);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private sealed class AnimationState
    {
        public Popup Popup { get; init; } = null!;
        public Grid Layer { get; init; } = null!;
        public Border? GlassSurface { get; init; }
        public System.Windows.Shapes.Rectangle? BackdropHost { get; init; }
        public int BackdropCaptureToken { get; set; }
        public ScaleTransform Scale { get; init; } = null!;
        public TranslateTransform Translate { get; init; } = null!;
        public int AnimationVersion { get; set; }
        public bool IsClosing { get; set; }
    }
}
