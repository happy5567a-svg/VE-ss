using System.Globalization;

namespace GTScan.Core.DashSkin;

/// <summary>One action from a screen's .ini: what tapping (or running) an object does.</summary>
public sealed record DashAction(string Id, string Action, string Target, string Value);

/// <summary>
/// Runs a skin's button actions the way DashCommand does: switch screen, set or cycle a state,
/// show/hide an object, run a list of other actions, and the trip/fill-up commands (the ppe_* values).
/// Keeps which state each switchable object is in and which objects were shown or hidden.
/// </summary>
public sealed class DashScript
{
    private readonly DashSkinFile _skin;
    private readonly Dictionary<string, string> _state = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _visible = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DashObject> _objects = new(StringComparer.OrdinalIgnoreCase);

    public TripComputer Trips { get; }

    public DashScript(DashSkinFile skin, TripComputer trips)
    {
        _skin = skin;
        Trips = trips;
        foreach (var s in skin.Screens) Index(s.Root);
    }

    private void Index(DashObject o)
    {
        if (o.Text("object_id") is { Length: > 0 } id) _objects.TryAdd(id, o);
        foreach (var c in o.Children) Index(c);
    }

    /// <summary>The state an object shows now (null = the skin's default).</summary>
    public string? StateOf(string id) => _state.TryGetValue(id, out var s) ? s : null;

    /// <summary>Shown/hidden by an action (null = as the skin says).</summary>
    public bool? VisibleOf(string id) => _visible.TryGetValue(id, out var v) ? v : null;

    /// <summary>True when tapping this object does something on this screen.</summary>
    public bool HasAction(string screenId, string id) => Find(screenId, id) is not null;

    private DashAction? Find(string screenId, string id)
    {
        if (_skin.Screen(screenId)?.Actions.TryGetValue(id, out var a) == true) return a;
        foreach (var s in _skin.Screens)
            if (s.Actions.TryGetValue(id, out var b)) return b;
        return null;
    }

    /// <summary>Runs an object's action. Returns the screen to switch to, if the action (or one it runs) switches.</summary>
    public string? Execute(string screenId, string id, int depth = 0)
    {
        if (depth > 8 || Find(screenId, id) is not { } a) return null;
        string val = a.Value.Split('|')[0].Trim();
        switch (a.Action)
        {
            case "SwitchScreen":
                return a.Target;
            case "SetState":
                _state[a.Target] = val;
                return null;
            case "CycleState":
                Cycle(a.Target);
                return null;
            case "ShowObject":
                _visible[a.Target] = true;
                return null;
            case "HideObject":
                _visible[a.Target] = false;
                return null;
            case "ExecuteMultipleObjectActions":
                string? go = null;
                foreach (var part in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    go = Execute(screenId, part, depth + 1) ?? go;
                return go;
            case "SetPidStateDataValue":
            case "SetScriptPidStateDataValue":
                SetValue(a.Target, val);
                return null;
            case "ClearScriptPidStateDataValues":
                Clear(a.Target);
                return null;
            default:
                return null;
        }
    }

    private void Cycle(string id)
    {
        if (!_objects.TryGetValue(id, out var o)) return;
        var states = o.Children.Select(k => k.Text("state_id")).Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (states.Count == 0) return;
        string cur = StateOf(id) ?? o.Text("default_state") ?? states[0]!;
        int i = states.IndexOf(cur);
        _state[id] = states[(i + 1) % states.Count]!;
    }

    private void SetValue(string target, string val)
    {
        bool relative = val.StartsWith('+') || val.StartsWith('-');
        double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double n);
        switch (target.ToLowerInvariant())
        {
            case "ppe_fillup_status":
                Trips.FillupStatus = (int)n;
                if ((int)n == 2) Trips.CommitFillup();
                break;
            case "ppe_fuel_adjustment":
                Trips.FuelAdjust = Math.Clamp(relative ? Trips.FuelAdjust + n : n, -0.9, 2.0);
                break;
            case "ppe_fuel_price_adjust":
                Trips.PriceAdjust = relative ? Trips.PriceAdjust + n : n;
                break;
            case "ppe_trip_fillup_count":
                Trips.CountFillup();
                break;
        }
    }

    private void Clear(string target)
    {
        switch (target.ToLowerInvariant())
        {
            case "ppe_trip_a": Trips.Reset("A"); break;
            case "ppe_trip_b": Trips.Reset("B"); break;
            case "ppe_trip_reset": Trips.ResetAll(); break;
            case "ppe_trip_fillup": Trips.Reset("F"); break;
            case "ppe_fuel_consumption":
            case "ppe_avg_fuel_consumption": Trips.ResetFuelConsumption(); break;
        }
        Trips.Save();
    }
}
