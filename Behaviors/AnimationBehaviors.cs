using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;

namespace GTScan.Behaviors;

/// <summary>
/// Fades and slides a view up into place when it first appears. Views that load
/// together (e.g. a grid of Hub tiles) are staggered so they cascade in one after
/// another instead of all popping at once.
/// </summary>
public class EntranceBehavior : Behavior<View>
{
    public static readonly BindableProperty OffsetProperty =
        BindableProperty.Create(nameof(Offset), typeof(double), typeof(EntranceBehavior), 16.0);

    public static readonly BindableProperty DurationProperty =
        BindableProperty.Create(nameof(Duration), typeof(uint), typeof(EntranceBehavior), (uint)380);

    /// <summary>How far below its final spot the view starts, in device units.</summary>
    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public uint Duration
    {
        get => (uint)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    // Shared stagger counter: views that load within a short window get increasing delays.
    private static long _lastLoadTicks;
    private static int _cascadeIndex;
    private const int StaggerMs = 45;
    private const int MaxStaggerSteps = 12;

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        bindable.Loaded += OnLoaded;
    }

    protected override void OnDetachingFrom(View bindable)
    {
        bindable.Loaded -= OnLoaded;
        base.OnDetachingFrom(bindable);
    }

    // Views that have already played their entrance. Loaded fires again whenever a view is
    // re-attached (coming back to the Hub, a tile being re-shown), and replaying the cascade
    // each time read as flicker.
    private static readonly ConditionalWeakTable<View, object> Shown = new();
    private static readonly object Seen = new();

    private async void OnLoaded(object? sender, EventArgs e)
    {
        if (sender is not View view) return;
        if (Shown.TryGetValue(view, out _)) return;
        Shown.AddOrUpdate(view, Seen);
        if (!GTScan.Services.AppSettings.Animations) return;

        long now = Environment.TickCount64;
        if (now - _lastLoadTicks > 400) _cascadeIndex = 0;
        _lastLoadTicks = now;
        int delay = Math.Min(_cascadeIndex++, MaxStaggerSteps) * StaggerMs;

        view.Opacity = 0;
        view.TranslationY = Offset;

        try
        {
            if (delay > 0) await Task.Delay(delay);
            await Task.WhenAll(
                view.FadeToAsync(1, Duration, Easing.CubicOut),
                view.TranslateToAsync(0, 0, Duration, Easing.CubicOut));
        }
        catch
        {
            // Never leave a view invisible if the animation is interrupted.
            view.Opacity = 1;
            view.TranslationY = 0;
        }
    }
}

/// <summary>
/// A soft, endless "breathing" pulse (scale + fade), used for live indicators such as
/// the online dot on a Hub tile. The pulse only runs while the view is on screen and visible.
/// </summary>
public class PulseBehavior : Behavior<View>
{
    private const string AnimationName = "GTScanPulse";

    public static readonly BindableProperty PeriodProperty =
        BindableProperty.Create(nameof(Period), typeof(uint), typeof(PulseBehavior), (uint)1400);

    public uint Period
    {
        get => (uint)GetValue(PeriodProperty);
        set => SetValue(PeriodProperty, value);
    }

    protected override void OnAttachedTo(View bindable)
    {
        base.OnAttachedTo(bindable);
        bindable.Loaded += OnLoaded;
        bindable.Unloaded += OnUnloaded;
        bindable.PropertyChanged += OnViewPropertyChanged;
    }

    protected override void OnDetachingFrom(View bindable)
    {
        bindable.Loaded -= OnLoaded;
        bindable.Unloaded -= OnUnloaded;
        bindable.PropertyChanged -= OnViewPropertyChanged;
        bindable.AbortAnimation(AnimationName);
        base.OnDetachingFrom(bindable);
    }

    private void OnLoaded(object? sender, EventArgs e) => Update(sender as View);

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (sender is not View view) return;
        view.AbortAnimation(AnimationName);
        view.Scale = 1.0;
        view.Opacity = 1.0;
    }

    // The online dot is hidden on offline tiles. Before, the pulse ran on those too, so
    // every tile on the Hub kept a 60 fps animation going whether it could be seen or not.
    private void OnViewPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == VisualElement.IsVisibleProperty.PropertyName) Update(sender as View);
    }

    private void Update(View? view)
    {
        if (view is null) return;
        bool run = view.IsLoaded && view.IsVisible && GTScan.Services.AppSettings.Animations;
        bool running = view.AnimationIsRunning(AnimationName);
        if (run == running) return;

        if (!run)
        {
            view.AbortAnimation(AnimationName);
            view.Scale = 1.0;
            view.Opacity = 1.0;
            return;
        }

        var pulse = new Animation
        {
            { 0.0, 0.5, new Animation(v => view.Scale = v, 1.0, 1.6, Easing.SinOut) },
            { 0.0, 0.5, new Animation(v => view.Opacity = v, 0.7, 0.0, Easing.SinOut) },
            { 0.5, 1.0, new Animation(v => view.Scale = v, 1.0, 1.0) },
        };
        pulse.Commit(view, AnimationName, length: Period,
            repeat: () => view.IsLoaded && view.IsVisible,
            finished: (_, _) => { view.Scale = 1.0; view.Opacity = 1.0; });
    }
}
