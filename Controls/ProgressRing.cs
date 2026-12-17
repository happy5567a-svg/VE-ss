namespace GTScan.Controls;

/// <summary>
/// Instrument-style progress ring: a dim full circle with the done arc in <see cref="RingColour"/> and the
/// percentage in the middle. Set <see cref="Progress"/> (0..1) and it redraws.
/// </summary>
public sealed class ProgressRing : GraphicsView
{
    private readonly RingDrawable _d = new();

    public ProgressRing()
    {
        Drawable = _d;
        HeightRequest = WidthRequest = 170;
        HorizontalOptions = LayoutOptions.Center;
    }

    public double Progress
    {
        get => _d.Value;
        set { _d.Value = Math.Clamp(value, 0, 1); Invalidate(); }
    }

    public Color RingColour
    {
        get => _d.Colour;
        set { _d.Colour = value; Invalidate(); }
    }

    /// <summary>Text under the percentage (e.g. "Writing").</summary>
    public string Caption
    {
        get => _d.Caption;
        set { _d.Caption = value ?? ""; Invalidate(); }
    }

    /// <summary>Small line under the caption (e.g. "860 KB / 2 MB · 0x0D7000").</summary>
    public string Detail
    {
        get => _d.Detail;
        set { _d.Detail = value ?? ""; Invalidate(); }
    }

    private sealed class RingDrawable : IDrawable
    {
        public double Value;
        public Color Colour = Color.FromArgb("#2F6BFF");
        public string Caption = "";
        public string Detail = "";

        public void Draw(ICanvas canvas, RectF r)
        {
            float stroke = 12;
            float size = Math.Min(r.Width, r.Height) - stroke;
            float x = r.Center.X - size / 2, y = r.Center.Y - size / 2;

            canvas.StrokeSize = stroke;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeColor = Color.FromArgb("#1E242C");
            canvas.DrawEllipse(x, y, size, size);

            if (Value > 0)
            {
                canvas.StrokeColor = Colour;
                float sweep = (float)(360 * Value);
                // MAUI arcs run anticlockwise from 3 o'clock; start at 12 and go clockwise.
                canvas.DrawArc(x, y, size, size, 90, 90 - sweep, true, false);
            }

            canvas.FontColor = Colors.White;
            canvas.FontSize = 30;
            canvas.Font = Microsoft.Maui.Graphics.Font.DefaultBold;
            canvas.DrawString($"{Value * 100:0}%", r.X, r.Center.Y - 24, r.Width, 36, HorizontalAlignment.Center, VerticalAlignment.Center);
            if (Caption.Length > 0)
            {
                canvas.FontSize = 12;
                canvas.Font = Microsoft.Maui.Graphics.Font.Default;
                canvas.FontColor = Color.FromArgb("#9AA3B2");
                canvas.DrawString(Caption, r.X, r.Center.Y + 10, r.Width, 18, HorizontalAlignment.Center, VerticalAlignment.Center);
            }
            if (Detail.Length > 0)
            {
                canvas.FontSize = 10;
                canvas.Font = Microsoft.Maui.Graphics.Font.Default;
                canvas.FontColor = Color.FromArgb("#C8D0DC");
                canvas.DrawString(Detail, r.X + 18, r.Center.Y + 28, r.Width - 36, 28, HorizontalAlignment.Center, VerticalAlignment.Top);
            }
        }
    }
}
