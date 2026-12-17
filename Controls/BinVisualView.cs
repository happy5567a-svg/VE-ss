using GTScan.Services;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// Read-only picture of a bin: either a colour map of the whole file (fill, text and code/data
/// read differently at a glance) or a found table drawn as a heatmap. Drawing only — it never
/// changes the bytes.
/// </summary>
public sealed class BinVisualView : GraphicsView, IDrawable
{
    private enum Mode { None, FileMap, Heatmap }
    private Mode _mode = Mode.None;

    // File-map: a downsampled grid of classified colours.
    private Color[]? _cells;
    private int _cols, _rows, _block;
    private IReadOnlyList<(int Offset, int Length, string Kind)>? _markers;

    // Heatmap: the table's values and range.
    private int[]? _vals;
    private int _tCols, _tRows, _min, _max;
    private string _caption = "";

    public BinVisualView()
    {
        Drawable = this;
        BackgroundColor = Colors.Transparent;
        HeightRequest = 320;
    }

    public string Caption => _caption;

    /// <summary>Classifies every byte into a colour, downsampled to a grid that fits the screen.</summary>
    public void SetFileMap(byte[] data)
    {
        const int cols = 160;
        int total = data.Length;
        int block = Math.Max(1, (int)Math.Ceiling(total / (double)(cols * 220))); // ~220 rows max
        int samples = (total + block - 1) / block;
        _block = block;
        _cols = cols;
        _rows = (samples + cols - 1) / cols;
        _cells = new Color[_cols * _rows];
        Array.Fill(_cells, Colors.Transparent);

        for (int s = 0; s < samples; s++)
        {
            int start = s * block, end = Math.Min(start + block, total);
            int fill = 0, text = 0, other = 0, sum = 0, n = 0;
            for (int i = start; i < end; i++)
            {
                byte b = data[i];
                if (b is 0x00 or 0xFF) fill++;
                else if (b is >= 32 and < 127) text++;
                else other++;
                sum += b; n++;
            }
            Color c;
            if (n == 0) c = Colors.Transparent;
            else if (fill * 2 >= n) c = Color.FromRgb(18, 20, 26);                 // mostly fill
            else if (text >= other) c = Color.FromRgb(40, 110, 220);               // mostly text
            else c = Heat(sum / (double)n / 255.0);                                // data/code by average
            _cells[s] = c;
        }
        _caption = $"File map · {total:N0} bytes, each cell ≈ {block} bytes. Dark = 00/FF fill, blue = text, warm = data/code.";
        _mode = Mode.FileMap;
        Invalidate();
    }

    /// <summary>Known points to mark on the file map: tables, VIN, part numbers, SRAM refs.</summary>
    public void SetMarkers(IReadOnlyList<(int Offset, int Length, string Kind)> markers)
    {
        _markers = markers;
        if (_mode == Mode.FileMap) Invalidate();
    }

    private static Color MarkerColor(string kind) => kind switch
    {
        "table" => Colors.White,
        "vin" => Color.FromRgb(255, 210, 40),
        "part" => Color.FromRgb(40, 230, 220),
        "code" => Color.FromRgb(60, 230, 90),
        "seg" => Color.FromRgb(230, 90, 230),
        _ => Colors.White,
    };

    /// <summary>Draws one found table as a low→high heatmap.</summary>
    public void SetHeatmap(byte[] data, TableHit t)
    {
        _tCols = t.Cols; _tRows = t.Rows;
        _vals = new int[t.Cols * t.Rows];
        _min = int.MaxValue; _max = int.MinValue;
        for (int i = 0; i < _vals.Length; i++)
        {
            int o = t.BodyOffset + i * t.ElemSize;
            int v = t.ElemSize == 1 ? data[o] : t.BigEndian ? data[o] << 8 | data[o + 1] : data[o + 1] << 8 | data[o];
            _vals[i] = v;
            if (v < _min) _min = v;
            if (v > _max) _max = v;
        }
        _caption = $"{t.Cols}×{t.Rows} @ 0x{t.BodyOffset:X6} · {t.Guess}  (low blue → high red; range {_min}–{_max})";
        _mode = Mode.Heatmap;
        Invalidate();
    }

    public void Draw(ICanvas canvas, RectF rect)
    {
        canvas.Antialias = false;
        if (_mode == Mode.FileMap && _cells is not null) DrawFileMap(canvas, rect);
        else if (_mode == Mode.Heatmap && _vals is not null) DrawHeatmap(canvas, rect);
    }

    private void DrawFileMap(ICanvas canvas, RectF rect)
    {
        float cw = rect.Width / _cols;
        float ch = Math.Max(1.5f, cw);
        for (int r = 0; r < _rows; r++)
            for (int c = 0; c < _cols; c++)
            {
                var col = _cells![r * _cols + c];
                if (col.Alpha == 0) continue;
                canvas.FillColor = col;
                canvas.FillRectangle(c * cw, r * ch, cw + 0.6f, ch + 0.6f);
            }

        // Overlay the known points.
        if (_markers is not null && _block > 0)
            foreach (var (offset, _, kind) in _markers)
            {
                int sample = offset / _block;
                int r = sample / _cols, c = sample % _cols;
                if (r >= _rows) continue;
                float x = c * cw, y = r * ch;
                canvas.StrokeColor = MarkerColor(kind);
                canvas.StrokeSize = 1.5f;
                float s = Math.Max(cw, ch) + 3f;
                canvas.DrawRectangle(x - 1.5f, y - 1.5f, s, s);
            }
        HeightRequest = Math.Max(120, _rows * ch + 4);
    }

    private void DrawHeatmap(ICanvas canvas, RectF rect)
    {
        float cw = rect.Width / _tCols;
        float ch = Math.Min(cw, 26f);
        double span = Math.Max(1, _max - _min);
        for (int r = 0; r < _tRows; r++)
            for (int c = 0; c < _tCols; c++)
            {
                int v = _vals![r * _tCols + c];
                canvas.FillColor = Heat((v - _min) / span);
                canvas.FillRectangle(c * cw, r * ch, cw + 0.6f, ch + 0.6f);
            }
        HeightRequest = Math.Max(120, _tRows * ch + 4);
    }

    // Blue (low) → cyan → green → yellow → red (high).
    private static Color Heat(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double r = Math.Clamp(1.5 - Math.Abs(4 * t - 3), 0, 1);
        double g = Math.Clamp(1.5 - Math.Abs(4 * t - 2), 0, 1);
        double b = Math.Clamp(1.5 - Math.Abs(4 * t - 1), 0, 1);
        return Color.FromRgb((float)r, (float)g, (float)b);
    }
}
