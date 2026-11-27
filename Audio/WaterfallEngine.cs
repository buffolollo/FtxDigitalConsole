using NAudio.Wave;

namespace FtxDigitalConsole.Audio;

/// <summary>How the input bytes are interpreted as a complex baseband signal.</summary>
public enum SpectrumSource
{
    /// <summary>Stereo capture: left = I, right = Q. Full signed spectrum, no mirror.</summary>
    Iq,
    /// <summary>Mono capture: real samples, one-sided analytic spectrum (no mirror).</summary>
    Mono
}

/// <summary>
/// Captures the radio's USB audio and publishes a signed-frequency FFT magnitude
/// spectrum. Stereo endpoints are treated as I/Q (a true panadapter); mono
/// endpoints use a one-sided analytic spectrum. Frames are produced at 60 Hz
/// with an overlapping Hann window. All buffers are allocated once.
/// </summary>
public sealed class WaterfallEngine : IDisposable
{
    private readonly int _fftSize = 4096;
    private readonly int _hop;
    private readonly float[] _i;
    private readonly float[] _q;
    private readonly float[] _window;
    private readonly float[] _spectrum;
    private WaveIn? _input;
    private byte[] _pcm = Array.Empty<byte>();
    private int _pcmCount;
    private int _channels = 1;
    private int _frameBytes;
    private int _hopBytes;
    private int _duplicateFrames;

    public event Action<float[]>? SpectrumReady;

    public int SampleRate { get; } = 48_000;
    public int FftSize => _fftSize;
    public double BinWidthHz => (double)SampleRate / _fftSize;
    public double FrameRate => (double)SampleRate / _hop;
    public SpectrumSource Source { get; private set; } = SpectrumSource.Mono;
    /// <summary>Spectrum spans -Nyquist..+Nyquist as bins 0..N/2-1 and N/2..N-1.</summary>
    public int SpectrumLength => _spectrum.Length;
    public bool IsRunning { get; private set; }

    public WaterfallEngine()
    {
        _hop = Math.Max(1, SampleRate / 60); // 800 samples => 60 frames/s
        _i = new float[_fftSize];
        _q = new float[_fftSize];
        _window = new float[_fftSize];
        _spectrum = new float[_fftSize];

        for (int k = 0; k < _fftSize; k++)
        {
            _window[k] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * k / (_fftSize - 1))));
        }
    }

    /// <summary>Array slot for a signed audio frequency (wraps negative bins).</summary>
    public int BinIndex(double frequencyHz)
    {
        int k = (int)Math.Round(frequencyHz / BinWidthHz);
        k %= _fftSize;
        return k < 0 ? k + _fftSize : k;
    }

    public void Start(int deviceIndex)
    {
        Stop();

        _channels = WaveIn.GetCapabilities(deviceIndex).Channels >= 2 ? 2 : 1;
        Source = _channels == 2 ? SpectrumSource.Iq : SpectrumSource.Mono;
        _frameBytes = _fftSize * _channels * 2;
        _hopBytes = _hop * _channels * 2;
        _pcm = new byte[_frameBytes + _hopBytes + 16_384];
        _pcmCount = 0;
        _duplicateFrames = 0;

        _input = new WaveIn
        {
            DeviceNumber = deviceIndex,
            WaveFormat = new WaveFormat(SampleRate, 16, _channels),
            // Short callbacks spread the 60 frames/s evenly in time; a 50 ms
            // callback delivered three frames in a burst that the UI dropped.
            BufferMilliseconds = 16
        };
        _input.DataAvailable += OnDataAvailable;
        _input.StartRecording();
        IsRunning = true;
    }

    public void Stop()
    {
        if (_input is not null)
        {
            _input.StopRecording();
            _input.Dispose();
            _input = null;
        }

        IsRunning = false;
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        int offset = 0;
        while (offset < e.BytesRecorded)
        {
            int free = _pcm.Length - _pcmCount;
            if (free <= 0)
            {
                break; // fixed capacity; drop excess rather than grow forever
            }

            int copied = Math.Min(e.BytesRecorded - offset, free);
            Buffer.BlockCopy(e.Buffer, offset, _pcm, _pcmCount, copied);
            _pcmCount += copied;
            offset += copied;

            while (_pcmCount >= _frameBytes)
            {
                ComputeSpectrum();
                SpectrumReady?.Invoke(_spectrum);

                int remaining = _pcmCount - _hopBytes;
                if (remaining > 0)
                {
                    Buffer.BlockCopy(_pcm, _hopBytes, _pcm, 0, remaining);
                }

                _pcmCount = remaining;
            }
        }
    }

    private void ComputeSpectrum()
    {
        Array.Clear(_i, 0, _i.Length);
        Array.Clear(_q, 0, _q.Length);

        int stride = _channels * 2;

        // Remove DC before windowing so a centre spike cannot leak into every bin.
        double dcI = 0, dcQ = 0;
        for (int k = 0; k < _fftSize; k++)
        {
            dcI += BitConverter.ToInt16(_pcm, k * stride);
            if (_channels == 2) dcQ += BitConverter.ToInt16(_pcm, k * stride + 2);
        }

        dcI /= _fftSize;
        dcQ /= _fftSize;

        for (int k = 0; k < _fftSize; k++)
        {
            _i[k] = (float)((BitConverter.ToInt16(_pcm, k * stride) - dcI) * _window[k] / 32768.0);
            if (_channels == 2)
            {
                _q[k] = (float)((BitConverter.ToInt16(_pcm, k * stride + 2) - dcQ) * _window[k] / 32768.0);
            }
        }

        // Many radio endpoints expose two channels that are really duplicate
        // mono audio, not quadrature samples. Feeding those as I/Q produces a
        // false one-sided spectrum. Detect that by correlating the channels.
        if (_channels == 2 && Source == SpectrumSource.Iq)
        {
            double dot = 0, ii = 0, qq = 0;
            for (int k = 0; k < _fftSize; k++)
            {
                dot += _i[k] * _q[k];
                ii += _i[k] * _i[k];
                qq += _q[k] * _q[k];
            }

            float correlation = (float)(dot / (Math.Sqrt(ii * qq) + 1e-12));
            if (correlation > 0.85f)
            {
                if (++_duplicateFrames >= 3) Source = SpectrumSource.Mono;
            }
            else
            {
                _duplicateFrames = 0;
            }
        }

        Fft(_i, _q);

        if (Source == SpectrumSource.Iq)
        {
            // Complex FFT: bins 0..N/2-1 are +0..+24 kHz, bins N/2..N-1 are
            // -24..0 kHz. Signals at +f and -f are independent (no mirror).
            for (int k = 0; k < _fftSize; k++)
            {
                float mag = MathF.Sqrt(_i[k] * _i[k] + _q[k] * _q[k]) / _fftSize;
                _spectrum[k] = Math.Clamp(20f * MathF.Log10(mag + 1e-10f), -140f, 0f);
            }

            // Check what the endpoint actually carries:
            //  - analytic (Hilbert-pair) IQ => energy almost entirely on one side;
            //  - stereo AF / duplicated channels => positive and negative halves
            //    are mirror images, which must not be shown as two RF signals.
            double pos = 0, neg = 0;
            double sumP = 0, sumN = 0, sumPP = 0, sumNN = 0, sumPN = 0;
            int count = _fftSize / 2 - 2;
            for (int k = 1; k < _fftSize / 2 - 1; k++)
            {
                float p = _spectrum[k];
                float n = _spectrum[_fftSize - k];
                pos += p;
                neg += n;
                sumP += p; sumN += n; sumPP += p * p; sumNN += n * n; sumPN += p * n;
            }

            double meanP = sumP / count, meanN = sumN / count;
            double varP = sumPP / count - meanP * meanP;
            double varN = sumNN / count - meanN * meanN;
            double covPN = sumPN / count - meanP * meanN;
            double symmetry = covPN / (Math.Sqrt(Math.Max(0, varP * varN)) + 1e-9);
            bool oneSided = (pos - neg) / count > 12.0;

            if (oneSided || symmetry > 0.8)
            {
                Source = SpectrumSource.Mono;
                ComputeMonoSpectrum();
            }

            return;
        }

        ComputeMonoSpectrum();
    }

    /// <summary>One-sided analytic spectrum from the real (I) channel, with a
    /// noise-floor texture in the unused half instead of a mirrored copy.</summary>
    private void ComputeMonoSpectrum()
    {
        float noise = -120f;
        for (int k = _fftSize * 3 / 8; k < _fftSize / 2; k++)
        {
            float mag = MathF.Sqrt(_i[k] * _i[k] + _q[k] * _q[k]) * 2f / _fftSize;
            noise += 20f * MathF.Log10(mag + 1e-10f);
        }

        noise /= _fftSize / 8f;

        for (int k = 0; k < _fftSize; k++)
        {
            if (k == 0 || k == _fftSize / 2)
            {
                float mag = MathF.Sqrt(_i[k] * _i[k] + _q[k] * _q[k]) / _fftSize;
                _spectrum[k] = Math.Clamp(20f * MathF.Log10(mag + 1e-10f), -140f, 0f);
            }
            else if (k < _fftSize / 2)
            {
                float mag = MathF.Sqrt(_i[k] * _i[k] + _q[k] * _q[k]) * 2f / _fftSize;
                _spectrum[k] = Math.Clamp(20f * MathF.Log10(mag + 1e-10f), -140f, 0f);
            }
            else
            {
                // Low but visible noise grain (not a flat black cutout).
                _spectrum[k] = noise + 12f + (k % 11) * 1.7f;
            }
        }
    }

    private static void Fft(float[] re, float[] im)
    {
        int n = re.Length;

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int length = 2; length <= n; length <<= 1)
        {
            double angle = -2.0 * Math.PI / length;
            float wr = (float)Math.Cos(angle);
            float wi = (float)Math.Sin(angle);

            for (int i = 0; i < n; i += length)
            {
                float cr = 1f, ci = 0f;
                for (int k = 0; k < length / 2; k++)
                {
                    int a = i + k;
                    int b = a + length / 2;
                    float tr = re[b] * cr - im[b] * ci;
                    float ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;

                    float nextR = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = nextR;
                }
            }
        }
    }

    public void Dispose() => Stop();
}
