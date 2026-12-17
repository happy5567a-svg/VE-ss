using System.Runtime.CompilerServices;
using GTScan.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Devices;

namespace GTScan.Behaviors;

/// <summary>
/// tiles2: hold a view about 450 ms to run an action (the home tiles' quick-action menu).
/// On Android it listens to the same touch stream MAUI's own tap uses, next to it and without
/// consuming anything, so a normal tap still works. Moving the finger past the touch slop, lifting it,
/// a second finger, or a parent taking the touch (a scroll sends Cancel) stops it.
/// After a hold has fired, <see cref="TakeFired"/> tells the view's tap handler to ignore the release.
/// </summary>
public static class LongPress
{
    public const int DelayMs = 450;

    private sealed class State
    {
        public Action? Act;
        public int Gen;
        public bool Fired;
        public float X, Y;
#if ANDROID
        public Android.Views.View? Platform;
        public EventHandler<Android.Views.View.TouchEventArgs>? Handler;
#endif
    }

    private static readonly ConditionalWeakTable<View, State> States = new();

    public static void Attach(View view, Action onHold)
    {
        var st = States.GetOrCreateValue(view);
        st.Act = onHold;
        view.HandlerChanging += (_, _) => Unhook(st);
        view.HandlerChanged += (_, _) => Hook(view, st);
        if (view.Handler is not null) Hook(view, st);
    }

    /// <summary>True once after a hold fired on this view (the tap that ends the hold is then ignored).</summary>
    public static bool TakeFired(View view)
    {
        if (!States.TryGetValue(view, out var st) || !st.Fired) return false;
        st.Fired = false;
        return true;
    }

    private static void Fire(View view, State st, int gen)
    {
        if (st.Gen != gen || !view.IsVisible) return;
        st.Gen++;
        st.Fired = true;
        if (AppSettings.Haptics)
        {
            try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); }
            catch { /* no vibrator, or the permission is missing */ }
        }
        try { st.Act?.Invoke(); }
        catch { /* display only */ }
    }

#if ANDROID
    private static void Hook(View view, State st)
    {
        Unhook(st);
        // The same platform view MAUI puts its gesture listener on (the wrapper when there is one).
        var handler = view.Handler as IViewHandler;
        if ((handler?.ContainerView ?? handler?.PlatformView) is not Android.Views.View av) return;
        int slop = av.Context is { } ctx ? Android.Views.ViewConfiguration.Get(ctx)?.ScaledTouchSlop ?? 24 : 24;
        EventHandler<Android.Views.View.TouchEventArgs> h = (_, e) => { if (e.Event is { } ev) OnTouch(view, st, ev, slop); };
        av.Touch += h;
        st.Platform = av;
        st.Handler = h;
    }

    private static void Unhook(State st)
    {
        st.Gen++;
        if (st.Platform is { } av && st.Handler is { } h)
        {
            try { av.Touch -= h; } catch { /* view already gone */ }
        }
        st.Platform = null;
        st.Handler = null;
    }

    // Never sets e.Handled: MAUI's own listener decides that.
    private static void OnTouch(View view, State st, Android.Views.MotionEvent ev, int slop)
    {
        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                st.Fired = false;
                // Screen coordinates: the press-down scale of the tile doesn't move them.
                st.X = ev.RawX;
                st.Y = ev.RawY;
                int gen = ++st.Gen;
                view.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(DelayMs), () => Fire(view, st, gen));
                break;
            case Android.Views.MotionEventActions.Move:
                if (Math.Abs(ev.RawX - st.X) > slop || Math.Abs(ev.RawY - st.Y) > slop) st.Gen++;
                break;
            case Android.Views.MotionEventActions.Up:
            case Android.Views.MotionEventActions.Cancel:
            case Android.Views.MotionEventActions.PointerDown:
                st.Gen++;
                break;
        }
    }
#else
    private static void Hook(View view, State st) { }
    private static void Unhook(State st) => st.Gen++;
#endif
}
