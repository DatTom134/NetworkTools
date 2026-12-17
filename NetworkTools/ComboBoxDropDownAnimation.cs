using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace NetworkTools;

public static class ComboBoxDropDownAnimation
{
    private static readonly ConditionalWeakTable<ComboBox, AnimationState> States = new();
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(220);
    private const double SlideOffset = 12;
    private const double BlurRadius = 10;
    private const double BlurOverlayOpacity = 0.72;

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
        Border? overlay = (surface?.Child as Grid)?.Children
            .OfType<Border>()
            .FirstOrDefault(child => child.Name == "PopupBlurOverlay");

        if (popup is null || chrome is null || surface is null || overlay is null)
        {
            throw new InvalidOperationException(
                "The shared ComboBox template must include PART_Popup with its animation surfaces.");
        }

        AnimationState state = States.GetValue(comboBox, _ => new AnimationState());
        if (ReferenceEquals(state.Popup, popup))
        {
            AttachHandlers(comboBox, state);
            return;
        }

        DetachHandlers(comboBox);
        StopAnimations(state);

        var slideTransform = new TranslateTransform(0, -SlideOffset);
        var blurEffect = new BlurEffect { Radius = BlurRadius };
        chrome.RenderTransform = slideTransform;
        surface.Effect = blurEffect;
        overlay.Opacity = BlurOverlayOpacity;

        state.Popup = popup;
        state.Chrome = chrome;
        state.Overlay = overlay;
        state.SlideTransform = slideTransform;
        state.BlurEffect = blurEffect;
        AttachHandlers(comboBox, state);
        ResetClosedState(state);

        if (comboBox.IsDropDownOpen) AnimateOpen(state);
    }

    private static void AttachHandlers(ComboBox comboBox, AnimationState state)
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

        DetachHandlers(comboBox);
        comboBox.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        StopAnimations(state);
        ResetClosedState(state);
        state.Popup = null;
        state.Chrome = null;
        state.Overlay = null;
        state.SlideTransform = null;
        state.BlurEffect = null;
    }

    private static void ComboBox_DropDownOpened(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox && States.TryGetValue(comboBox, out AnimationState? state))
            AnimateOpen(state);
    }

    private static void ComboBox_DropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox comboBox &&
            States.TryGetValue(comboBox, out AnimationState? state))
        {
            StopAnimations(state);
            ResetClosedState(state);
        }
    }

    private static void AnimateOpen(AnimationState state)
    {
        if (state.Chrome is null || state.Overlay is null ||
            state.SlideTransform is null || state.BlurEffect is null)
        {
            return;
        }

        StopAnimations(state);
        state.Chrome.Opacity = 0;
        state.Overlay.Opacity = BlurOverlayOpacity;
        state.SlideTransform.Y = -SlideOffset;
        state.BlurEffect.Radius = BlurRadius;

        Animate(state.Chrome, UIElement.OpacityProperty, 0, 1, EaseOut());
        Animate(state.Overlay, UIElement.OpacityProperty, BlurOverlayOpacity, 0, EaseOut());
        Animate(state.SlideTransform, TranslateTransform.YProperty, -SlideOffset, 0, EaseOut());
        Animate(state.BlurEffect, BlurEffect.RadiusProperty, BlurRadius, 0, EaseOut());
    }

    private static void ResetClosedState(AnimationState state)
    {
        if (state.Chrome is not null) state.Chrome.Opacity = 1;
        if (state.Overlay is not null) state.Overlay.Opacity = BlurOverlayOpacity;
        if (state.SlideTransform is not null) state.SlideTransform.Y = 0;
        if (state.BlurEffect is not null) state.BlurEffect.Radius = 0;
    }

    private static void StopAnimations(AnimationState state)
    {
        state.Chrome?.BeginAnimation(UIElement.OpacityProperty, null);
        if (state.SlideTransform is { IsFrozen: false } slideTransform)
            slideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        if (state.BlurEffect is { IsFrozen: false } blurEffect)
            blurEffect.BeginAnimation(BlurEffect.RadiusProperty, null);
        state.Overlay?.BeginAnimation(UIElement.OpacityProperty, null);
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
        public Border? Overlay { get; set; }
        public TranslateTransform? SlideTransform { get; set; }
        public BlurEffect? BlurEffect { get; set; }
    }
}
