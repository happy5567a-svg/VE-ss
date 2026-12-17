using System;
using Microsoft.Maui.Controls;

namespace GTScan.Behaviors;

/// <summary>
/// Touch micro-animation behavior that smoothly scales buttons and interactive views down to 0.95 when pressed.
/// </summary>
public class TouchBehavior : Behavior<View>
{
    public static readonly BindableProperty PressedScaleProperty =
        BindableProperty.Create(nameof(PressedScale), typeof(double), typeof(TouchBehavior), 0.95);

    public static readonly BindableProperty PressedOpacityProperty =
        BindableProperty.Create(nameof(PressedOpacity), typeof(double), typeof(TouchBehavior), 0.88);

    public static readonly BindableProperty AnimationDurationProperty =
        BindableProperty.Create(nameof(AnimationDuration), typeof(uint), typeof(TouchBehavior), (uint)100);

    public double PressedScale
    {
        get => (double)GetValue(PressedScaleProperty);
        set => SetValue(PressedScaleProperty, value);
    }

    public double PressedOpacity
    {
        get => (double)GetValue(PressedOpacityProperty);
        set => SetValue(PressedOpacityProperty, value);
    }

    public uint AnimationDuration
    {
        get => (uint)GetValue(AnimationDurationProperty);
        set => SetValue(AnimationDurationProperty, value);
    }

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);

        if (bindable is Button button)
        {
            button.Pressed += OnPressed;
            button.Released += OnReleased;
        }
        else
        {
            var pointerRecognizer = new PointerGestureRecognizer();
            pointerRecognizer.PointerPressed += (s, e) => AnimatePress(bindable);
            pointerRecognizer.PointerReleased += (s, e) => AnimateRelease(bindable);
            bindable.GestureRecognizers.Add(pointerRecognizer);
        }
    }

    protected override void OnDetachingFrom(View bindable)
    {
        base.OnDetachingFrom(bindable);

        if (bindable is Button button)
        {
            button.Pressed -= OnPressed;
            button.Released -= OnReleased;
        }
    }

    private void OnPressed(object? sender, EventArgs e)
    {
        if (sender is View el)
        {
            AnimatePress(el);
        }
    }

    private void OnReleased(object? sender, EventArgs e)
    {
        if (sender is View el)
        {
            AnimateRelease(el);
        }
    }

    private void AnimatePress(View el)
    {
        _ = el.ScaleToAsync(PressedScale, AnimationDuration, Easing.CubicOut);
        _ = el.FadeToAsync(PressedOpacity, AnimationDuration, Easing.CubicOut);
    }

    private void AnimateRelease(View el)
    {
        _ = el.ScaleToAsync(1.0, AnimationDuration, Easing.CubicIn);
        _ = el.FadeToAsync(1.0, AnimationDuration, Easing.CubicIn);
    }
}
