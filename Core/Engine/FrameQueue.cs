namespace GTScan.Core.Engine;

/// <summary>
/// Bounded ingress. A full queue refuses the new frame and counts it.
/// Frames already queued stay queued.
/// </summary>
public sealed class FrameQueue
{
    private readonly Queue<RawFrame> _items;

    public FrameQueue(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        _items = new Queue<RawFrame>(Math.Min(capacity, 256));
    }

    public int Capacity { get; }
    public int Count => _items.Count;
    public long Accepted { get; private set; }
    public long Dropped { get; private set; }
    public long Overflows { get; private set; }

    public bool TryEnqueue(RawFrame frame)
    {
        if (_items.Count >= Capacity)
        {
            Dropped++;
            Overflows++;
            return false;
        }
        _items.Enqueue(frame);
        Accepted++;
        return true;
    }

    public bool TryPeek(out RawFrame frame) => _items.TryPeek(out frame!);

    public bool TryDequeue(out RawFrame frame) => _items.TryDequeue(out frame!);
}
