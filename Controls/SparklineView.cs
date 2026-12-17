using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// A lightweight scrolling line graph for one live parameter. Draws with
/// Microsoft.Maui.Graphics (same engine as RadialGaugeView), so it adds no
/// dependency. Bind <see cref="Points"/> to a rolling buffer of recent values;
/// the newest sample is on the right.
/// </summary>
public class SparklineView : ContentView
{
    public static readonly BindableProperty PointsProperty =
        BindableProperty.Create(nameof(Points), typeof(IReadOnlyList<float>), typeof(SparklineView), null,
            propertyChanged: Redraw);

    public static readonly BindableProperty MinValueProperty =
        BindableProperty.Create(nameof(MinValue), typeof(double), typeof(SparklineView), 0.0, propertyChanged: Redraw);

    public static readonly BindableProperty MaxValueProperty =
        BindableProperty.Create(nameof(MaxValue), typeof(double), typeof(SparklineView), 100.0, propertyChanged: Redraw);

    public static readonly BindableProperty LineColorProperty =
        BindableProperty.Create(nameof(LineColor), typeof(Color), typeof(SparklineView), Color.FromArgb("#2F6BFF"), propertyChanged: Redraw);

    public IReadOnlyList<float>? Points
    {
        get => (IReadOnlyList<float>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double MinValue
    {
        get => (double)GetValue(MinValueProperty);
        set => SetValue(MinValueProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    public Color LineColor
    {
        get => (Color)GetValue(LineColorProperty);
        set => SetValue(LineColorProperty, value);
    }

    private readonly GraphicsView _graphicsView;

    public SparklineView()
    {
        _graphicsView = new GraphicsView
        {
            Drawable = new SparkDrawable(this),
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };
        Content = _graphicsView;
        HeightRequest = 72;
    }

    private static void Redraw(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is SparklineView v)
            v._graphicsView.Invalidate();
    }

    private sealed class SparkDrawable : IDrawable
    {
        private readonly SparklineView _owner;
        public SparkDrawable(SparklineView owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.Antialias = true;

            float w = rect.Width, h = rect.Height;
            if (w < 8 || h < 8) return;

            // Baseline grid
            canvas.StrokeColor = Color.FromArgb("#252C3D");
            canvas.StrokeSize = 1f;
            canvas.DrawLine(0, h / 2f, w, h / 2f);

            var pts = _owner.Points;
            if (pts == null || pts.Count < 2) return;

            double min = _owner.MinValue, max = _owner.MaxValue;
            double range = max - min;
            if (range <= 0) range = 1;

            int n = pts.Count;
            float stepX = w / (n - 1);
            float pad = 4f;
            float usable = h - pad * 2;

            float X(int i) => i * stepX;
            float Y(float val)
            {
                double norm = (Math.Clamp(val, min, max) - min) / range;
                return h - pad - (float)(norm * usable);
            }

            // Filled area under the line
            var fill = new PathF();
            fill.MoveTo(X(0), h);
            for (int i = 0; i < n; i++)
                fill.LineTo(X(i), Y(pts[i]));
            fill.LineTo(X(n - 1), h);
            fill.Close();
            canvas.FillColor = _owner.LineColor.WithAlpha(0.14f);
            canvas.FillPath(fill);

            // The line itself
            var line = new PathF();
            line.MoveTo(X(0), Y(pts[0]));
            for (int i = 1; i < n; i++)
                line.LineTo(X(i), Y(pts[i]));
            canvas.StrokeColor = _owner.LineColor;
            canvas.StrokeSize = 2f;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawPath(line);

            // Leading dot on the newest sample
            float lastX = X(n - 1), lastY = Y(pts[n - 1]);
            canvas.FillColor = _owner.LineColor;
            canvas.FillCircle(lastX, lastY, 3f);
        }
    }
}
