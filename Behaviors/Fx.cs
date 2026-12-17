using System.Runtime.CompilerServices;
using GTScan.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;

namespace GTScan.Behaviors;

/// <summary>
/// App-wide motion and glow as attached properties, so a Style can switch them on for
/// every control of a type (see Styles.xaml) and any XAML element can opt in with one
/// attribute. Everything respects Settings › Look › Animations.
///
///   fx:Fx.Press="True"            springy press-down and a light buzz on tap (all Buttons,
///                                 and every tappable Border, by default)
///   fx:Fx.Tick="True"             a label softly flashes when its text changes (live values)
///   fx:Fx.PageEntrance="True"     page content fades and rises in (all pages by default)
///   fx:Fx.GlowColor="#00E676"     soft neon glow behind the element
///   fx:Fx.GlowPulse="True"        that glow breathes in and out
///   fx:Fx.PulseWhen="{Binding X}" element throbs while X is true (recording, alarms, live)
///   fx:Fx.Float="True"            slow hover drift, for icons
///   fx:Fx.Spin="{Binding Busy}"   continuous rotation while busy
/// </summary>
public static class Fx
{
    private const string PulseAnim = "FxPulse";
    private const string GlowAnim = "FxGlow";
    private const string FloatAnim = "FxFloat";
    private const string SpinAnim = "FxSpin";

    private static bool Enabled => AppSettings.Animations;

    private static bool _installed;

    /// <summary>
    /// Switches Press on for every Button and ImageButton, and PageEntrance on for every
    /// page, however they are styled. Call once at startup, before any page is built.
    /// Set fx:Fx.Press="False" (or PageEntrance) on an element to opt it out.
    /// </summary>
    public static void InstallGlobal()
    {
        if (_installed) return;
        _installed = true;

        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("FxPress", (_, view) =>
        {
            if (view is BindableObject b && !b.IsSet(PressProperty)) SetPress(b, true);
        });
        Microsoft.Maui.Handlers.ImageButtonHandler.Mapper.AppendToMapping("FxPress", (_, view) =>
        {
            if (view is BindableObject b && !b.IsSet(PressProperty)) SetPress(b, true);
        });
        // Cards and tiles with a tap action press down like buttons do.
        Microsoft.Maui.Handlers.BorderHandler.Mapper.AppendToMapping("FxPress", (_, view) =>
        {
            if (view is Border b && !b.IsSet(PressProperty) && b.GestureRecognizers.OfType<TapGestureRecognizer>().Any())
                SetPress(b, true);
        });
        Microsoft.Maui.Handlers.PageHandler.Mapper.AppendToMapping("FxPageEntrance", (_, view) =>
        {
            if (view is ContentPage p && !p.IsSet(PageEntranceProperty)) SetPageEntrance(p, true);
        });
    }

    // ------------------------------------------------------------------ Press

    public static readonly BindableProperty PressProperty =
        BindableProperty.CreateAttached("Press", typeof(bool), typeof(Fx), false, propertyChanged: OnPressChanged);

    public static bool GetPress(BindableObject b) => (bool)b.GetValue(PressProperty);
    public static void SetPress(BindableObject b, bool v) => b.SetValue(PressProperty, v);

    private static void OnPressChanged(BindableObject b, object o, object n)
    {
        if (b is Button button)
        {
            button.Pressed -= OnButtonPressed;
            button.Released -= OnButtonReleased;
            button.Clicked -= OnButtonClicked;
            if ((bool)n)
            {
                button.Pressed += OnButtonPressed;
                button.Released += OnButtonReleased;
                button.Clicked += OnButtonClicked;
            }
        }
        else if (b is ImageButton ib)
        {
            ib.Pressed -= OnButtonPressed;
            ib.Released -= OnButtonReleased;
            ib.Clicked -= OnButtonClicked;
            if ((bool)n)
            {
                ib.Pressed += OnButtonPressed;
                ib.Released += OnButtonReleased;
                ib.Clicked += OnButtonClicked;
            }
        }
        else if (b is View view && (bool)n)
        {
            var pointer = new PointerGestureRecognizer();
            pointer.PointerPressed += (_, _) =>
            {
                PressDown(view);
                // A drag that turns into a scroll may never send Released; spring back anyway.
                view.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(450), () => PressUp(view));
            };
            pointer.PointerReleased += (_, _) => PressUp(view);
            pointer.PointerExited += (_, _) => PressUp(view);
            view.GestureRecognizers.Add(pointer);
            foreach (var tap in view.GestureRecognizers.OfType<TapGestureRecognizer>())
                tap.Tapped += (_, _) => Haptic();
        }
    }

    private static void OnButtonClicked(object? s, EventArgs e) => Haptic();

    /// <summary>A short click on the vibration motor, when Settings › Haptics is on.</summary>
    public static void Haptic()
    {
        if (!AppSettings.Haptics) return;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
        catch { /* no vibrator, or the permission is missing */ }
    }

    private static void OnButtonPressed(object? s, EventArgs e) { if (s is VisualElement v) PressDown(v); }
    private static void OnButtonReleased(object? s, EventArgs e) { if (s is VisualElement v) PressUp(v); }

    private static void PressDown(VisualElement v)
    {
        if (!Enabled || GetPulseWhen(v)) return;
        _ = v.ScaleToAsync(0.94, 70, Easing.CubicOut);
    }

    private static void PressUp(VisualElement v)
    {
        if (!Enabled || GetPulseWhen(v) || v.Scale == 1.0) return;
        _ = v.ScaleToAsync(1.0, 260, Easing.SpringOut);
    }

    // ------------------------------------------------------------------ Tick (live values)

    public static readonly BindableProperty TickProperty =
        BindableProperty.CreateAttached("Tick", typeof(bool), typeof(Fx), false, propertyChanged: OnTickChanged);

    public static bool GetTick(BindableObject b) => (bool)b.GetValue(TickProperty);
    public static void SetTick(BindableObject b, bool v) => b.SetValue(TickProperty, v);

    private static readonly ConditionalWeakTable<Label, StrongBox<long>> LastTick = new();

    private static void OnTickChanged(BindableObject b, object o, object n)
    {
        if (b is not Label label) return;
        label.PropertyChanged -= OnTickLabelChanged;
        if ((bool)n) label.PropertyChanged += OnTickLabelChanged;
    }

    private static void OnTickLabelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Label.TextProperty.PropertyName || sender is not Label label) return;
        if (!MainThread.IsMainThread) { MainThread.BeginInvokeOnMainThread(() => Flash(label)); return; }
        Flash(label);
    }

    private static void Flash(Label label)
    {
        if (!Enabled || !label.IsLoaded) return;
        // Readings that change several times a second would just flicker; one flash per 400 ms.
        var last = LastTick.GetOrCreateValue(label);
        long now = Environment.TickCount64;
        if (now - last.Value < 400) return;
        last.Value = now;
        label.AbortAnimation("FadeTo");
        label.Opacity = 0.55;
        _ = label.FadeToAsync(1, 260, Easing.CubicOut);
    }

    // ------------------------------------------------------------------ Page entrance

    public static readonly BindableProperty PageEntranceProperty =
        BindableProperty.CreateAttached("PageEntrance", typeof(bool), typeof(Fx), false, propertyChanged: OnPageEntranceChanged);

    public static bool GetPageEntrance(BindableObject b) => (bool)b.GetValue(PageEntranceProperty);
    public static void SetPageEntrance(BindableObject b, bool v) => b.SetValue(PageEntranceProperty, v);

    private static void OnPageEntranceChanged(BindableObject b, object o, object n)
    {
        if (b is not ContentPage page) return;
        page.Appearing -= OnPageAppearing;
        if ((bool)n) page.Appearing += OnPageAppearing;
    }

    private static async void OnPageAppearing(object? sender, EventArgs e)
    {
        if (!Enabled || sender is not ContentPage { Content: View content }) return;
        content.Opacity = 0;
        content.TranslationY = 18;
        try
        {
            await Task.WhenAll(
                content.FadeToAsync(1, 280, Easing.CubicOut),
                content.TranslateToAsync(0, 0, 340, Easing.CubicOut));
        }
        catch
        {
            content.Opacity = 1;
            content.TranslationY = 0;
        }
    }

    // ------------------------------------------------------------------ Glow

    public static readonly BindableProperty GlowColorProperty =
        BindableProperty.CreateAttached("GlowColor", typeof(Color), typeof(Fx), null, propertyChanged: OnGlowChanged);

    public static Color? GetGlowColor(BindableObject b) => (Color?)b.GetValue(GlowColorProperty);
    public static void SetGlowColor(BindableObject b, Color? v) => b.SetValue(GlowColorProperty, v);

    /// <summary>Glow strength 0..1 (default 0.55). Pulsing glows breathe up to this.</summary>
    public static readonly BindableProperty GlowOpacityProperty =
        BindableProperty.CreateAttached("GlowOpacity", typeof(double), typeof(Fx), 0.55, propertyChanged: OnGlowChanged);

    public static double GetGlowOpacity(BindableObject b) => (double)b.GetValue(GlowOpacityProperty);
    public static void SetGlowOpacity(BindableObject b, double v) => b.SetValue(GlowOpacityProperty, v);

    public static readonly BindableProperty GlowPulseProperty =
        BindableProperty.CreateAttached("GlowPulse", typeof(bool), typeof(Fx), false, propertyChanged: OnGlowChanged);

    public static bool GetGlowPulse(BindableObject b) => (bool)b.GetValue(GlowPulseProperty);
    public static void SetGlowPulse(BindableObject b, bool v) => b.SetValue(GlowPulseProperty, v);

    private static void OnGlowChanged(BindableObject b, object o, object n)
    {
        if (b is not VisualElement v) return;
        v.AbortAnimation(GlowAnim);

        var color = GetGlowColor(v);
        if (color == null || color.Alpha <= 0.01f)
        {
            v.Shadow = null!;
            return;
        }

        var shadow = new Shadow
        {
            Brush = new SolidColorBrush(color),
            Offset = new Point(0, 0),
            Radius = 16,
            Opacity = (float)GetGlowOpacity(v),
        };
        v.Shadow = shadow;

        if (!GetGlowPulse(v) || !Enabled) { Track(v, GlowAnim, null, () => { }); return; }
        Track(v, GlowAnim, () =>
        {
            if (v.Shadow != shadow) return;
            double top = Math.Min(1.0, GetGlowOpacity(v) * 1.5);
            var breathe = new Animation
            {
                { 0.0, 0.5, new Animation(x => shadow.Opacity = (float)x, top * 0.3, top, Easing.SinInOut) },
                { 0.5, 1.0, new Animation(x => shadow.Opacity = (float)x, top, top * 0.3, Easing.SinInOut) },
            };
            breathe.Commit(v, GlowAnim, length: 1800, repeat: () => true);
        }, () => v.AbortAnimation(GlowAnim));
    }

    // ------------------------------------------------------------------ Pulse while a condition holds

    public static readonly BindableProperty PulseWhenProperty =
        BindableProperty.CreateAttached("PulseWhen", typeof(bool), typeof(Fx), false, propertyChanged: OnPulseWhenChanged);

    public static bool GetPulseWhen(BindableObject b) => (bool)b.GetValue(PulseWhenProperty);
    public static void SetPulseWhen(BindableObject b, bool v) => b.SetValue(PulseWhenProperty, v);

    /// <summary>How hard it throbs: 1.0 = default (6% scale), 0.5 = subtle.</summary>
    public static readonly BindableProperty PulseStrengthProperty =
        BindableProperty.CreateAttached("PulseStrength", typeof(double), typeof(Fx), 1.0);

    public static double GetPulseStrength(BindableObject b) => (double)b.GetValue(PulseStrengthProperty);
    public static void SetPulseStrength(BindableObject b, double v) => b.SetValue(PulseStrengthProperty, v);

    private static void OnPulseWhenChanged(BindableObject b, object o, object n)
    {
        if (b is not VisualElement v) return;
        v.AbortAnimation(PulseAnim);
        v.Scale = 1;
        v.Opacity = 1;
        if (!(bool)n || !Enabled) { Track(v, PulseAnim, null, () => { }); return; }

        Track(v, PulseAnim, () =>
        {
            if (!GetPulseWhen(v)) return;
            double s = 1 + 0.06 * GetPulseStrength(v);
            double fade = 1 - 0.25 * GetPulseStrength(v);
            var pulse = new Animation
            {
                { 0.0, 0.5, new Animation(x => v.Scale = x, 1.0, s, Easing.SinInOut) },
                { 0.5, 1.0, new Animation(x => v.Scale = x, s, 1.0, Easing.SinInOut) },
                { 0.0, 0.5, new Animation(x => v.Opacity = x, 1.0, fade, Easing.SinInOut) },
                { 0.5, 1.0, new Animation(x => v.Opacity = x, fade, 1.0, Easing.SinInOut) },
            };
            pulse.Commit(v, PulseAnim, length: 1100, repeat: () => GetPulseWhen(v),
                finished: (_, _) => { v.Scale = 1; v.Opacity = 1; });
        }, () => { v.AbortAnimation(PulseAnim); v.Scale = 1; v.Opacity = 1; });
    }

    // ------------------------------------------------------------------ Float (icons)

    public static readonly BindableProperty FloatProperty =
        BindableProperty.CreateAttached("Float", typeof(bool), typeof(Fx), false, propertyChanged: OnFloatChanged);

    public static bool GetFloat(BindableObject b) => (bool)b.GetValue(FloatProperty);
    public static void SetFloat(BindableObject b, bool v) => b.SetValue(FloatProperty, v);

    private static void OnFloatChanged(BindableObject b, object o, object n)
    {
        if (b is not VisualElement v) return;
        v.AbortAnimation(FloatAnim);
        v.TranslationY = 0;
        if (!(bool)n || !Enabled) { Track(v, FloatAnim, null, () => { }); return; }

        Track(v, FloatAnim, () =>
        {
            if (!GetFloat(v)) return;
            // Random phase so a row of icons doesn't bob in lockstep.
            uint period = (uint)Random.Shared.Next(2400, 3200);
            var drift = new Animation
            {
                { 0.0, 0.5, new Animation(x => v.TranslationY = x, 0, -3.5, Easing.SinInOut) },
                { 0.5, 1.0, new Animation(x => v.TranslationY = x, -3.5, 0, Easing.SinInOut) },
            };
            drift.Commit(v, FloatAnim, length: period, repeat: () => GetFloat(v),
                finished: (_, _) => v.TranslationY = 0);
        }, () => { v.AbortAnimation(FloatAnim); v.TranslationY = 0; });
    }

    // ------------------------------------------------------------------ Spin (busy icons)

    public static readonly BindableProperty SpinProperty =
        BindableProperty.CreateAttached("Spin", typeof(bool), typeof(Fx), false, propertyChanged: OnSpinChanged);

    public static bool GetSpin(BindableObject b) => (bool)b.GetValue(SpinProperty);
    public static void SetSpin(BindableObject b, bool v) => b.SetValue(SpinProperty, v);

    private static void OnSpinChanged(BindableObject b, object o, object n)
    {
        if (b is not VisualElement v) return;
        v.AbortAnimation(SpinAnim);
        v.Rotation = 0;
        if (!(bool)n || !Enabled) { Track(v, SpinAnim, null, () => { }); return; }

        Track(v, SpinAnim, () =>
        {
            if (!GetSpin(v)) return;
            new Animation(x => v.Rotation = x, 0, 360)
                .Commit(v, SpinAnim, length: 900, repeat: () => GetSpin(v), finished: (_, _) => v.Rotation = 0);
        }, () => { v.AbortAnimation(SpinAnim); v.Rotation = 0; });
    }

    // ------------------------------------------------------------------ Helpers

    private static readonly ConditionalWeakTable<VisualElement, Dictionary<string, (EventHandler Loaded, EventHandler Unloaded)>> Hooks = new();

    /// <summary>
    /// Runs <paramref name="start"/> whenever the element is on screen (now, and each time it
    /// loads again, e.g. coming back to a page) and <paramref name="stop"/> when it leaves.
    /// A null start just removes any earlier hook for this effect.
    /// </summary>
    private static void Track(VisualElement v, string key, Action? start, Action stop)
    {
        var map = Hooks.GetOrCreateValue(v);
        if (map.TryGetValue(key, out var old))
        {
            v.Loaded -= old.Loaded;
            v.Unloaded -= old.Unloaded;
            map.Remove(key);
        }
        if (start == null) return;

        EventHandler loaded = (_, _) => start();
        EventHandler unloaded = (_, _) => stop();
        v.Loaded += loaded;
        v.Unloaded += unloaded;
        map[key] = (loaded, unloaded);

        if (v.IsLoaded) start();
    }
}
