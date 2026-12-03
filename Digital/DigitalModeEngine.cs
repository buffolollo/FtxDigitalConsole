using FtxDigitalConsole.Audio;
using NAudio.Wave;

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Captures the radio's receive audio and feeds complete FT8/FT4 slots to the
/// native C# decoder. Audio is captured at 48 kHz and decimated to the 12 kHz
/// rate the decoder expects. Decoding runs off the UI thread.
/// 
/// CRITICAL: Slots are synchronized to UTC 15-second boundaries (FT8) or
/// 7.5-second boundaries (FT4). The first slot starts at the next period
/// boundary after Start() is called.
/// </summary>
public sealed class DigitalModeEngine : IDisposable
{
    private readonly object _gate = new();
    private readonly List<short> _samples = new();
    private WaveIn? _input;
    private Action<Action>? _ui;
    private Ft8Protocol _protocol = Ft8Protocol.Ft8;
    private long _dialHz;
    private bool _decoding;
    private bool _running;
    private bool _disposed;
    private long _slotsDecoded;

    // UTC synchronization
    private long _slotStartTicksUtc;      // UTC ticks when current slot window started
    private long _samplesPerSlot;         // samples per slot at 48kHz
    private long _samplesPerPeriod;       // samples per TX/RX period (same as slot)
    private bool _waitingForSync = true;  // true until first period boundary

    public event Action<IReadOnlyList<Ft8DecodeResult>>? DecodesReady;
    public event Action<string>? Log;
    /// <summary>One completed slot: slot number, decode count, input RMS in dBFS
    /// and the strongest spectral peak in the 0-4000 Hz decode band.</summary>
    public event Action<long, int, double, double>? SlotInfo;

    public bool IsRunning => _running;
    public Ft8Protocol Protocol => _protocol;
    public int SampleRate => 48_000;

    private double SlotSeconds => _protocol == Ft8Protocol.Ft8 ? 15.0 : 7.5;

    public void SetUiDispatcher(Action<Action> ui) => _ui = ui;

    public void Start(int deviceIndex, Ft8Protocol protocol, long dialHz)
    {
        Stop();
        _protocol = protocol;
        _dialHz = dialHz;
        _slotsDecoded = 0;
        _waitingForSync = true;

        // Calculate samples per slot/period at 48kHz
        _samplesPerSlot = (long)(SampleRate * SlotSeconds);
        _samplesPerPeriod = _samplesPerSlot;

        lock (_gate)
        {
            _samples.Clear();
        }

        _input = new WaveIn
        {
            DeviceNumber = deviceIndex,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = 100
        };
        _input.DataAvailable += OnDataAvailable;
        _input.StartRecording();
        _running = true;
        
        // Compute when the next UTC period boundary occurs
        RecomputeSlotStartTicks();
        
        Log?.Invoke($"FT8/FT4 decoder started on {AudioEngine.InputDevices().ElementAtOrDefault(deviceIndex) ?? "input " + deviceIndex}");
        Log?.Invoke($"Slot sync: {SlotSeconds}s periods, waiting for UTC boundary...");
    }

    private void RecomputeSlotStartTicks()
    {
        // Calculate ticks of the next UTC period boundary (00, 15, 30, 45 for FT8)
        long periodTicks = (long)(TimeSpan.TicksPerSecond * SlotSeconds);
        long nowTicks = DateTime.UtcNow.Ticks;
        long ticksSinceEpoch = nowTicks % (24 * 60 * 60 * TimeSpan.TicksPerSecond); // ticks since midnight UTC
        long nextBoundary = ((ticksSinceEpoch / periodTicks) + 1) * periodTicks;
        _slotStartTicksUtc = nowTicks - ticksSinceEpoch + nextBoundary;
    }

    public void Stop()
    {
        if (_input is not null)
        {
            _input.StopRecording();
            _input.Dispose();
            _input = null;
        }

        _running = false;
        lock (_gate)
        {
            _samples.Clear();
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_disposed || e.BytesRecorded < 2)
        {
            return;
        }

        int count = e.BytesRecorded / 2;
        lock (_gate)
        {
            for (int i = 0; i < count; i++)
            {
                _samples.Add((short)(e.Buffer[i * 2] | (e.Buffer[i * 2 + 1] << 8)));
            }

            // Check if we've crossed a UTC period boundary
            long nowTicks = DateTime.UtcNow.Ticks;
            if (_waitingForSync && nowTicks >= _slotStartTicksUtc)
            {
                // First boundary reached - discard any pre-boundary samples
                _samples.Clear();
                _waitingForSync = false;
                Log?.Invoke($"UTC sync acquired at {DateTime.UtcNow:HH:mm:ss.fff}");
            }

            if (!_waitingForSync)
            {
                while (_samples.Count >= _samplesPerSlot && !_decoding)
                {
                    var slot = new short[_samplesPerSlot];
                    _samples.CopyTo(0, slot, 0, (int)_samplesPerSlot);
                    _samples.RemoveRange(0, (int)_samplesPerSlot);
                    _decoding = true;
                    
                    // Capture the exact UTC start time of this slot
                    long slotStartTicks = _slotStartTicksUtc;
                    _slotStartTicksUtc += _samplesPerPeriod * TimeSpan.TicksPerSecond / SampleRate;
                    
                    var protocol = _protocol;
                    long dial = _dialHz;
                    _ = Task.Run(() => DecodeSlot(slot, protocol, dial, slotStartTicks));
                }
            }
        }
    }

    private void DecodeSlot(short[] pcm, Ft8Protocol protocol, long dialHz, long slotStartTicksUtc)
    {
        long slotNumber = Interlocked.Increment(ref _slotsDecoded);
        double sumSquares = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            float s = pcm[i] / 32768f;
            sumSquares += s * s;
        }

        double rmsDb = 20.0 * Math.Log10(Math.Sqrt(sumSquares / pcm.Length) + 1e-9);
        float[] analysis = Decimate(pcm);
        double peakHz = PeakFrequency(analysis);

        // Convert slot start ticks to DateTime
        DateTime slotStartUtc = new DateTime(slotStartTicksUtc, DateTimeKind.Utc);

        try
        {
            IReadOnlyList<Ft8RawDecode> raw = Ft8Decoder.Decode(analysis, protocol);
            var results = new List<Ft8DecodeResult>(raw.Count);
            foreach (Ft8RawDecode item in raw)
            {
                string text = Ft8Message.Unpack(item.Payload91, protocol);
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string call = parts.FirstOrDefault(p => LooksLikeCall(p)) ?? string.Empty;
                string grid = parts.FirstOrDefault(p => p.Length >= 4 && p.Length <= 6 &&
                    p[0] >= 'A' && p[0] <= 'R' && p[1] >= 'A' && p[1] <= 'R' &&
                    char.IsDigit(p[2]) && char.IsDigit(p[3])) ?? string.Empty;

                string upper = text.ToUpperInvariant();
                string rowKind = upper.StartsWith("CQ") ? "CQ"
                    : upper.EndsWith("73") || upper.Contains("RR73") ? "73"
                    : upper.Contains("73") ? "73"
                    : "QSO";

                results.Add(new Ft8DecodeResult
                {
                    Message = text,
                    Callsign = call,
                    Grid = grid,
                    Snr = item.Snr,
                    FrequencyHz = dialHz + item.FrequencyHz,
                    OffsetHz = item.FrequencyHz,
                    TimeSec = item.TimeSec,
                    Protocol = protocol,
                    ReceivedAt = DateTime.UtcNow,
                    SlotStartUtc = slotStartUtc,
                    RowKind = rowKind
                });
            }

            Dispatch(() =>
            {
                SlotInfo?.Invoke(slotNumber, results.Count, rmsDb, peakHz);
                if (results.Count > 0) DecodesReady?.Invoke(results);
            });
        }
        catch (Exception ex)
        {
            Dispatch(() => Log?.Invoke($"Decode error: {ex.Message}"));
        }
        finally
        {
            lock (_gate)
            {
                _decoding = false;
            }
        }
    }

    /// <summary>Strongest tone in the FT8/FT4 decode band, for diagnostics.</summary>
    private static double PeakFrequency(float[] samples12k)
    {
        int n = 4096;
        if (samples12k.Length < n) return 0;
        var re = new float[n];
        var im = new float[n];
        int start = samples12k.Length / 2 - n / 2;
        Array.Copy(samples12k, start, re, 0, n);
        Ft8Fft.Transform(re, im);

        double binHz = 12_000.0 / n;
        int limit = (int)(4_000.0 / binHz);
        float best = 0;
        int bestBin = 0;
        for (int k = 1; k < limit; k++)
        {
            float power = re[k] * re[k] + im[k] * im[k];
            if (power > best) { best = power; bestBin = k; }
        }

        return bestBin * binHz;
    }

    private static float[] Decimate(short[] pcm)
    {
        var result = new float[pcm.Length / 4];
        for (int i = 0, o = 0; i + 3 < pcm.Length; i += 4, o++)
        {
            result[o] = (pcm[i] + pcm[i + 1] + pcm[i + 2] + pcm[i + 3]) / (4f * 32768f);
        }

        return result;
    }

    private static bool LooksLikeCall(string token)
    {
        if (token.Length < 3 || token.Length > 12)
        {
            return false;
        }

        bool digit = false;
        foreach (char c in token)
        {
            if (char.IsDigit(c)) digit = true;
            else if (!(c >= 'A' && c <= 'Z') && c != '/' && c != '-') return false;
        }

        return digit;
    }

    private void Dispatch(Action action)
    {
        if (_ui is not null)
        {
            _ui(action);
        }
        else
        {
            action();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
