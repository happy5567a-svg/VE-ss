using System.Globalization;
using System.Text;
using GTScan.Models;
using GTScan.Services;

namespace GTScan.Core.Diagnostics;

/// <summary>
/// One diagnostic item seen while listening: a service (and its PID/DID/sub-function) that
/// another tool asked a module for, with how often it was asked, answered or refused and a
/// sample of each side. Built purely from bus traffic; nothing is ever sent.
/// </summary>
public sealed class ObservedPid
{
    public string Bus { get; init; } = "";
    public string Module { get; init; } = "";
    public uint RequestId { get; init; }
    public uint ResponseId { get; init; }
    public byte Service { get; init; }
    /// <summary>PID/DID/sub-function in hex ("" when the service has none).</summary>
    public string Id { get; init; } = "";
    public string? CatalogName { get; set; }
    public int Requests { get; set; }
    public int Positive { get; set; }
    public int Negative { get; set; }
    public byte? LastNrc { get; set; }
    /// <summary>Data bytes in the answer after the service/ID echo.</summary>
    public int DataBytes { get; set; }
    public string SampleRequest { get; set; } = "";
    public string SampleResponse { get; set; } = "";
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }

    public string ServiceName => PassiveDiagDecoder.ServiceName(Service);
}

/// <summary>
/// livedecode: the newest value of one PID inside a periodic DPID stream, decoded from every
/// UUDT frame with the $2C definition seen earlier. Pid is null for the raw rest of a frame
/// (no definition seen, or a DID whose byte width the catalogs don't give). Name is null when
/// no catalog names the DID; the number is shown then. A copy, so the UI can read it freely.
/// </summary>
public sealed record LivePid(string Bus, uint Module, uint StreamId, byte Dpid, int Slot, ushort? Pid, string? Name,
    string Value, string RawHex, bool Decoded, int Updates, double Ms)
{
    public string Key => $"{Module:X3}:{Dpid:X2}:{Slot}";
}

/// <summary>
/// One snooped request/answer pair. Request is empty when the request was sent before the
/// capture started. Times are capture milliseconds; RequestMs is null without a request.
/// </summary>
public sealed record ObservedExchange(string Bus, uint RequestId, uint ResponseId, byte[] Request, byte[] Reply,
    bool Negative, byte Nrc, double? RequestMs, double ReplyMs, bool Functional);

public sealed class BroadcastStat
{
    public uint Id { get; init; }
    public bool Extended { get; init; }
    public int Count { get; set; }
    public double FirstMs { get; set; }
    public double LastMs { get; set; }
    public byte[] Last { get; set; } = Array.Empty<byte>();
    public byte[] Min { get; } = Enumerable.Repeat((byte)255, 8).ToArray();
    public byte[] Max { get; } = new byte[8];
    public int[] Changes { get; } = new int[8];

    public string IdHex => Extended ? Id.ToString("X8") : Id.ToString("X3");
    public double PeriodMs => Count > 1 ? (LastMs - FirstMs) / (Count - 1) : 0;
    public int TotalChanges => Changes.Sum();
}

/// <summary>
/// Passive GMLAN/UDS decoder for the silent monitor. Reassembles ISO-TP (single, first and
/// consecutive frames; flow control is only observed), pairs each tester request with the
/// module's answer and keeps a reusable list of what was asked. Periodic DPID frames (UUDT,
/// 0x5xx) are matched to the $2C definitions seen earlier. Everything else is a broadcast
/// and only gets per-byte statistics. Thread-safe: frames arrive on the capture thread.
/// </summary>
public sealed class PassiveDiagDecoder
{
    private readonly object _lock = new();
    private readonly Dictionary<(string Bus, uint Req, byte Svc, string Id), ObservedPid> _pids = new();
    private readonly Dictionary<(uint Id, bool Ext), BroadcastStat> _broadcasts = new();
    // monitor2: per-ID ISO-TP state with the next consecutive-frame sequence number (1..F, 0 after F).
    private readonly Dictionary<uint, (List<byte> Buf, int Expected, int NextSn)> _isoTp = new();
    // Last complete request per module request ID (0x101/0x7DF functional requests are
    // filed under every module that answers them).
    private readonly Dictionary<uint, byte[]> _pending = new();
    private byte[]? _pendingFunctional;
    private uint _pendingFunctionalId;
    private readonly Dictionary<(uint Module, byte Dpid), List<string>> _dpidDefs = new();
    // livedecode: newest decoded value per (module, DPID, slot in the $2C list).
    private readonly Dictionary<(uint Module, byte Dpid, int Slot), LivePid> _live = new();
    // recs1: byte width learned from a positive $22 on that module (the answer's data length).
    private readonly Dictionary<(uint Module, ushort Did), int> _learnedWidth = new();

    /// <summary>Goes up whenever a live DPID value changes, so the UI only redraws when there is news.</summary>
    public long LiveVersion { get; private set; }

    public int DiagMessages { get; private set; }

    /// <summary>Multi-frame messages dropped because a consecutive frame was missing or out of order.</summary>
    public int IsoTpDropped { get; private set; }

    /// <summary>
    /// monitor2: the readable transcript, one entry per paired request/answer (plus unanswered
    /// requests, the first frame of each DPID stream and bus-block markers). Broadcast chatter,
    /// tester present and "response pending" never appear here, only in the raw log. Raised on
    /// the capture thread, outside the decoder's lock.
    /// </summary>
    public event Action<TranscriptEntry>? TranscriptAdded;

    private readonly List<TranscriptEntry> _raiseTranscript = new();
    // Requests that no answer has paired with yet (physical IDs only; functional ones get many answers).
    private readonly HashSet<uint> _unanswered = new();
    // DPID streams whose first frame has been put in the transcript since the last $AA to that module.
    private readonly HashSet<(uint Module, byte Dpid)> _streamShown = new();

    /// <summary>
    /// One paired exchange as it happens (another tool's request and the module's answer, in
    /// capture time), so the Logger can show a snooped session live. Raised on the capture
    /// thread, outside the decoder's lock. Tester present ($3E) and "response pending" are left out.
    /// </summary>
    public event Action<ObservedExchange>? ExchangeObserved;

    // Capture time (ms) of the last request per module, for the exchange latency.
    private readonly Dictionary<uint, double> _pendingMs = new();
    private double _pendingFunctionalMs;
    private readonly List<ObservedExchange> _raise = new();

    public void Clear()
    {
        lock (_lock)
        {
            _pids.Clear();
            _broadcasts.Clear();
            _isoTp.Clear();
            _pending.Clear();
            _pendingMs.Clear();
            _pendingFunctional = null;
            _dpidDefs.Clear();
            _live.Clear();
            _learnedWidth.Clear();
            LiveVersion++;
            _unanswered.Clear();
            _streamShown.Clear();
            DiagMessages = 0;
            IsoTpDropped = 0;
        }
    }

    /// <summary>
    /// After the listener moved to the other bus: half-assembled messages and open requests
    /// belong to the old bus and must not pair with frames from the new one. Lists are kept.
    /// </summary>
    public void ResetTransport()
    {
        lock (_lock)
        {
            _isoTp.Clear();
            _pending.Clear();
            _pendingMs.Clear();
            _pendingFunctional = null;
            _unanswered.Clear();
            _streamShown.Clear();
        }
    }

    /// <summary>Puts a marker line (bus block start, stall, link lost) into the transcript.</summary>
    public void Mark(string bus, double ms, string text) => TranscriptAdded?.Invoke(DiagTranscript.Marker(bus, ms, text));

    // ---- ID classes (GM 11-bit diagnostic layout) ----
    private static bool IsTester(uint id) => id is >= 0x7E0 and <= 0x7E7 || id is >= 0x240 and <= 0x27F || id == 0x7DF || id == 0x101;
    private static bool IsReply(uint id) => id is >= 0x7E8 and <= 0x7EF || id is >= 0x640 and <= 0x67F;
    private static bool IsUudt(uint id) => id is >= 0x5E8 and <= 0x5EF || id is >= 0x540 and <= 0x57F;
    private static uint RequestFor(uint replyId) => replyId >= 0x7E8 ? replyId - 8 : replyId - 0x400;
    private static uint ReplyFor(uint reqId) => reqId >= 0x7E0 ? reqId + 8 : reqId + 0x400;
    private static uint ModuleForUudt(uint id) => id >= 0x5E8 ? id - 0x5E8 + 0x7E0 : id - 0x540 + 0x240;

    public void Feed(CanSnifferFrame f, string bus, double ms)
    {
        var data = f.Data ?? Array.Empty<byte>();
        ObservedExchange[]? raise = null;
        TranscriptEntry[]? lines = null;
        lock (_lock)
        {
            FeedLocked(f, data, bus, ms);
            if (_raise.Count > 0)
            {
                raise = _raise.ToArray();
                _raise.Clear();
            }
            if (_raiseTranscript.Count > 0)
            {
                lines = _raiseTranscript.ToArray();
                _raiseTranscript.Clear();
            }
        }
        if (lines is not null && TranscriptAdded is { } th)
            foreach (var l in lines) th(l);
        if (raise is not null)
        {
            var handler = ExchangeObserved;
            var transcript = TranscriptAdded;
            foreach (var x in raise)
            {
                handler?.Invoke(x);
                if (transcript is not null)
                {
                    TranscriptEntry t;
                    try { t = DiagTranscript.Exchange(x); }
                    catch { t = new TranscriptEntry(x.ReplyMs, x.Bus, TranscriptKind.Ok, $"{x.ReplyMs / 1000.0,9:0.000} {x.Bus} {x.RequestId:X3}→ {Hex(x.Request)}\n          {x.ResponseId:X3}← {Hex(x.Reply)}"); }
                    transcript(t);
                }
            }
        }
    }

    private void FeedLocked(CanSnifferFrame f, byte[] data, string bus, double ms)
    {
        // A frame in a diagnostic ID range whose first byte isn't a valid ISO-TP PCI (0x0-0x3)
        // is some module's broadcast that happens to share the range; keep it as one.
        bool pciOk = data.Length > 0 && (data[0] >> 4) <= 3 || f.CanId == 0x101;
        if (!f.IsExtended && pciOk && (IsTester(f.CanId) || IsReply(f.CanId)))
        {
            var msg = Reassemble(f.CanId, data);
            if (msg is null) return;
            DiagMessages++;
            if (IsTester(f.CanId)) OnRequest(f.CanId, msg, bus, ms);
            else OnReply(f.CanId, msg, bus, ms);
            return;
        }
        if (!f.IsExtended && IsUudt(f.CanId) && data.Length >= 1)
        {
            OnUudt(f.CanId, data, bus, ms);
            return;
        }
        Broadcast(f, data, ms);
    }

    private byte[]? Reassemble(uint id, byte[] d)
    {
        // GMLAN functional requests on 0x101 carry an extended-address byte (0xFE) first.
        if (id == 0x101 && d.Length > 1 && d[0] == 0xFE) d = d[1..];
        if (d.Length == 0) return null;
        int pci = d[0] >> 4;
        switch (pci)
        {
            case 0: // single frame
            {
                int len = d[0] & 0x0F;
                if (len == 0 || len > d.Length - 1) return null;
                return d[1..(1 + len)];
            }
            case 1: // first frame: 12-bit length; a new FF replaces any half-built message on this ID
            {
                if (d.Length < 2) return null;
                int len = ((d[0] & 0x0F) << 8) | d[1];
                // Length 0 is the 32-bit escape of ISO 15765-2:2016, which GMLAN never uses; a length
                // that fits a single frame is not a real FF. Either way it is not a message to build.
                if (len < 7) return null;
                if (_isoTp.Remove(id)) IsoTpDropped++;
                _isoTp[id] = (new List<byte>(d[2..]), len, 1);
                return null;
            }
            case 2: // consecutive frame: sequence number must be the one expected, else drop the message
            {
                if (!_isoTp.TryGetValue(id, out var st)) return null;
                int sn = d[0] & 0x0F;
                if (sn != st.NextSn)
                {
                    _isoTp.Remove(id);
                    IsoTpDropped++;
                    return null;
                }
                st.Buf.AddRange(d[1..]);
                if (st.Buf.Count < st.Expected)
                {
                    _isoTp[id] = (st.Buf, st.Expected, (sn + 1) & 0x0F);
                    return null;
                }
                _isoTp.Remove(id);
                return st.Buf.Take(st.Expected).ToArray();
            }
            default: // 3 = flow control (from whichever side): only observed, nothing to decode
                return null;
        }
    }

    private void OnRequest(uint reqId, byte[] msg, string bus, double ms)
    {
        byte svc = msg[0];
        if (reqId is 0x101 or 0x7DF) { _pendingFunctional = msg; _pendingFunctionalId = reqId; _pendingFunctionalMs = ms; }
        else
        {
            // The last request to this module never got an answer: say so in the transcript.
            if (_unanswered.Remove(reqId) && _pending.TryGetValue(reqId, out var old) && old.Length > 0 && old[0] != 0x3E)
                _raiseTranscript.Add(DiagTranscript.NoReply(bus, reqId, old, _pendingMs.TryGetValue(reqId, out var oldMs) ? oldMs : ms));
            _pending[reqId] = msg;
            _pendingMs[reqId] = ms;
            if (svc != 0x3E) _unanswered.Add(reqId);
        }

        if (svc == 0x3E) return; // tester present: noise
        // A new $AA read starts the module's streams again: show each DPID's first frame once more.
        if (svc == 0xAA) _streamShown.RemoveWhere(s => s.Module == reqId);
        // A functional request is filed under the functional ID until a module answers.
        var e = Entry(bus, reqId, reqId is 0x101 or 0x7DF ? 0 : ReplyFor(reqId), svc, IdOf(svc, msg));
        e.Requests++;
        e.SampleRequest = Hex(msg);

        // $2C dynamic DPID definition: remember which DIDs make up the DPID.
        if (svc == 0x2C && msg.Length >= 4)
        {
            var dids = new List<string>();
            for (int i = 2; i + 1 < msg.Length; i += 2) dids.Add($"{msg[i]:X2}{msg[i + 1]:X2}");
            _dpidDefs[(reqId, msg[1])] = dids;
            // The DPID's layout changed: values decoded with the old one no longer apply.
            byte dpid = msg[1];
            foreach (var k in _live.Keys.Where(k => k.Module == reqId && k.Dpid == dpid).ToList()) _live.Remove(k);
            LiveVersion++;
        }
    }

    private void OnReply(uint replyId, byte[] msg, string bus, double ms)
    {
        uint reqId = RequestFor(replyId);
        byte[]? req = _pending.TryGetValue(reqId, out var r) ? r : null;
        bool negative = msg[0] == 0x7F && msg.Length >= 3;
        byte svc = negative ? msg[1] : (byte)(msg[0] - 0x40);

        // Fall back to the last functional request when this module wasn't asked directly.
        if (req is null || req[0] != svc)
        {
            if (_pendingFunctional is not null && _pendingFunctional[0] == svc) req = _pendingFunctional;
            else req = null;
        }
        if (svc == 0x3E) return;
        if (negative && msg[2] == 0x78) return; // response pending: the real answer follows
        _unanswered.Remove(reqId);

        string id = req is not null ? IdOf(svc, req) : IdOfReply(svc, msg);
        var e = Entry(bus, reqId, replyId, svc, id);
        // Count the ask here when it wasn't seen (started before we listened) or was a
        // functional request, which is filed under 0x101/0x7DF rather than this module.
        if (req is null || ReferenceEquals(req, _pendingFunctional)) e.Requests++;
        if (negative)
        {
            e.Negative++;
            e.LastNrc = msg[2];
        }
        else
        {
            e.Positive++;
            e.SampleResponse = Hex(msg);
            e.DataBytes = Math.Max(0, msg.Length - 1 - EchoLength(svc));
            // recs1: a real $22 answer is the width this module packs for that DID.
            if (svc == 0x22 && e.DataBytes is >= 1 and <= 7
                && ushort.TryParse(id, NumberStyles.HexNumber, null, out var learnedDid))
                _learnedWidth[(reqId, learnedDid)] = e.DataBytes;
        }

        bool functional = req is not null && ReferenceEquals(req, _pendingFunctional);
        double? reqMs = req is null ? null : functional ? _pendingFunctionalMs : _pendingMs.TryGetValue(reqId, out var t) ? t : null;
        _raise.Add(new ObservedExchange(bus, functional ? _pendingFunctionalId : reqId, replyId,
            req ?? Array.Empty<byte>(), msg, negative, negative ? msg[2] : (byte)0, reqMs, ms, functional));
    }

    private void OnUudt(uint id, byte[] d, string bus, double ms)
    {
        uint module = ModuleForUudt(id);
        byte dpid = d[0];
        var e = Entry(bus, module, id, 0xAA, dpid.ToString("X2"));
        e.Positive++;
        e.DataBytes = d.Length - 1;
        e.SampleResponse = Hex(d);
        _dpidDefs.TryGetValue((module, dpid), out var dids);
        if (e.CatalogName is null && dids is not null)
            e.CatalogName = "DPID = " + string.Join(" ", dids);
        // The stream itself is periodic: only its first frame (per $AA) goes in the transcript.
        if (_streamShown.Add((module, dpid)))
            _raiseTranscript.Add(DiagTranscript.StreamStart(bus, module, id, d, dids, ms));
        DecodeStream(bus, module, id, d, dids, ms);
    }

    /// <summary>
    /// Unpacks one UUDT frame into per-PID values. The $2C list is DIDs only (no sizes).
    /// recs1: each DID's width comes from that module — a $22 answer seen on it, then
    /// <see cref="GmPidCatalog"/> for that module, then e38_dids.json for the ECM.
    /// <see cref="DpidFrameLayout"/> still places known DIDs after an unknown one, and
    /// keeps an unsplit gap as one raw span instead of dropping the rest of the frame.
    /// Padding after a fully decoded list is ignored. With no $2C seen, the frame is raw.
    /// </summary>
    private void DecodeStream(string bus, uint module, uint streamId, byte[] d, List<string>? dids, double ms)
    {
        byte dpid = d[0];
        if (dids is null)
        {
            SetLive(bus, module, streamId, dpid, 0, null, "no $2C definition seen", Hex(d.Length > 1 ? d[1..] : Array.Empty<byte>()), Hex(d.Length > 1 ? d[1..] : Array.Empty<byte>()), false, ms);
            DropExtraSlots(module, dpid, 1);
            return;
        }

        var ids = new List<ushort>(dids.Count);
        foreach (var text in dids)
        {
            if (!ushort.TryParse(text, NumberStyles.HexNumber, null, out var did)) break;
            ids.Add(did);
        }
        int payload = Math.Max(0, d.Length - 1);
        var pieces = DpidFrameLayout.Pack(ids, payload, did => WidthOf(module, did));
        // A $2C token that did not parse is not in `ids`. Say so when the list was longer.
        if (ids.Count < dids.Count && pieces.Count > 0 && pieces[^1].Offset + pieces[^1].Length < payload)
        {
            int at = pieces[^1].Offset + pieces[^1].Length;
            pieces.Add(new DpidFrameLayout.Piece(ids.Count, null, at, payload - at, false,
                $"{dids[ids.Count]} onward: $2C list could not be read"));
        }
        else if (ids.Count < dids.Count && pieces.Count == 0 && payload > 0)
        {
            pieces.Add(new DpidFrameLayout.Piece(0, null, 0, payload, false,
                $"{dids[Math.Min(ids.Count, dids.Count - 1)]} onward: $2C list could not be read"));
        }

        int next = 0;
        foreach (var piece in pieces)
        {
            if (piece.Length <= 0 || piece.Offset < 0 || piece.Offset + piece.Length > payload) continue;
            var bytes = d.AsSpan(1 + piece.Offset, piece.Length);
            string raw = Hex(bytes.ToArray());
            if (!piece.Resolved || piece.Did is not ushort did)
            {
                SetLive(bus, module, streamId, dpid, piece.Slot, null, piece.Note, raw, raw, false, ms);
            }
            else
            {
                string? value = ValueOf(module, did, bytes);
                SetLive(bus, module, streamId, dpid, piece.Slot, did, NameOf(module, did), value ?? raw, raw, value is not null, ms);
            }
            if (piece.Slot + 1 > next) next = piece.Slot + 1;
        }
        DropExtraSlots(module, dpid, next);
    }

    /// <summary>1–7 when this module's own $22, its PID catalog, or (ECM only) e38_dids.json knows the width.</summary>
    private int WidthOf(uint module, ushort did)
    {
        if (_learnedWidth.TryGetValue((module, did), out int learned) && learned is >= 1 and <= 7)
            return learned;
        foreach (var p in GmPidCatalog.All)
            if (p.PidCode == did && p.Module?.RequestId == module && p.ByteLength is >= 1 and <= 7)
                return p.ByteLength;
        if (module == 0x7E0 && DidCatalog.Find(did) is { Bytes: >= 1 and <= 7 } c)
            return c.Bytes;
        return 0;
    }

    private static string NameOf(uint module, ushort did)
    {
        foreach (var p in GmPidCatalog.All)
            if (p.PidCode == did && p.Module?.RequestId == module)
                return p.Name;
        if (module == 0x7E0 && DiagTranscript.DidName(did, true) is { } name)
            return name;
        return $"${did:X4}";
    }

    private static string? ValueOf(uint module, ushort did, ReadOnlySpan<byte> bytes)
    {
        foreach (var p in GmPidCatalog.All)
        {
            if (p.PidCode != did || p.Module?.RequestId != module || bytes.Length < p.ByteLength) continue;
            try
            {
                double v = p.Formula(bytes[..p.ByteLength]);
                if (!double.IsFinite(v)) return null;
                return $"{v.ToString("0.##", CultureInfo.InvariantCulture)} {p.Unit}".TrimEnd();
            }
            catch { return null; }
        }
        if (module != 0x7E0) return null;
        try { return DiagTranscript.DidValue(did, bytes); }
        catch { return null; }
    }

    private void DropExtraSlots(uint module, byte dpid, int keep)
    {
        bool any = false;
        foreach (var key in _live.Keys.Where(k => k.Module == module && k.Dpid == dpid && k.Slot >= keep).ToList())
        {
            _live.Remove(key);
            any = true;
        }
        if (any) LiveVersion++;
    }

    private void SetLive(string bus, uint module, uint streamId, byte dpid, int slot, ushort? pid, string? name, string value, string raw, bool decoded, double ms)
    {
        var key = (module, dpid, slot);
        int updates = 1;
        if (_live.TryGetValue(key, out var old))
        {
            updates = old.Updates + 1;
            if (old.Value == value && old.Pid == pid && old.Name == name)
            {
                _live[key] = old with { Updates = updates, Ms = ms };
                return; // same value: counted, nothing for the UI to redraw
            }
        }
        _live[key] = new LivePid(bus, module, streamId, dpid, slot, pid, name, value, raw, decoded, updates, ms);
        LiveVersion++;
    }

    /// <summary>livedecode: the newest value of every streamed PID, by module, DPID and position.</summary>
    public List<LivePid> LiveValues()
    {
        lock (_lock) return _live.Values.OrderBy(v => v.Module).ThenBy(v => v.Dpid).ThenBy(v => v.Slot).ToList();
    }

    private void Broadcast(CanSnifferFrame f, byte[] d, double ms)
    {
        var key = (f.CanId, f.IsExtended);
        if (!_broadcasts.TryGetValue(key, out var b))
        {
            b = new BroadcastStat { Id = f.CanId, Extended = f.IsExtended, FirstMs = ms };
            _broadcasts[key] = b;
        }
        for (int i = 0; i < d.Length && i < 8; i++)
        {
            if (b.Count > 0 && i < b.Last.Length && b.Last[i] != d[i]) b.Changes[i]++;
            if (d[i] < b.Min[i]) b.Min[i] = d[i];
            if (d[i] > b.Max[i]) b.Max[i] = d[i];
        }
        b.Count++;
        b.LastMs = ms;
        b.Last = d.ToArray();
    }

    private ObservedPid Entry(string bus, uint reqId, uint replyId, byte svc, string id)
    {
        var key = (bus, reqId, svc, id);
        if (!_pids.TryGetValue(key, out var e))
        {
            e = new ObservedPid
            {
                Bus = bus,
                Module = replyId != 0 ? GmModuleCatalog.DescribeResponder(replyId)
                    : reqId == 0x7DF ? "OBD functional (7DF)" : "GMLAN functional (101)",
                RequestId = reqId,
                ResponseId = replyId,
                Service = svc,
                Id = id,
                FirstSeen = DateTime.Now,
            };
            if (svc == 0x22 && ushort.TryParse(id, NumberStyles.HexNumber, null, out var did))
                e.CatalogName = VessPidCatalog.Lookup(did)?.Name;
            _pids[key] = e;
        }
        e.LastSeen = DateTime.Now;
        return e;
    }

    // How many bytes after the service byte identify the item (and are echoed in the answer).
    private static int EchoLength(byte svc) => svc switch
    {
        0x22 => 2,
        0x1A or 0x01 or 0x09 or 0x2C or 0x2D or 0x27 or 0x10 or 0x31 or 0x3B or 0xAE => 1,
        _ => 0,
    };

    private static string IdOf(byte svc, byte[] req) => svc switch
    {
        0x22 when req.Length >= 3 => $"{req[1]:X2}{req[2]:X2}",
        0xAA when req.Length >= 2 => Hex(req[1..]).Replace(" ", ""),
        _ when req.Length >= 2 && EchoLength(svc) >= 1 => req[1].ToString("X2"),
        _ when req.Length >= 2 && svc is 0x19 or 0xA9 or 0x28 or 0xA5 or 0x14 => req[1].ToString("X2"),
        _ => "",
    };

    private static string IdOfReply(byte svc, byte[] reply) => svc switch
    {
        0x22 when reply.Length >= 3 => $"{reply[1]:X2}{reply[2]:X2}",
        _ when reply.Length >= 2 && EchoLength(svc) >= 1 => reply[1].ToString("X2"),
        _ => "",
    };

    public static string ServiceName(byte svc) => svc switch
    {
        0x01 => "Mode 01 current data",
        0x02 => "Mode 02 freeze frame",
        0x03 => "Mode 03 stored DTCs",
        0x04 => "Mode 04 clear DTCs",
        0x07 => "Mode 07 pending DTCs",
        0x09 => "Mode 09 vehicle info",
        0x10 => "$10 session",
        0x14 => "$14 clear DTCs",
        0x19 => "$19 read DTCs",
        0x1A => "$1A read data by ID",
        0x20 => "$20 return to normal",
        0x22 => "$22 read data by PID",
        0x23 => "$23 read memory",
        0x27 => "$27 security access",
        0x28 => "$28 disable comms",
        0x2C => "$2C define DPID",
        0x2D => "$2D define PID by address",
        0x2E => "$2E write data by ID",
        0x31 => "$31 routine",
        0x3B => "$3B write data by ID",
        0xA2 => "$A2 report programmed state",
        0xA5 => "$A5 programming mode",
        0xA9 => "$A9 GM read DTCs",
        0xAA => "$AA DPID stream",
        0xAE => "$AE device control",
        _ => $"${svc:X2}",
    };

    // ---- snapshots and exports ----

    public List<ObservedPid> Pids()
    {
        lock (_lock) return _pids.Values.OrderBy(p => p.Bus).ThenBy(p => p.RequestId).ThenBy(p => p.Service).ThenBy(p => p.Id).ToList();
    }

    public List<BroadcastStat> Broadcasts()
    {
        lock (_lock) return _broadcasts.Values.OrderByDescending(b => b.TotalChanges).ThenBy(b => b.Id).ToList();
    }

    /// <summary>Everything that was asked and answered, one row per module/service/ID.</summary>
    public string PidsCsv()
    {
        var sb = new StringBuilder("bus,module,request_id,response_id,service,service_name,pid_hex,catalog_name,requests,positive,negative,last_nrc,data_bytes,sample_request,sample_response,first_seen,last_seen\n");
        foreach (var p in Pids())
            sb.AppendLine(string.Join(",", p.Bus, Csv(p.Module), $"{p.RequestId:X3}", p.ResponseId == 0 ? "" : $"{p.ResponseId:X3}",
                $"{p.Service:X2}", Csv(p.ServiceName), p.Id, Csv(p.CatalogName ?? ""), p.Requests, p.Positive, p.Negative,
                p.LastNrc is { } n ? n.ToString("X2") : "", p.DataBytes, p.SampleRequest, p.SampleResponse,
                p.FirstSeen.ToString("HH:mm:ss"), p.LastSeen.ToString("HH:mm:ss")));
        return sb.ToString();
    }

    /// <summary>
    /// $22 PIDs that answered positively but aren't in the VE SS catalog yet, in the catalog's
    /// own columns (pid_hex,name,unit,group,factor,offset,scaling) so the rows can be pasted
    /// into vess_pids.csv once named and scaled.
    /// </summary>
    public string NewCatalogRowsCsv()
    {
        var sb = new StringBuilder("pid_hex,name,unit,group,factor,offset,scaling\n");
        foreach (var p in Pids().Where(p => p.Service == 0x22 && p.Positive > 0 && p.CatalogName is null))
            sb.AppendLine(string.Join(",", p.Id, Csv($"UNNAMED ({p.Module} {p.Bus}, {p.DataBytes} bytes, e.g. {p.SampleResponse})"), "", Csv(p.Module), "", "", ""));
        return sb.ToString();
    }

    /// <summary>Broadcast IDs with period and per-byte min/max/changes.</summary>
    public string BroadcastsCsv()
    {
        var sb = new StringBuilder("id,bits,count,period_ms,last_data");
        for (int i = 0; i < 8; i++) sb.Append($",b{i}_min,b{i}_max,b{i}_changes");
        sb.AppendLine();
        foreach (var b in Broadcasts())
        {
            sb.Append($"{b.IdHex},{(b.Extended ? 29 : 11)},{b.Count},{b.PeriodMs:F0},{Hex(b.Last)}");
            for (int i = 0; i < 8; i++)
                sb.Append(i < b.Last.Length ? $",{b.Min[i]},{b.Max[i]},{b.Changes[i]}" : ",,,");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", " ");
    private static string Csv(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
