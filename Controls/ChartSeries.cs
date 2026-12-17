namespace GTScan.Controls;

/// <summary>One point on a log chart: seconds from the start of the log and the value.</summary>
public sealed record ChartPoint(double Seconds, double Value);

/// <summary>One line on a log chart.</summary>
public sealed record ChartLine(string Name, IReadOnlyList<ChartPoint> Points);

/// <summary>A timestamped note (a logger Mark or a datalog marker row) drawn as a vertical line.</summary>
public sealed record ChartMark(double Seconds, string Text);
