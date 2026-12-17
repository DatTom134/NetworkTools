using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace NetworkTools;

public static class PopupTransitionAnimation
{
    private static readonly ConditionalWeakTable<Popup, AnimationState> States = new();
    private static WeakReference<Popup>? _activePopup;
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(220);
    private const double SlideOffset = 10;
    private const double BlurRadius = 9;
    private const double OverlayOpacity = 0.28;

    public static void Configure(Popup popup)
    {
        if (States.TryGetValue(popup, out _)) return;
        if (popup.Child is not UIElement content)
            throw new InvalidOperationException("The popup must have a visual child before it is configured.");

        var transform = new TranslateTransform(0, -SlideOffset);
        var blurEffect = new BlurEffect { Radius = BlurRadius };
        var overlay = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            Opacity = OverlayOpacity,
            IsHitTestVisible = false
        };
        var layer = new Grid
        {
            Opacity = 0,
            RenderTransform = transform,
            Effect = blurEffect
        };
        popup.Child = null;
        layer.Children.Add(content);
        layer.Children.Add(overlay);
        popup.Child = layer;

        var state = new AnimationState
        {
            Popup = popup,
            Layer = layer,
            Transform = transform,
            BlurEffect = blurEffect,
            Overlay = overlay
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
        state.Layer.Opacity = 0;
        state.Transform.Y = -SlideOffset;
        state.BlurEffect.Radius = BlurRadius;
        state.Overlay.Opacity = OverlayOpacity;
        popup.IsOpen = true;

        Animate(state.Layer, UIElement.OpacityProperty, 0, 1, EaseOut());
        Animate(state.Transform, TranslateTransform.YProperty, -SlideOffset, 0, EaseOut());
        Animate(state.BlurEffect, BlurEffect.RadiusProperty, BlurRadius, 0, EaseOut());
        Animate(state.Overlay, UIElement.OpacityProperty, OverlayOpacity, 0, EaseOut());
    }

    public static void Close(Popup popup)
    {
        if (!States.TryGetValue(popup, out AnimationState? state) || !popup.IsOpen) return;
        if (state.IsClosing) return;

        state.IsClosing = true;
        state.AnimationVersion++;
        int animationVersion = state.AnimationVersion;
        double opacityFrom = state.Layer.Opacity;
        double slideFrom = state.Transform.Y;
        double blurFrom = state.BlurEffect.Radius;
        double overlayOpacityFrom = state.Overlay.Opacity;
        StopAnimations(state);

        Animate(state.Transform, TranslateTransform.YProperty, slideFrom, -SlideOffset, EaseIn());
        Animate(state.BlurEffect, BlurEffect.RadiusProperty, blurFrom, BlurRadius, EaseIn());
        Animate(state.Overlay, UIElement.OpacityProperty, overlayOpacityFrom, OverlayOpacity, EaseIn());
        var closeAnimation = new DoubleAnimation(opacityFrom, 0, new Duration(AnimationDuration))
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
        state.IsClosing = false;
        StopAnimations(state);
        state.Layer.Opacity = 1;
        state.Transform.Y = 0;
        state.BlurEffect.Radius = 0;
        state.Overlay.Opacity = OverlayOpacity;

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
        if (!state.Transform.IsFrozen)
            state.Transform.BeginAnimation(TranslateTransform.YProperty, null);
        if (!state.BlurEffect.IsFrozen)
            state.BlurEffect.BeginAnimation(BlurEffect.RadiusProperty, null);
        state.Overlay.BeginAnimation(UIElement.OpacityProperty, null);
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

    private static IEasingFunction EaseIn() => new CubicEase { EasingMode = EasingMode.EaseIn };
    private static IEasingFunction EaseOut() => new CubicEase { EasingMode = EasingMode.EaseOut };

    private sealed class AnimationState
    {
        public Popup Popup { get; init; } = null!;
        public Grid Layer { get; init; } = null!;
        public TranslateTransform Transform { get; init; } = null!;
        public BlurEffect BlurEffect { get; init; } = null!;
        public Border Overlay { get; init; } = null!;
        public int AnimationVersion { get; set; }
        public bool IsClosing { get; set; }
    }
}
