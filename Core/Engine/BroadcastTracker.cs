namespace GTScan.Core.Engine;

public sealed class BroadcastStat
{
    public string Bus { get; init; } = "";
    public uint CanId { get; init; }
    public long Count { get; set; }
    public double FirstMs { get; set; }
    public double LastMs { get; set; }
    public int[] Changes { get; } = new int[8];
    public byte[] Min { get; } = { 255, 255, 255, 255, 255, 255, 255, 255 };
    public byte[] Max { get; } = new byte[8];
    public byte[] Last { get; set; } = Array.Empty<byte>();
    public double MeanPeriodMs { get; set; }
    public double JitterMs { get; set; }
    private readonly double[] _gaps = new double[32];
    private int _gapCount;
    private int _gapAt;

    public void Add(byte[] data, double ms)
    {
        if (Count > 0)
        {
            double gap = ms - LastMs;
            _gaps[_gapAt] = gap;
            _gapAt = (_gapAt + 1) % _gaps.Length;
            if (_gapCount < _gaps.Length) _gapCount++;
            double sum = 0;
            for (int i = 0; i < _gapCount; i++) sum += _gaps[i];
            MeanPeriodMs = sum / _gapCount;
            double var = 0;
            for (int i = 0; i < _gapCount; i++)
            {
                double d = _gaps[i] - MeanPeriodMs;
                var += d * d;
            }
            JitterMs = Math.Sqrt(var / _gapCount);
        }
        else FirstMs = ms;

        for (int i = 0; i < data.Length && i < 8; i++)
        {
            if (Count > 0 && i < Last.Length && Last[i] != data[i]) Changes[i]++;
            if (data[i] < Min[i]) Min[i] = data[i];
            if (data[i] > Max[i]) Max[i] = data[i];
        }
        Last = data.ToArray();
        LastMs = ms;
        Count++;
    }

    public string? Candidate()
    {
        if (Count < 5) return null;
        int changing = 0;
        int index = -1;
        int n = Math.Min(8, Last.Length);
        for (int i = 0; i < n; i++)
        {
            if (Changes[i] <= 0) continue;
            changing++;
            index = i;
        }
        return changing == 1 ? $"byte {index} changes while the others stay still" : null;
    }
}

public sealed class BroadcastTracker
{
    private readonly Dictionary<(string Bus, uint Id), BroadcastStat> _stats = new();

    public IReadOnlyCollection<BroadcastStat> Stats => _stats.Values;

    public void Clear() => _stats.Clear();

    public void Add(string bus, uint canId, byte[] data, double ms)
    {
        if (!_stats.TryGetValue((bus, canId), out var stat))
        {
            stat = new BroadcastStat { Bus = bus, CanId = canId };
            _stats[(bus, canId)] = stat;
        }
        stat.Add(data, ms);
    }
}
