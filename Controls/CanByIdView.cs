using System.Globalization;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Controls;

/// <summary>
/// The CAN sniffer's "By ID" table: one row per ID per bus (HS-CAN blue, SW-CAN purple), its
/// 8 bytes with the ones that changed in the last 1.5 s in amber, the period in ms, count and
/// age. Drawn by one GraphicsView and refreshed 4 times a second from the sniffer's ID map
/// (no per-frame UI work). Tap a column header to sort; Filter keeps only some IDs.
/// </summary>
public sealed class CanByIdView : ContentView, IDrawable
{
    private const float RowH = 22f, HeadH = 24f, CharW = 7.4f;
    private const int RefreshMs = 250;
    private static readonly Microsoft.Maui.Graphics.Font Mono = new("monospace");
    private static readonly Color HsBlue = Color.FromArgb("#40C4FF");
    private static readonly Color SwPurple = Color.FromArgb("#B388FF");
    private static readonly Color Amber = Color.FromArgb("#FFB300");

    // Column x positions: bus, ID, DLC, 8 bytes, period, count, age.
    private static readonly float[] ColX = { 4, 40, 128, 160, 420, 500, 580, 668 };
    private static readonly string[] Heads = { "BUS", "ID", "DLC", "DATA", "PERIOD", "COUNT", "AGE", "NAME" };

    private sealed class Entry
    {
        public string Bus = "";
        public uint Id;
        public bool Ext;
        public byte[] Data = Array.Empty<byte>();
        public DateTime[] ChangedAt = new DateTime[8];
        public DateTime Last;
        public double PeriodMs;
        public int Count;
    }

    private readonly ICanSnifferService _sniffer;
    private readonly Func<string> _search;
    private readonly Dictionary<(string Bus, uint Id), Entry> _entries = new();
    private readonly GraphicsView _view;
    private readonly Label _summary = UiKit.Hint("");
    private readonly Button _filterBtn;
    private List<Entry> _rows = new();
    private int _sortCol = 1;
    private bool _sortDesc;
    private (uint Lo, uint Hi)[] _filter = Array.Empty<(uint, uint)>();
    private IDispatcherTimer? _timer;

    public CanByIdView(ICanSnifferService sniffer, Func<string> search)
    {
        _sniffer = sniffer;
        _search = search;
        GmlanDecode.Begin();   // re5: load CAN/PID/DID names in the background
        _view = new GraphicsView { Drawable = this, HeightRequest = HeadH, WidthRequest = 980 };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            if (e.GetPosition(_view) is not { } p) return;
            if (p.Y <= HeadH)
            {
                int col = Array.FindLastIndex(ColX, x => p.X >= x);
                if (col < 0 || col == 3) return;   // the data bytes don't sort
                if (col == _sortCol) _sortDesc = !_sortDesc; else { _sortCol = col; _sortDesc = false; }
                Refresh();
                return;
            }
            int row = (int)((p.Y - HeadH) / RowH);
            if (row >= 0 && row < _rows.Count) _ = ShowDecodeAsync(_rows[row]);
        };
        _view.GestureRecognizers.Add(tap);

        _filterBtn = UiKit.Btn("Filter IDs", async (_, _) => await AskFilterAsync());
        var clear = UiKit.Btn("Clear", (_, _) => { _entries.Clear(); Refresh(); });
        Content = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            RowSpacing = 4,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { _filterBtn, clear, _summary } },
            },
        };
        var scroll = new ScrollView { Content = _view };
        ((Grid)Content).Add(scroll, 0, 1);
        _summary.VerticalOptions = LayoutOptions.Center;

        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IsVisible)) { if (IsVisible) Start(); else Stop(); } };
    }

    private void Start()
    {
        if (_timer is not null || !IsVisible) return;
        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(RefreshMs);
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    private void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    // re6: tap a CAN row to decode it — GMLAN message signals, or the UDS service / DID / DTC meaning.
    private async Task ShowDecodeAsync(Entry e)
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null) return;
        string title = $"0x{(e.Ext ? e.Id.ToString("X8") : e.Id.ToString("X3"))}" + (GmlanDecode.Name(e.Id) is { Length: > 0 } nm ? "  " + nm : "");
        var lines = GmlanDecode.Decode(e.Id, e.Data);
        string body = $"Data: {Convert.ToHexString(e.Data)}\n\n" + (lines.Count > 0 ? string.Join("\n", lines) : "No decode available for this id.");
        await page.DisplayAlert(title, body, "Close");
    }

    private async Task AskFilterAsync()
    {
        var page = Window?.Page;
        if (page is null) return;
        string current = string.Join(", ", _filter.Select(f => f.Lo == f.Hi ? $"{f.Lo:X}" : $"{f.Lo:X}-{f.Hi:X}"));
        string? text = await page.DisplayPromptAsync("Show only these IDs", "Hex IDs or ranges, comma separated, e.g. 0C9, 1E9, 500-5FF. Empty shows all.",
            "Apply", "Cancel", initialValue: current);
        if (text is null) return;
        var list = new List<(uint, uint)>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (uint.TryParse(ends[0].Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lo))
            {
                uint hi = lo;
                if (ends.Length > 1 && !uint.TryParse(ends[1].Replace("0x", "", StringComparison.OrdinalIgnoreCase), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hi)) hi = lo;
                list.Add((Math.Min(lo, hi), Math.Max(lo, hi)));
            }
        }
        _filter = list.ToArray();
        _filterBtn.Text = _filter.Length == 0 ? "Filter IDs" : $"Filter ({_filter.Length})";
        Refresh();
    }

    // Pulls the sniffer's latest frame per ID into this view's per-bus table.
    private void Refresh()
    {
        string bus = _sniffer.CaptureBus == ObdProtocol.GMLAN ? "SW" : "HS";
        var now = DateTime.Now;
        foreach (var f in _sniffer.UniqueFramesMap.Values.ToArray())
        {
            var key = (bus, f.CanId);
            var data = f.Data;
            if (!_entries.TryGetValue(key, out var e))
            {
                if (!_sniffer.IsRunning) continue;
                e = new Entry { Bus = bus, Id = f.CanId, Ext = f.IsExtended, Data = data, Last = f.Timestamp, Count = f.Count };
                _entries[key] = e;
                continue;
            }
            if (f.Timestamp <= e.Last) continue;
            for (int i = 0; i < Math.Min(8, data.Length); i++)
                if (i >= e.Data.Length || e.Data[i] != data[i]) e.ChangedAt[i] = now;
            int frames = Math.Max(1, f.Count - e.Count);
            double ms = (f.Timestamp - e.Last).TotalMilliseconds / frames;
            e.PeriodMs = e.PeriodMs == 0 ? ms : e.PeriodMs * 0.7 + ms * 0.3;
            e.Data = data;
            e.Last = f.Timestamp;
            e.Count = f.Count;
        }

        string q = (_search() ?? "").Trim().ToUpperInvariant();
        IEnumerable<Entry> rows = _entries.Values;
        if (_filter.Length > 0) rows = rows.Where(e => _filter.Any(r => e.Id >= r.Lo && e.Id <= r.Hi));
        if (q.Length > 0) rows = rows.Where(e => (e.Ext ? e.Id.ToString("X8") : e.Id.ToString("X3")).Contains(q) ||
                                              Convert.ToHexString(e.Data).Contains(q.Replace(" ", "")) ||
                                              GmlanDecode.Name(e.Id).ToUpperInvariant().Contains(q));
        rows = _sortCol switch
        {
            0 => rows.OrderBy(e => e.Bus).ThenBy(e => e.Id),
            2 => rows.OrderBy(e => e.Data.Length).ThenBy(e => e.Id),
            4 => rows.OrderBy(e => e.PeriodMs == 0 ? double.MaxValue : e.PeriodMs),
            5 => rows.OrderBy(e => e.Count),
            6 => rows.OrderBy(e => e.Last),
            _ => rows.OrderBy(e => e.Id).ThenBy(e => e.Bus),
        };
        _rows = _sortDesc ? rows.Reverse().ToList() : rows.ToList();
        _summary.Text = $"{_rows.Count} IDs" + (_rows.Count != _entries.Count ? $" of {_entries.Count}" : "") + " · amber = changed in the last 1.5 s";
        double h = HeadH + _rows.Count * RowH + 4;
        if (Math.Abs(_view.HeightRequest - h) > 0.5) _view.HeightRequest = h;
        _view.Invalidate();
    }

    public void Draw(ICanvas canvas, RectF dirty)
    {
        canvas.Font = Mono;
        canvas.FontSize = 11;
        canvas.FillColor = UiKit.Card;
        canvas.FillRectangle(0, 0, 980, HeadH);
        for (int c = 0; c < Heads.Length; c++)
        {
            canvas.FontColor = c == _sortCol ? UiKit.Cyan : UiKit.Text2;
            string head = Heads[c] + (c == _sortCol ? (_sortDesc ? " ▼" : " ▲") : "");
            canvas.DrawString(head, ColX[c], 0, 120, HeadH, HorizontalAlignment.Left, VerticalAlignment.Center);
        }

        var now = DateTime.Now;
        for (int r = 0; r < _rows.Count; r++)
        {
            float y = HeadH + r * RowH;
            if (y + RowH < dirty.Top || y > dirty.Bottom) continue;
            var e = _rows[r];
            bool sw = e.Bus == "SW";
            var busColour = sw ? SwPurple : HsBlue;
            if (r % 2 == 1) { canvas.FillColor = UiKit.Card2; canvas.FillRectangle(0, y, 980, RowH); }

            canvas.FillColor = busColour.WithAlpha(0.22f);
            canvas.FillRoundedRectangle(ColX[0], y + 3, 30, RowH - 6, 3);
            canvas.FontColor = busColour;
            canvas.DrawString(e.Bus, ColX[0], y, 30, RowH, HorizontalAlignment.Center, VerticalAlignment.Center);
            canvas.DrawString(e.Ext ? e.Id.ToString("X8") : e.Id.ToString("X3"), ColX[1], y, 86, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.FontColor = UiKit.Warn;
            canvas.DrawString(e.Data.Length.ToString(CultureInfo.InvariantCulture), ColX[2], y, 30, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);

            for (int i = 0; i < Math.Min(8, e.Data.Length); i++)
            {
                float x = ColX[3] + i * 3 * CharW;
                bool hot = (now - e.ChangedAt[i]).TotalMilliseconds < 1500;
                if (hot)
                {
                    canvas.FillColor = Amber.WithAlpha(0.3f);
                    canvas.FillRectangle(x - 2, y + 2, 2 * CharW + 4, RowH - 4);
                }
                canvas.FontColor = hot ? Amber : UiKit.Text;
                canvas.DrawString(e.Data[i].ToString("X2"), x, y, 2 * CharW + 2, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            }

            canvas.FontColor = UiKit.Good;
            canvas.DrawString(e.PeriodMs <= 0 ? "—" : e.PeriodMs.ToString(e.PeriodMs < 100 ? "0.0" : "0", CultureInfo.InvariantCulture) + " ms", ColX[4], y, 76, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            canvas.FontColor = UiKit.Text;
            canvas.DrawString(e.Count.ToString("N0", CultureInfo.InvariantCulture), ColX[5], y, 76, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            double age = (now - e.Last).TotalSeconds;
            canvas.FontColor = age > 2 ? UiKit.Muted : UiKit.Text2;
            canvas.DrawString(age < 60 ? age.ToString("0.0", CultureInfo.InvariantCulture) + " s" : $"{age / 60:0} min", ColX[6], y, 76, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            // re5: GMLAN message name (from the DBC) or the GMW3110 role of the id.
            string nm = GmlanDecode.Name(e.Id);
            if (nm.Length > 0)
            {
                canvas.FontColor = UiKit.Text2;
                canvas.DrawString(nm.Length > 40 ? nm[..40] : nm, ColX[7], y, 310, RowH, HorizontalAlignment.Left, VerticalAlignment.Center);
            }
        }
    }
}
