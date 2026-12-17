using Microsoft.Maui.Graphics;

namespace GTScan.Controls;

/// <summary>
/// Arc helpers shared by the dial gauges. Angles are degrees from 3 o'clock, increasing
/// clockwise on screen (y-down), the same maths the needles use, so arcs, ticks, needle
/// and peak marker always line up whatever convention the platform's DrawArc uses.
/// </summary>
internal static class GaugeArc
{
    public static PointF Point(float cx, float cy, float r, float deg)
    {
        double a = deg * Math.PI / 180.0;
        return new PointF(cx + (float)(Math.Cos(a) * r), cy + (float)(Math.Sin(a) * r));
    }

    public static void Stroke(ICanvas canvas, float cx, float cy, float r, float fromDeg, float toDeg)
    {
        float span = toDeg - fromDeg;
        if (Math.Abs(span) < 0.2f) return;

        int steps = Math.Max(2, (int)(Math.Abs(span) / 3f));
        var path = new PathF();
        for (int i = 0; i <= steps; i++)
        {
            var p = Point(cx, cy, r, fromDeg + span * i / steps);
            if (i == 0) path.MoveTo(p.X, p.Y); else path.LineTo(p.X, p.Y);
        }
        canvas.DrawPath(path);
    }

    /// <summary>Small white dot with a coloured halo sitting on the arc at the peak value.</summary>
    public static void PeakMarker(ICanvas canvas, float cx, float cy, float r, float deg, Color halo)
    {
        var p = Point(cx, cy, r, deg);
        canvas.FillColor = halo.WithAlpha(0.45f);
        canvas.FillCircle(p.X, p.Y, 7f);
        canvas.FillColor = Colors.White;
        canvas.FillCircle(p.X, p.Y, 3.5f);
    }
}
