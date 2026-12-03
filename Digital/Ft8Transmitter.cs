using NAudio.Wave;

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Generates and transmits FT8/FT4 slot audio through a NAudio WaveOut device.
/// GFSK synthesis follows the MIT-licensed kgoba/ft8_lib demo (demo/gen_ft8.c).
/// </summary>
public sealed class Ft8Transmitter : IDisposable
{
    private const double GfskConstK = 5.336446; // pi * sqrt(2 / ln(2))
    private const int SampleRateHz = 48_000;

    private readonly object _gate = new();
    private WaveOut? _output;
    private bool _transmitting;
    private bool _pttKeyed;
    private bool _stopRequested;
    private bool _disposed;

    /// <summary>True while a transmission is in progress.</summary>
    public bool IsTransmitting
    {
        get { lock (_gate) return _transmitting; }
    }

    /// <summary>PTT control supplied by the caller (true = key, false = unkey).</summary>
    public Action<bool>? Ptt { get; set; }

    public Action<string>? Log { get; set; }

    /// <summary>
    /// Build a complete, padded slot of 48 kHz float audio for a message.
    /// The signal is centred in the slot with silence on both sides.
    /// </summary>
    public static float[] BuildSlotAudio(
        string message,
        Ft8Protocol protocol,
        int sampleRate = 48000,
        double baseFrequencyHz = 1500)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        byte[] tones = Ft8Encoder.Encode(message, protocol);
        if (tones.Length == 0)
        {
            throw new InvalidOperationException("The encoder produced no tones.");
        }

        double symbolPeriod = protocol == Ft8Protocol.Ft8 ? 0.160 : 0.048;
        double symbolBt = protocol == Ft8Protocol.Ft8 ? 2.0 : 1.0;
        double slotSeconds = protocol == Ft8Protocol.Ft8 ? 15.0 : 7.5;

        int nSpsym = (int)(0.5 + sampleRate * symbolPeriod);
        int waveSamples = tones.Length * nSpsym;
        int slotSamples = (int)(0.5 + sampleRate * slotSeconds);
        int silence = Math.Max(0, (slotSamples - waveSamples) / 2);

        var slot = new float[silence * 2 + waveSamples];
        float[] wave = SynthGfsk(tones, nSpsym, symbolBt, baseFrequencyHz, sampleRate);
        Array.Copy(wave, 0, slot, silence, wave.Length); // leading/trailing samples stay 0
        return slot;
    }

    /// <summary>
    /// Get the leading silence duration (seconds) in the padded slot audio.
    /// This is the time from audio start to the actual signal start.
    /// </summary>
    public static double GetLeadingSilenceSeconds(
        string message,
        Ft8Protocol protocol,
        int sampleRate = 48000)
    {
        byte[] tones = Ft8Encoder.Encode(message, protocol);
        if (tones.Length == 0) return 0;

        double symbolPeriod = protocol == Ft8Protocol.Ft8 ? 0.160 : 0.048;
        double slotSeconds = protocol == Ft8Protocol.Ft8 ? 15.0 : 7.5;

        int nSpsym = (int)(0.5 + sampleRate * symbolPeriod);
        int waveSamples = tones.Length * nSpsym;
        int slotSamples = (int)(0.5 + sampleRate * slotSeconds);
        int silence = Math.Max(0, (slotSamples - waveSamples) / 2);

        return (double)silence / sampleRate;
    }

    /// <summary>Synthesise the modulated part of a transmission (no silence padding).</summary>
    private static float[] SynthGfsk(
        byte[] tones,
        int nSpsym,
        double symbolBt,
        double baseFrequencyHz,
        int sampleRate)
    {
        int nSym = tones.Length;
        int nWave = nSym * nSpsym;

        // The frequency waveform is extended by one symbol on each side so the
        // Gaussian pulse tails of the first and last tone are represented.
        var dphi = new double[nWave + 2 * nSpsym];
        double baseDphi = 2.0 * Math.PI * baseFrequencyHz / sampleRate;
        Array.Fill(dphi, baseDphi);

        var pulse = new double[3 * nSpsym];
        for (int i = 0; i < pulse.Length; i++)
        {
            double t = i / (double)nSpsym - 1.5;
            double arg1 = GfskConstK * symbolBt * (t + 0.5);
            double arg2 = GfskConstK * symbolBt * (t - 0.5);
            pulse[i] = (Erf(arg1) - Erf(arg2)) / 2.0;
        }

        double dphiPeak = 2.0 * Math.PI / nSpsym;
        for (int s = 0; s < nSym; s++)
        {
            int ib = s * nSpsym;
            double toneDphi = dphiPeak * tones[s];
            for (int j = 0; j < pulse.Length; j++)
            {
                dphi[ib + j] += toneDphi * pulse[j];
            }
        }

        // Dummy symbols: first tone before the signal, last tone after it.
        for (int j = 0; j < 2 * nSpsym; j++)
        {
            dphi[j] += dphiPeak * pulse[j + nSpsym] * tones[0];
            dphi[j + nSym * nSpsym] += dphiPeak * pulse[j] * tones[nSym - 1];
        }

        var signal = new float[nWave];
        double phi = 0.0;
        const double TwoPi = 2.0 * Math.PI;
        for (int k = 0; k < nWave; k++)
        {
            signal[k] = (float)Math.Sin(phi);
            phi = (phi + dphi[k + nSpsym]) % TwoPi;
        }

        // Raised-cosine envelope on the first and last eighth of a symbol.
        int nRamp = Math.Max(1, nSpsym / 8);
        for (int i = 0; i < nRamp; i++)
        {
            double env = (1.0 - Math.Cos(TwoPi * i / (2.0 * nRamp))) / 2.0;
            signal[i] *= (float)env;
            signal[nWave - 1 - i] *= (float)env;
        }

        return signal;
    }

    /// <summary>
    /// Abramowitz &amp; Stegun 7.1.26 approximation of the error function
    /// (maximum absolute error 1.5e-7), sufficient for GFSK pulse shaping.
    /// </summary>
    private static double Erf(double x)
    {
        bool negative = x < 0;
        if (negative) x = -x;

        const double p = 0.3275911;
        const double a1 = 0.254829592;
        const double a2 = -0.284496736;
        const double a3 = 1.421413741;
        const double a4 = -1.453152027;
        const double a5 = 1.061405429;

        double t = 1.0 / (1.0 + p * x);
        double result = 1.0 - (((((a5 * t + a4) * t) + a3) * t + a2) * t + a1) * t * Math.Exp(-x * x);
        return negative ? -result : result;
    }

    /// <summary>
    /// Play one slot on <paramref name="outputDeviceIndex"/>, holding PTT for the
    /// duration. Returns when playback finishes or is stopped.
    /// </summary>
    public void Transmit(
        string message,
        Ft8Protocol protocol,
        int outputDeviceIndex,
        double baseFrequencyHz = 1500)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_transmitting)
            {
                Log?.Invoke("Transmission already in progress.");
                return;
            }

            _transmitting = true;
            _stopRequested = false;
        }

        try
        {
            // Synthesise before keying the transmitter, so an encoding failure
            // never leaves the rig keyed.
            float[] audio = BuildSlotAudio(message, protocol, SampleRateHz, baseFrequencyHz);
            byte[] pcm = ToPcm16(audio);

            lock (_gate)
            {
                if (_stopRequested)
                {
                    Log?.Invoke("Transmission cancelled before playback.");
                    return;
                }
            }

            SetPtt(true);

            using var output = new WaveOut
            {
                DeviceNumber = outputDeviceIndex,
                Volume = 1f
            };
            lock (_gate)
            {
                _output = output;
            }

            try
            {
                output.Init(new Pcm16WaveProvider(pcm, SampleRateHz));
                output.Play();
                Log?.Invoke($"Transmitting {protocol} on device {outputDeviceIndex} ({audio.Length / (double)SampleRateHz:F1} s).");
                WaitForPlayback(output);
            }
            finally
            {
                lock (_gate)
                {
                    _output = null;
                }

                try
                {
                    output.Stop();
                }
                catch (Exception ex)
                {
                    Log?.Invoke($"Error stopping audio output: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Transmission error: {ex.Message}");
        }
        finally
        {
            SetPtt(false);
            lock (_gate)
            {
                _transmitting = false;
            }
        }
    }

    /// <summary>Block until playback ends, is stopped, or exceeds a safety timeout.</summary>
    private void WaitForPlayback(WaveOut output)
    {
        long deadline = Environment.TickCount64 + 30_000; // slots are at most 15 s
        while (Environment.TickCount64 < deadline)
        {
            lock (_gate)
            {
                if (_stopRequested) return;
            }

            if (output.PlaybackState != PlaybackState.Playing)
            {
                return;
            }

            Thread.Sleep(20);
        }

        Log?.Invoke("Playback timed out; unkeying transmitter.");
    }

    /// <summary>Immediate halt: stop audio and release PTT.</summary>
    public void Stop()
    {
        WaveOut? output;
        lock (_gate)
        {
            _stopRequested = true;
            output = _output;
        }

        if (output is not null)
        {
            try
            {
                output.Stop();
            }
            catch (Exception ex)
            {
                Log?.Invoke($"Error stopping audio output: {ex.Message}");
            }
        }

        SetPtt(false);
    }

    private void SetPtt(bool key)
    {
        lock (_gate)
        {
            if (key == _pttKeyed)
            {
                return;
            }

            _pttKeyed = key;
        }

        try
        {
            Ptt?.Invoke(key);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"PTT error: {ex.Message}");
        }
    }

    private static byte[] ToPcm16(float[] samples)
    {
        var pcm = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            float clamped = Math.Clamp(samples[i], -1f, 1f);
            short value = (short)Math.Round(clamped * short.MaxValue);
            pcm[i * 2] = (byte)(value & 0xFF);
            pcm[i * 2 + 1] = (byte)((value >> 8) & 0xFF);
        }

        return pcm;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Stop();
    }

    /// <summary>Finite 16-bit mono PCM provider backed by a pre-built slot.</summary>
    private sealed class Pcm16WaveProvider : IWaveProvider
    {
        private readonly byte[] _pcm;
        private int _offset;

        public Pcm16WaveProvider(byte[] pcm, int sampleRate)
        {
            _pcm = pcm;
            WaveFormat = new WaveFormat(sampleRate, 16, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public int Read(Span<byte> buffer)
        {
            int available = _pcm.Length - _offset;
            if (available <= 0 || buffer.Length == 0)
            {
                return 0;
            }

            int written = Math.Min(buffer.Length, available);
            _pcm.AsSpan(_offset, written).CopyTo(buffer);
            _offset += written;
            return written;
        }
    }
}
