using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Storage;

namespace GTScan.Controls;

/// <summary>What a row's status badge means; each has its own calm colour.</summary>
public enum RowTone { Good, Next, Warn, Info, Off, Bad }

/// <summary>
/// nav19 (15 Dec 2026): one folded row, as in the programming mockup. Icon · small label · title · one status
/// line · colour-coded badge · chevron. Tapping the row opens its body (one row open at a time in a group);
/// tapping the icon opens an icon picker. Icons come from the app's own pack (<see cref="ArtIcon"/>, so they
/// follow Settings → Icon style). Your own picture for a row: Resources/Raw/icons/&lt;key&gt;.png — when that
/// file is in the app it is the row's default. A picked icon is remembered per row.
/// </summary>
public sealed class FoldRow : ContentView
{
    /// <summary>Pack pictures offered in the picker (names as <see cref="ArtPacks"/> knows them).</summary>
    public static readonly string[] PickerArt =
    {
        "ecm", "programming", "flashing", "ecu_flash", "bin_file", "bin_tools", "eeprom", "chip", "kernel", "hex_editor",
        "maps", "performance_maps", "fueling_tables", "timing_maps", "engine", "diagnostics", "services", "maintenance",
        "toolbox", "workshop", "security", "shield", "calculator", "battery", "logger", "settings", "transmission", "network",
    };

    // Calm status colours (no neon); "Next" uses the theme accent.
    private static readonly Color GoodC = Color.FromArgb("#86BFA0"), WarnC = Color.FromArgb("#CDAE78"),
        InfoC = Color.FromArgb("#8FB1D9"), OffC = Color.FromArgb("#8A9099"), BadC = Color.FromArgb("#E07383");

    public static Color ToneColour(RowTone t) => t switch
    {
        RowTone.Good => GoodC, RowTone.Warn => WarnC, RowTone.Info => InfoC, RowTone.Bad => BadC,
        RowTone.Next => UiKit.Cyan, _ => OffC,
    };

    private readonly string _key, _defaultArt;
    private readonly Border _frame, _disc, _badgeBox;
    private readonly Grid _iconHost = new() { WidthRequest = 40, HeightRequest = 40, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Label _kicker = new() { FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = UiKit.Muted, CharacterSpacing = 0.6, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    // nav21: bold italic white like the headings, without the drop shadow: Android redraws a label's shadow bitmap on
    // every change, and rows update their status often.
    private readonly Label _title = new() { FontSize = 18, FontAttributes = FontAttributes.Bold | FontAttributes.Italic, TextColor = Colors.White, CharacterSpacing = 0.3, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _sub = new() { FontSize = 12, TextColor = UiKit.Text2, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _badge = new() { FontSize = 10, FontAttributes = FontAttributes.Bold, MaxLines = 1 };
    private readonly Label _chev = new() { Text = "▾", FontSize = 14, TextColor = UiKit.Muted, VerticalOptions = LayoutOptions.Center };
    private readonly VerticalStackLayout _picker = new() { Spacing = 8, IsVisible = false, Padding = new Thickness(12, 0, 12, 12) };
    private readonly ContentView _bodyHost = new() { IsVisible = false, Padding = new Thickness(14, 0, 14, 14) };
    private byte[]? _ownIcon;
    private bool _current;
    private bool _pickerBuilt;   // nav21: the picker is built the first time it is opened, not with the page
    private string? _picked;
    private bool _pickedRead;
    private ArtIcon? _art;
    private string? _subText, _badgeText;
    private RowTone _badgeTone;

    // nav21: "is there a Resources/Raw/icons/<key>.png?" is asked once per key per app run, not on every page open.
    private static readonly Dictionary<string, Task<byte[]?>> OwnIcons = new();

    /// <summary>What shows when the row is open.</summary>
    public VerticalStackLayout Body { get; } = new() { Spacing = 10 };

    /// <summary>Rows that open one at a time (opening one closes the others).</summary>
    public List<FoldRow>? Group { get; set; }

    public bool IsOpen => _bodyHost.IsVisible;

    /// <summary>Raised after the row opens or closes (the hub uses it to give the open row its height).</summary>
    public event Action<FoldRow>? Toggled;

    public FoldRow(string key, string defaultArt, string kicker, string title)
    {
        _key = key;
        _defaultArt = defaultArt;
        _kicker.Text = kicker.ToUpperInvariant();
        _kicker.IsVisible = kicker.Length > 0;
        _title.Text = title;
        _sub.IsVisible = false;

        _disc = new Border
        {
            WidthRequest = 52, HeightRequest = 52, StrokeShape = new RoundRectangle { CornerRadius = 26 }, StrokeThickness = 1.5,
            Stroke = UiKit.Edge, BackgroundColor = UiKit.Card2, Padding = 0, VerticalOptions = LayoutOptions.Center, Content = _iconHost,
        };
        _disc.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(TogglePicker) });
        SemanticProperties.SetDescription(_disc, "Change the icon for " + title);

        _badgeBox = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 8 }, StrokeThickness = 1, Padding = new Thickness(7, 3),
            VerticalOptions = LayoutOptions.Center, Content = _badge, IsVisible = false,
        };

        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { _kicker, _title, _sub } };
        var tapArea = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) }, ColumnSpacing = 8,
            BackgroundColor = Colors.Transparent,
        };
        tapArea.Add(text, 0, 0);
        tapArea.Add(_badgeBox, 1, 0);
        tapArea.Add(_chev, 2, 0);
        tapArea.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => Open(!IsOpen)) });

        var head = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 12,
            Padding = new Thickness(12, 10), MinimumHeightRequest = 64,
        };
        head.Add(_disc, 0, 0);
        head.Add(tapArea, 1, 0);

        _bodyHost.Content = Body;

        var stack = new Grid
        {
            RowDefinitions = { new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto) },
        };
        stack.Add(head, 0, 0);
        stack.Add(_picker, 0, 1);
        stack.Add(_bodyHost, 0, 2);

        _frame = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 14 }, Stroke = UiKit.Edge, StrokeThickness = 1,
            BackgroundColor = UiKit.Card, Padding = 0, Content = stack,
        };
        Content = _frame;
        ShowIcon();
        _ = LoadOwnIconAsync();
    }

    // ---------------------------------------------------------------- public look

    public string Title { set { if (_title.Text != value) _title.Text = value; } }

    public string Kicker { set { _kicker.Text = (value ?? "").ToUpperInvariant(); _kicker.IsVisible = !string.IsNullOrEmpty(value); } }

    /// <summary>One status line under the title (blank hides it).</summary>
    public string? Sub
    {
        set
        {
            value ??= "";
            if (value == _subText) return;   // nav21: rows are refreshed often; only touch the label when it changes
            _subText = value;
            _sub.Text = value;
            _sub.IsVisible = !string.IsNullOrWhiteSpace(value);
        }
    }

    public void Badge(string? text, RowTone tone)
    {
        if (text == _badgeText && tone == _badgeTone && _badgeText is not null) return;   // nav21: unchanged
        _badgeText = text;
        _badgeTone = tone;
        _badgeBox.IsVisible = !string.IsNullOrEmpty(text);
        if (!_badgeBox.IsVisible) return;
        var c = ToneColour(tone);
        _badge.Text = text;
        _badge.TextColor = c;
        _badgeBox.Stroke = c.WithAlpha(0.7f);
        _badgeBox.BackgroundColor = c.WithAlpha(0.12f);
    }

    /// <summary>The row to do now: accent edge.</summary>
    public bool Current
    {
        get => _current;
        set { if (_current == value) return; _current = value; Restroke(); }
    }

    public void Open(bool on)
    {
        if (on && Group is not null)
            foreach (var r in Group) if (r != this && (r.IsOpen || r._picker.IsVisible)) r.CloseAll();
        _picker.IsVisible = false;
        _bodyHost.IsVisible = on;
        _chev.Text = on ? "▴" : "▾";
        Restroke();
        Toggled?.Invoke(this);
    }

    private void CloseAll()
    {
        _picker.IsVisible = false;
        _bodyHost.IsVisible = false;
        _chev.Text = "▾";
        Restroke();
        Toggled?.Invoke(this);
    }

    private void Restroke()
    {
        bool lit = _current || IsOpen || _picker.IsVisible;
        _frame.Stroke = lit ? UiKit.Cyan : UiKit.Edge;
        _frame.StrokeThickness = lit ? 1.5 : 1;
        _disc.Stroke = lit ? UiKit.Cyan.WithAlpha(0.8f) : UiKit.Edge;
    }

    // ---------------------------------------------------------------- icons

    private string PrefKey => "foldicon." + _key;

    /// <summary>The picked pack picture, or null for the row's default.</summary>
    private string? Picked
    {
        get
        {
            if (_pickedRead) return _picked;
            _pickedRead = true;
            try { var v = Preferences.Default.Get(PrefKey, ""); _picked = v.Length > 0 ? v : null; } catch { _picked = null; }
            return _picked;
        }
        set
        {
            _picked = value; _pickedRead = true;
            try { if (value is null) Preferences.Default.Remove(PrefKey); else Preferences.Default.Set(PrefKey, value); } catch { }
        }
    }

    private void ShowIcon()
    {
        var pick = Picked;
        if (pick is null && _ownIcon is { } bytes)
        {
            _iconHost.Children.Clear();
            _art = null;
            _iconHost.Add(new Image { Source = ImageSource.FromStream(() => new MemoryStream(bytes)), Aspect = Aspect.AspectFit, InputTransparent = true });
            return;
        }
        string art = pick ?? _defaultArt;
        if (_art is not null) { if (_art.Art != art) _art.Art = art; return; }   // nav21: reuse the one picture view
        _iconHost.Children.Clear();
        _art = new ArtIcon(art, 40);
        _iconHost.Add(_art);
    }

    /// <summary>Your own picture: Resources/Raw/icons/&lt;key&gt;.png (packed as icons/&lt;key&gt;.png).</summary>
    private async Task LoadOwnIconAsync()
    {
        Task<byte[]?> task;
        lock (OwnIcons)
        {
            if (OwnIcons.TryGetValue(_key, out var known)) task = known;
            else { task = FindOwnIconAsync(_key); OwnIcons[_key] = task; }
        }
        byte[]? bytes;
        try { bytes = await task; } catch { bytes = null; }
        if (bytes is null) return;
        _ownIcon = bytes;
        MainThread.BeginInvokeOnMainThread(() => { ShowIcon(); if (_pickerBuilt) BuildPicker(); });
    }

    private static async Task<byte[]?> FindOwnIconAsync(string key)
    {
        foreach (var name in new[] { $"icons/{key}.png", $"icons\\{key}.png" })
        {
            try
            {
                if (!await FileSystem.AppPackageFileExistsAsync(name)) continue;
                using var s = await FileSystem.OpenAppPackageFileAsync(name);
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                return ms.ToArray();
            }
            catch { }
        }
        return null;
    }

    private void TogglePicker()
    {
        bool show = !_picker.IsVisible;
        if (show && !_pickerBuilt) BuildPicker();
        if (show && Group is not null)
            foreach (var r in Group) if (r != this && (r.IsOpen || r._picker.IsVisible)) r.CloseAll();
        _bodyHost.IsVisible = false;
        _chev.Text = "▾";
        _picker.IsVisible = show;
        Restroke();
        Toggled?.Invoke(this);
    }

    private void BuildPicker()
    {
        _pickerBuilt = true;
        _picker.Children.Clear();
        _picker.Add(new Label { Text = "Pick an icon", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = UiKit.Text2 });
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        const int cols = 7;
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        string current = Picked ?? (_ownIcon is not null ? "" : _defaultArt);
        for (int i = 0; i < PickerArt.Length; i++)
        {
            if (i % cols == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            string art = PickerArt[i];
            var cell = new Border
            {
                HeightRequest = 46, StrokeShape = new RoundRectangle { CornerRadius = 10 }, StrokeThickness = 1,
                Stroke = art == current ? UiKit.Cyan : UiKit.Edge, BackgroundColor = UiKit.Card2, Padding = 4,
                Content = new ArtIcon(art, 34),
            };
            SemanticProperties.SetDescription(cell, art.Replace('_', ' '));
            cell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => { Picked = art; ShowIcon(); BuildPicker(); TogglePicker(); }) });
            grid.Add(cell, i % cols, i / cols);
        }
        _picker.Add(grid);
        var reset = new Button
        {
            Text = "Use default", FontSize = 12, FontAttributes = FontAttributes.Bold, HeightRequest = 38, Padding = new Thickness(12, 0),
            CornerRadius = 10, BackgroundColor = UiKit.Card2, TextColor = UiKit.Text, BorderColor = UiKit.Edge, BorderWidth = 1,
            HorizontalOptions = LayoutOptions.Start,
        };
        reset.Clicked += (_, _) => { Picked = null; ShowIcon(); BuildPicker(); TogglePicker(); };
        _picker.Add(new HorizontalStackLayout
        {
            Spacing = 10,
            Children =
            {
                reset,
                new Label
                {
                    Text = _ownIcon is not null ? $"default: your icons/{_key}.png" : $"your own: Resources/Raw/icons/{_key}.png",
                    FontSize = 11, TextColor = UiKit.Muted, FontFamily = UiKit.MonoFont, VerticalOptions = LayoutOptions.Center,
                    LineBreakMode = LineBreakMode.CharacterWrap,
                },
            },
        });
    }
}
