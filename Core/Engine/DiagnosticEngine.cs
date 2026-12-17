using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GTScan.Core.Engine;

/// <summary>
/// Capture-first diagnostic engine. Frames are copied into a bounded queue before any decode.
/// The UI reads this engine; it does not drive it. HS-CAN-only is a valid session.
/// </summary>
public sealed class DiagnosticEngine
{
    private readonly object _gate = new();
    private readonly TransactionCorrelator _tx = new();

    /// <summary>
    /// Raised when a request/response transaction resolves: a reply attached (success or negative),
    /// or orphan / late / wrong-echo / ambiguous, or a UUDT stream frame. The silent monitor writes
    /// its exchanges export and UDS trace from this, so they use the correlator's pairing
    /// (echo-checked, stale-expired) rather than the older PassiveDiagDecoder pairing.
    /// </summary>
    public event Action<DiagTransaction>? TransactionResolved;
    private readonly IsoTpAssembler _iso = new();
    private readonly DpidGenerationStore _dpids = new();
    private readonly BroadcastTracker _broadcasts = new();
    private readonly VehicleCatalog _catalog = new();
    private readonly List<ModuleRecord> _modules = new();
    private readonly List<AeObservation> _ae = new();
    private readonly List<DtcFact> _dtcs = new();
    private readonly List<string> _anomalies = new();
    private readonly List<string> _timeline = new();
    private readonly List<SessionManifest> _manifests = new();
    private readonly Dictionary<string, string> _local = new(StringComparer.Ordinal);
    private readonly List<string> _memory = new();

    private FrameQueue? _queue;
    private StreamWriter? _writer;
    private CancellationTokenSource? _writerCts;
    private Task? _writerTask;
    private string? _rawPath;
    private string? _catalogPath;
    private bool _catalogLoaded;
    private string _bus = "HS";
    private bool _hsOnly;
    private bool _alternate;
    private int _bitrate = 500_000;
    private bool _txBlocked;
    private bool _open;
    private long _sequence;
    private long _hsFrames;
    private long _swFrames;
    private long _reassemblyErrors;
    private long _captureGaps;
    private bool _stalled;
    private bool _writerFailed;
    private double _lastMs = double.NaN;
    private string? _fingerprint;
    private string _sessionId = "";

    public VehicleCatalog Catalog => _catalog;
    public bool SessionOpen => _open;

    /// <summary>
    /// Origin stamped on every observed request (PDF §6.4 / §16.3). A silent-monitor session sets
    /// this to ObservedExternal, since GT Scan is only listening to another tool's traffic.
    /// </summary>
    public TxOrigin DefaultOrigin { get; set; } = TxOrigin.Unknown;
    public bool HsOnly => _hsOnly;
    public int Bitrate => _bitrate;
    public long SwFrames => _swFrames;
    public long Dropped => _queue?.Dropped ?? 0;
    public long Overflows => _queue?.Overflows ?? 0;
    public string HealthLabel => CaptureHealth.Label(CurrentHealth());
    public IReadOnlyList<SessionManifest> Manifests => _manifests;

    /// <summary>
    /// The latest DPID stream slot per (module, DPID), with the DIDs the active $2C definition packs.
    /// Catalog-free on purpose: a caller pairs this with a PID catalog (see GmLiveSnapshot) to build a
    /// typed live snapshot, which keeps the catalog out of the engine core and its tests.
    /// </summary>
    public IReadOnlyList<DpidSlotInput> DpidSlots()
    {
        lock (_gate)
        {
            var latest = new Dictionary<(string bus, uint module, byte dpid), DpidStreamHit>();
            foreach (var hit in _dpids.Hits) latest[(hit.Bus, hit.Module, hit.Dpid)] = hit;

            var slots = new List<DpidSlotInput>();
            foreach (var hit in latest.Values.OrderBy(h => h.Module).ThenBy(h => h.Dpid))
            {
                var generation = _dpids.ActiveAt(hit.Bus, hit.Module, hit.Dpid, hit.Ms);
                byte[] payload;
                try { payload = Convert.FromHexString(hit.PayloadHex); }
                catch { payload = Array.Empty<byte>(); }
                slots.Add(new DpidSlotInput(hit.Module, hit.Dpid,
                    generation?.Dids ?? Array.Empty<ushort>(), payload, generation is not null));
            }
            return slots;
        }
    }

    public void UseCatalog(string path)
    {
        lock (_gate)
        {
            if (_catalogLoaded && string.Equals(_catalogPath, path, StringComparison.OrdinalIgnoreCase)) return;
            _catalogPath = path;
            _catalogLoaded = true;
            try
            {
                if (!File.Exists(path)) return;
                var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(path));
                if (saved is null) return;
                foreach (var vehicle in saved)
                    foreach (var pair in vehicle.Value)
                        _catalog.TryRemember(vehicle.Key, pair.Key, pair.Value, out _);
            }
            catch (Exception ex)
            {
                Note("catalog load failed: " + ex.Message);
            }
        }
    }

    public void Begin(CaptureSessionOptions options)
    {
        StopWriterOutside();
        lock (_gate)
        {
            if (_open) FinishLocked();
            ClearSession();
            _queue = new FrameQueue(Math.Max(1, options.Capacity));
            _bus = string.IsNullOrWhiteSpace(options.Bus) ? "HS" : options.Bus;
            _hsOnly = options.HsOnly && !options.AutoAlternate;
            _alternate = options.AutoAlternate;
            _bitrate = options.Bitrate > 0 ? options.Bitrate : (_bus == "SW" ? 33_333 : 500_000);
            _txBlocked = options.TxBlocked;
            _fingerprint = string.IsNullOrWhiteSpace(options.Fingerprint) ? null : options.Fingerprint;
            _open = true;
            _sequence = 0;
            _hsFrames = 0;
            _swFrames = 0;
            _reassemblyErrors = 0;
            _captureGaps = 0;
            _stalled = false;
            _writerFailed = false;
            _lastMs = double.NaN;
            _sessionId = DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            OpenWriter(options.RawPath);
            Note(_hsOnly
                ? $"session {_sessionId} started on HS-CAN at {_bitrate} bit/s. SW-CAN was not selected."
                : $"session {_sessionId} started on {_bus}" + (_alternate ? ", alternating one bus at a time" : ""));
            if (options.BackgroundWriter) StartWriter();
        }
    }

    public void SetBus(string bus, double ms)
    {
        lock (_gate)
        {
            _bus = bus;
            if (_alternate) _hsOnly = false;
            int discarded = _iso.DiscardOpen();
            if (discarded > 0) Note($"bus change discarded {discarded} unfinished ISO-TP message(s); missing bytes were not filled in");
            Note($"listening on {bus} at {ms:F0} ms. The other bus is not heard.");
        }
    }

    public void SetTxBlocked(bool blocked)
    {
        lock (_gate) _txBlocked = blocked;
    }

    public void NoteStall()
    {
        lock (_gate)
        {
            if (_stalled) return;
            _stalled = true;
            Note("capture stalled");
        }
    }

    public void Observe(string bus, uint canId, bool extended, byte[] data, double ms)
    {
        lock (_gate)
        {
            if (!_open || _queue is null) 
            {
                Note("frame arrived with no capture session; it was not queued");
                return;
            }
            if (!double.IsNaN(_lastMs) && ms - _lastMs > 2000)
            {
                _captureGaps++;
                Note($"capture gap {ms - _lastMs:F0} ms at {ms:F0} ms");
            }
            _lastMs = ms;
            if (bus == "HS") _hsFrames++;
            else if (bus == "SW") _swFrames++;

            long seq = ++_sequence;
            var frame = RawFrame.Copy(seq, ms, bus, canId, extended, data);
            if (!_queue.TryEnqueue(frame))
            {
                Note($"dropped incoming frame {seq} because the queue is full. Queued frames were kept.");
                return;
            }

            if (extended)
            {
                _broadcasts.Add(bus, canId, frame.Data, ms);
                return;
            }
            if (GmIds.IsUudt(canId) && frame.Data.Length > 0)
            {
                OnStream(bus, canId, frame.Data, ms);
                return;
            }
            if (GmIds.IsTester(canId) || GmIds.IsReply(canId))
            {
                var message = _iso.Push(bus, canId, frame.Data, out var error);
                if (error is not null)
                {
                    _reassemblyErrors++;
                    _tx.Broken(bus, canId, ms, error);
                    Note($"{bus} {canId:X}: {error}");
                    return;
                }
                if (message is null) return;
                if (GmIds.IsTester(canId)) OnRequest(bus, canId, message, ms);
                else OnReply(bus, canId, message, ms);
                return;
            }
            _broadcasts.Add(bus, canId, frame.Data, ms);
        }
    }

    public void Flush()
    {
        lock (_gate) FlushLocked();
    }

    public SessionManifest? End()
    {
        StopWriterOutside();
        lock (_gate)
        {
            if (!_open) return _manifests.Count > 0 ? _manifests[^1] : null;
            return FinishLocked();
        }
    }

    public string ExportSnapshot(string directory)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            FlushLocked();
            File.WriteAllLines(Path.Combine(directory, "transactions.csv"), TransactionLines());
            File.WriteAllLines(Path.Combine(directory, "dpid-history.csv"), DpidLines());
            File.WriteAllLines(Path.Combine(directory, "dtcs.csv"), DtcLines());
            File.WriteAllLines(Path.Combine(directory, "anomalies.txt"), _anomalies);
            var manifest = _open ? BuildManifest() : _manifests.Count > 0 ? _manifests[^1] : BuildManifest();
            File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            return directory;
        }
    }

    public IReadOnlyList<string> Section(string name)
    {
        lock (_gate) { return SectionLocked(name); }
    }

    private IReadOnlyList<string> SectionLocked(string name) => name switch
    {
        "Capture" => CaptureLines(),
        "Live Monitor" => LiveLines(),
        "Modules" => ModuleLines(),
        "Transactions" => TransactionLines(),
        "Live Data" => LiveDataLines(),
        "DTCs" => DtcLines(),
        "DPID History" => DpidLines(),
        "External Controls" => AeLines(),
        "Broadcasts" => BroadcastLines(),
        "Anomalies" => Copy(_anomalies),
        "Timeline" => Copy(_timeline),
        "Sessions" => SessionLines(),
        "Compare" => CompareLines(),
        "Exports" => ExportLines(),
        "Settings" => SettingsLines(),
        _ => new[] { name },
    };

    private void OnRequest(string bus, uint id, byte[] message, double ms)
    {
        var tx = _tx.Request(bus, id, message, ms, DefaultOrigin);
        if (message.Length > 0 && message[0] == 0x2C)
            _dpids.Define(bus, id, message, ms);
        if (message.Length > 0 && message[0] == 0xAE)
            _ae.Add(new AeObservation { Bus = bus, CanId = id, Ms = ms, Hex = Convert.ToHexString(message) });
        if (message.Length > 0 && DtcObservation.IsDtcService(message[0]))
            RememberDtc(bus, id, message[0], DtcState.Incomplete, ms, "request seen, reply not in yet");
        _ = tx;
    }

    private void OnReply(string bus, uint id, byte[] message, double ms)
    {
        var tx = _tx.Reply(bus, id, message, ms);
        bool negative = tx.State == TxState.Negative;
        Touch(bus, tx.RequestId, id, ms, negative, stream: false);
        if (message.Length > 1 && (message[0] == 0xEE || (message[0] == 0x7F && message[1] == 0xAE)))
            _ae.Add(new AeObservation { Bus = bus, CanId = id, Ms = ms, Hex = Convert.ToHexString(message) });
        if (DtcObservation.IsDtcService(tx.Service))
            RememberDtc(bus, tx.RequestId, tx.Service, DtcObservation.FromExchange(tx.Service, tx.Reply, tx.State), ms, tx.Note);
        RememberIdentity(tx);
        if (tx.State is TxState.Orphan or TxState.Late or TxState.Ambiguous or TxState.WrongEcho)
            Note($"{bus} {id:X} {tx.State}: {tx.Note}");
        TransactionResolved?.Invoke(tx);
    }

    private void OnStream(string bus, uint id, byte[] data, double ms)
    {
        uint module = GmIds.ModuleForUudt(id);
        byte dpid = data[0];
        var hit = _dpids.NoteStream(bus, module, dpid, data.Length > 1 ? data[1..] : Array.Empty<byte>(), ms);
        string note = hit.Generation is { } g
            ? $"DPID {dpid:X2} bound to generation {g}"
            : $"DPID {dpid:X2} has no definition at this time";
        var stx = _tx.Stream(bus, id, data, ms, note);
        Touch(bus, module, id, ms, negative: false, stream: true);
        TransactionResolved?.Invoke(stx);
    }

    private void RememberIdentity(DiagTransaction tx)
    {
        if (tx.State != TxState.Success || tx.Reply is not { Length: >= 4 } reply) return;
        if (reply[0] == 0x62 && reply[1] == 0xF1 && reply[2] == 0x90 && reply.Length >= 20)
        {
            string vin = Encoding.ASCII.GetString(reply, 3, 17);
            if (vin.Any(c => c < 0x20 || c > 0x7E)) return;
            var module = Touch(_busOf(tx), tx.RequestId, tx.ResponseId, tx.ReplyMs ?? tx.RequestMs, false, false);
            module.Vin = vin;
            Remember("VIN", vin);
        }
        if (reply[0] == 0x62 && reply[1] == 0xF1 && (reply[2] == 0x81 || reply[2] == 0x82))
        {
            string cal = Encoding.ASCII.GetString(reply, 3, reply.Length - 3).Trim('\0', ' ');
            if (cal.Length == 0) return;
            var module = Touch(tx.Bus, tx.RequestId, tx.ResponseId, tx.ReplyMs ?? tx.RequestMs, false, false);
            module.Calibration = cal;
            Remember("Calibration", cal);
        }
    }

    private string _busOf(DiagTransaction tx) => tx.Bus;

    private void Remember(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(_fingerprint))
        {
            _local[key] = value;
            _fingerprint = key == "VIN" ? value : _fingerprint;
            if (key == "VIN")
            {
                _catalog.TryRemember(value, key, value, out var reason);
                if (reason is not null) Note(reason);
            }
            else Note($"{key} kept session-local until a VIN fingerprint exists");
            return;
        }
        if (key == "VIN" && !string.Equals(_fingerprint, value, StringComparison.Ordinal))
        {
            _local[key] = value;
            Note("VIN differs from the session fingerprint; not merged into the other vehicle");
            return;
        }
        if (!_catalog.TryRemember(_fingerprint, key, value, out var rejected) && rejected is not null)
        {
            _local[key] = value;
            Note(rejected);
        }
    }

    private ModuleRecord Touch(string bus, uint requestId, uint responseId, double ms, bool negative, bool stream)
    {
        var found = _modules.FirstOrDefault(m => m.Bus == bus && m.RequestId == requestId);
        if (found is null)
        {
            found = new ModuleRecord { Bus = bus, RequestId = requestId, ResponseId = stream ? GmIds.ReplyFor(requestId) : responseId };
            _modules.Add(found);
        }
        found.LastMs = ms;
        if (stream) found.StreamId = responseId;
        else if (negative) found.Negatives++;
        else found.Replies++;
        return found;
    }

    private void RememberDtc(string bus, uint module, byte service, DtcState state, double ms, string note)
    {
        if (_dtcs.Count >= 200) _dtcs.RemoveAt(0);
        _dtcs.Add(new DtcFact { Bus = bus, Module = module, Service = service, State = state, Ms = ms, Note = note });
    }

    private void Note(string text)
    {
        if (_anomalies.Count < 200 && (text.Contains("drop", StringComparison.OrdinalIgnoreCase) || text.Contains("gap", StringComparison.OrdinalIgnoreCase) || text.Contains("stall", StringComparison.OrdinalIgnoreCase) || text.Contains("differs", StringComparison.OrdinalIgnoreCase) || text.Contains("rejected", StringComparison.OrdinalIgnoreCase) || text.Contains("Wrong", StringComparison.OrdinalIgnoreCase) || text.Contains("Orphan", StringComparison.OrdinalIgnoreCase) || text.Contains("Late", StringComparison.OrdinalIgnoreCase) || text.Contains("Ambiguous", StringComparison.OrdinalIgnoreCase) || text.Contains("failed", StringComparison.OrdinalIgnoreCase) || text.Contains("not ISO", StringComparison.OrdinalIgnoreCase) || text.Contains("sequence", StringComparison.OrdinalIgnoreCase) || text.Contains("no first", StringComparison.OrdinalIgnoreCase) || text.Contains("shorter", StringComparison.OrdinalIgnoreCase)))
            _anomalies.Add(text);
        if (_timeline.Count < 500) _timeline.Add(text);
    }

    private HealthLevel CurrentHealth() => CaptureHealth.Evaluate(new HealthInput
    {
        WriterFailed = _writerFailed,
        Overflows = _queue?.Overflows ?? 0,
        ReassemblyErrors = _reassemblyErrors,
        Dropped = _queue?.Dropped ?? 0,
        Stalled = _stalled,
        CaptureGaps = _captureGaps,
        HsOnly = _hsOnly,
        SwFrames = _swFrames,
    });

    private void OpenWriter(string? path)
    {
        _writer?.Dispose();
        _writer = null;
        _rawPath = null;
        if (string.IsNullOrWhiteSpace(path)) return;
        string chosen = path;
        for (int n = 2; File.Exists(chosen); n++)
        {
            string dir = Path.GetDirectoryName(path) ?? "";
            string name = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            chosen = Path.Combine(dir, $"{name}-{n}{ext}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(chosen)!);
        var stream = new FileStream(chosen, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = false, NewLine = "\n" };
        _rawPath = chosen;
    }

    private void StartWriter()
    {
        _writerCts = new CancellationTokenSource();
        var token = _writerCts.Token;
        _writerTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(50, token); }
                catch (OperationCanceledException) { break; }
                Flush();
            }
        }, token);
    }

    private void FlushLocked()
    {
        if (_queue is null) return;
        while (_queue.TryPeek(out var frame))
        {
            try
            {
                string line = frame.Line();
                if (_writer is not null) _writer.WriteLine(line);
                else _memory.Add(line);
            }
            catch (Exception ex)
            {
                _writerFailed = true;
                Note("capture writer failed: " + ex.Message);
                return;
            }
            _queue.TryDequeue(out _);
        }
        try { _writer?.Flush(); }
        catch (Exception ex)
        {
            _writerFailed = true;
            Note("capture writer failed: " + ex.Message);
        }
    }

    private SessionManifest FinishLocked()
    {
        FlushLocked();
        _tx.Expire(double.MaxValue);
        var manifest = BuildManifest();
        _manifests.Add(manifest);
        if (_manifests.Count > 20) _manifests.RemoveAt(0);
        try
        {
            if (_rawPath is not null)
            {
                string jsonPath = Path.ChangeExtension(_rawPath, ".manifest.json");
                File.WriteAllText(jsonPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception ex) { Note("manifest write failed: " + ex.Message); }
        SaveCatalog();
        try { _writer?.Dispose(); } catch { /* the frames already flushed stay on disk */ }
        _writer = null;
        _open = false;
        _queue = null;
        return manifest;
    }

    private void StopWriterOutside()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (_gate)
        {
            cts = _writerCts;
            task = _writerTask;
            _writerCts = null;
            _writerTask = null;
        }
        try { cts?.Cancel(); } catch { /* already stopped */ }
        try { task?.Wait(1000); } catch { /* the final flush still runs under the lock */ }
        cts?.Dispose();
    }

    private void ClearSession()
    {
        _tx.Clear();
        _iso.DiscardOpen();
        _dpids.Clear();
        _broadcasts.Clear();
        _modules.Clear();
        _ae.Clear();
        _dtcs.Clear();
        _anomalies.Clear();
        _timeline.Clear();
        _memory.Clear();
        _local.Clear();
    }

    private SessionManifest BuildManifest()
    {
        string hash = HashEvidence();
        string note = _hsOnly
            ? "HS-CAN only at the stated bitrate. SW-CAN was not selected, so missing SW-CAN frames are not a fault."
            : _alternate ? "One bus is heard at a time. A quiet block is not the other bus failing." : "";
        return new SessionManifest
        {
            Id = _sessionId,
            Bus = _bus,
            HsOnly = _hsOnly,
            SwCanSelected = !_hsOnly && (_bus == "SW" || _alternate),
            Bitrate = _bitrate,
            Frames = _queue?.Accepted ?? 0,
            Dropped = _queue?.Dropped ?? 0,
            Overflows = _queue?.Overflows ?? 0,
            SwFrames = _swFrames,
            Health = CaptureHealth.Label(CurrentHealth()),
            Sha256 = hash,
            RawPath = _rawPath,
            TxBlocked = _txBlocked,
            Note = note,
        };
    }

    private string HashEvidence()
    {
        try
        {
            if (_rawPath is not null && File.Exists(_rawPath))
            {
                using var read = new FileStream(_rawPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return Convert.ToHexString(SHA256.HashData(read));
            }
            string text = _memory.Count == 0 ? "" : string.Join("\n", _memory) + "\n";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }
        catch (Exception ex)
        {
            _writerFailed = true;
            Note("hash failed: " + ex.Message);
            return "";
        }
    }

    private void SaveCatalog()
    {
        if (_catalogPath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_catalogPath)!);
            File.WriteAllText(_catalogPath, JsonSerializer.Serialize(_catalog.Entries, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Note("catalog save failed: " + ex.Message); }
    }

    private IReadOnlyList<string> CaptureLines()
    {
        return new List<string>
        {
            $"Health {CaptureHealth.Label(CurrentHealth())}",
            _txBlocked ? "TX BLOCKED (silent monitor holds the send path)" : "TX open",
            $"Bus {_bus} · bitrate {_bitrate}",
            _hsOnly ? "HS-CAN only. SW-CAN was not selected. That is not a fault." : _alternate ? "Auto-alternate: one bus at a time." : $"Listening on {_bus}.",
            $"Frames accepted {_queue?.Accepted ?? 0} · dropped {_queue?.Dropped ?? 0} · overflows {_queue?.Overflows ?? 0}",
            $"HS frames {_hsFrames} · SW frames {_swFrames}",
            $"Reassembly errors {_reassemblyErrors} · gaps {_captureGaps}" + (_stalled ? " · stalled" : ""),
            _writerFailed ? "The capture file could not be written. Queued frames were kept." : _rawPath is null ? "No capture file for this session yet." : "Capture file " + _rawPath,
        };
    }

    private IReadOnlyList<string> LiveLines() => _tx.All.TakeLast(40).Select(FormatTx).ToList();

    private IReadOnlyList<string> ModuleLines()
    {
        if (_modules.Count == 0) return new[] { "No module has answered in this session." };
        return _modules.Select(m =>
            $"{m.Bus} {m.RequestId:X3} → {m.ResponseId:X3}" +
            (m.StreamId is { } s ? $" stream {s:X3}" : "") +
            $" · replies {m.Replies} · negatives {m.Negatives}" +
            (m.Vin is null ? "" : " · VIN " + m.Vin) +
            (m.Calibration is null ? "" : " · cal " + m.Calibration)).ToList();
    }

    private List<string> TransactionLines()
    {
        if (_tx.All.Count == 0) return new List<string> { "No diagnostic transactions yet." };
        return _tx.All.TakeLast(200).Select(FormatTx).ToList();
    }

    private static string FormatTx(DiagTransaction tx)
    {
        string req = tx.Request.Length == 0 ? "" : " " + Convert.ToHexString(tx.Request);
        string reply = tx.Reply is { Length: > 0 } r ? " ← " + Convert.ToHexString(r) : "";
        // L6/L7 provenance (PDF §6.4 / §16.3): who originated the request, which action it belongs to,
        // and whether it was a retry — so the audit trail is visible in the Monitor and the export.
        string origin = tx.Origin switch
        {
            TxOrigin.GtScan => " · gtscan",
            TxOrigin.ObservedExternal => " · ext",
            _ => "",
        };
        string retry = tx.RetryIndex > 0 ? $" · retry {tx.RetryIndex}" : "";
        string action = tx.ActionId.Length == 0 ? "" : " · action " + tx.ActionId;
        string note = tx.Note.Length == 0 ? "" : " · " + tx.Note;
        return $"{tx.RequestMs:F0} ms {tx.Bus} {tx.RequestId:X3} {tx.State}{req}{reply}{origin}{retry}{action}{note}";
    }

    private IReadOnlyList<string> LiveDataLines()
    {
        if (_dpids.Hits.Count == 0) return new[] { "No DPID stream frames in this session." };
        return _dpids.Hits.TakeLast(80).Select(h =>
            $"{h.Ms:F0} ms {h.Bus} {h.Module:X3} DPID {h.Dpid:X2} · " +
            (h.Generation is { } g ? $"generation {g}" : "no generation active at this time") +
            " · " + h.PayloadHex).ToList();
    }

    private List<string> DtcLines()
    {
        if (_dtcs.Count == 0) return new List<string> { "No DTC read has been seen. That is not the same as no codes." };
        return _dtcs.TakeLast(80).Select(d => $"{d.Ms:F0} ms {d.Bus} {d.Module:X3} ${d.Service:X2} · {d.State}" + (d.Note.Length == 0 ? "" : " · " + d.Note)).ToList();
    }

    private List<string> DpidLines()
    {
        if (_dpids.All.Count == 0) return new List<string> { "No $2C definition has been seen." };
        return _dpids.All.Select(g =>
            $"gen {g.Generation} at {g.DefinedAtMs:F0} ms {g.Bus} {g.Module:X3} DPID {g.Dpid:X2} · " +
            (g.Dids.Length == 0 ? "no DIDs in the request" : string.Join(" ", g.Dids.Select(d => d.ToString("X4"))))).ToList();
    }

    private IReadOnlyList<string> AeLines()
    {
        if (_ae.Count == 0) return new[] { "No $AE frame has been observed. GT Scan does not transmit $AE." };
        return _ae.TakeLast(80).Select(a => $"{a.Ms:F0} ms {a.Bus} {a.CanId:X3} {a.Hex} · {a.Note}").ToList();
    }

    private IReadOnlyList<string> BroadcastLines()
    {
        if (_broadcasts.Stats.Count == 0) return new[] { "No broadcast frames in this session." };
        return _broadcasts.Stats.OrderByDescending(s => s.Count).Take(80).Select(s =>
        {
            string extra = s.Candidate() is { } c ? " · " + c : "";
            return $"{s.Bus} {s.CanId:X3} · {s.Count} frames · period {s.MeanPeriodMs:F1} ms · jitter {s.JitterMs:F1} ms{extra}";
        }).ToList();
    }

    private IReadOnlyList<string> SessionLines()
    {
        if (_manifests.Count == 0 && !_open) return new[] { "No engine session yet. Start Monitor to capture." };
        var lines = _manifests.Select(FormatManifest).ToList();
        if (_open) lines.Add("Current session is still recording. " + FormatManifest(BuildManifest()));
        return lines;
    }

    private IReadOnlyList<string> CompareLines()
    {
        if (_manifests.Count < 2) return new[] { "Two finished sessions are needed before they can be compared." };
        var a = _manifests[^2];
        var b = _manifests[^1];
        return new[]
        {
            "Earlier " + FormatManifest(a),
            "Later " + FormatManifest(b),
            a.Sha256 == b.Sha256 ? "The raw capture hashes match." : "The raw capture hashes differ.",
            a.HsOnly == b.HsOnly ? "HS-CAN-only is the same on both." : "One session is HS-CAN-only and the other is not. That is a selection, not a fault.",
        };
    }

    private IReadOnlyList<string> ExportLines() => new[]
    {
        _rawPath is null ? "This session has no capture file yet." : "Raw capture " + _rawPath,
        "Export writes transactions, DPID history, DTCs, anomalies and the manifest next to a folder you choose from this page.",
    };

    private IReadOnlyList<string> SettingsLines() => new[]
    {
        "Full Read Mode, when on, transmits only $01 $02 $03 $07 $09 $0A $19 $1A $22 and $3E.",
        "Clear, write, actuator, routine, flash, security, $AE and arbitrary raw frames stay refused while it is on.",
        "It is off unless you turn it on. Actuators and routines keep working while it is off.",
        "TX BLOCKED is shown only while the silent monitor is actually holding the send path.",
        _hsOnly ? "This session is HS-CAN only. SW-CAN was not selected." : "SW-CAN is part of this session only if it was selected.",
        _fingerprint is null ? "No VIN fingerprint yet. Facts stay with this session." : "Fingerprint " + _fingerprint,
    };

    private static string FormatManifest(SessionManifest m) =>
        $"{m.Id} {m.Bus} {(m.HsOnly ? "HS-only" : "SW selected")} {m.Bitrate} bit/s · {m.Frames} frames · {m.Health}" +
        (m.TxBlocked ? " · TX blocked" : "") +
        (m.Sha256.Length >= 16 ? " · " + m.Sha256[..16] : "");

    private static IReadOnlyList<string> Copy(List<string> source) =>
        source.Count == 0 ? new[] { "Nothing recorded." } : source.ToList();
}
