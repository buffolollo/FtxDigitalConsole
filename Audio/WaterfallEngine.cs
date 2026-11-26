using System.IO;
using NAudio.Wave;

namespace FtxDigitalConsole.Audio;

/// <summary>
/// Captures mono audio and publishes FFT magnitude frames for a waterfall.
/// Transport-agnostic: the consumer decides how to colour and scroll them.
/// </summary>
public sealed class WaterfallEngine : IDisposable
{
    private WaveIn? _input;
    private byte[] _buffer = Array.Empty<byte>();
    private int _bufferCount;
    private readonly int _fftSize = 2048;

    public event Action<float[]>? SpectrumReady;
    public int SampleRate { get; } = 48_000;
    public int FftSize => _fftSize;
    public double BinWidthHz => (double)SampleRate / _fftSize;
    public bool IsRunning { get; private set; }

    public void Start(int deviceIndex)
    {
        Stop();
        _buffer = new byte[_fftSize * 2 * 4];
        _bufferCount = 0;

        _input = new WaveIn
        {
            DeviceNumber = deviceIndex,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = 50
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
        int needed = _fftSize * 2;
        int total = _bufferCount + e.BytesRecorded;
        if (total < needed)
        {
            Buffer.BlockCopy(e.Buffer, 0, _buffer, _bufferCount, e.BytesRecorded);
            _bufferCount = total;
            return;
        }

        // Fill one frame from existing bytes + the new callback data.
        Buffer.BlockCopy(e.Buffer, 0, _buffer, _bufferCount, needed - _bufferCount);

        float[] spectrum = ComputeSpectrum(_buffer, needed);
        SpectrumReady?.Invoke(spectrum);

        int remainder = total - needed;
        if (remainder > 0)
        {
            Buffer.BlockCopy(_buffer, needed, _buffer, 0, remainder);
        }

        _bufferCount = remainder;
    }

    private float[] ComputeSpectrum(byte[] pcm, int byteCount)
    {
        float[] re = new float[_fftSize];
        float[] im = new float[_fftSize];

        for (int i = 0; i < _fftSize; i++)
        {
            int index = i * 2;
            short sample = BitConverter.ToInt16(pcm, index);
            double window = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (_fftSize - 1)));
            re[i] = sample * (float)window / 32768f;
        }

        Fft(re, im);

        // Publish raw dB values so the renderer can apply automatic gain/AGC.
        float[] spectrum = new float[_fftSize / 2];
        for (int i = 0; i < spectrum.Length; i++)
        {
            double magnitude = Math.Sqrt(re[i] * re[i] + im[i] * im[i]) / _fftSize;
            spectrum[i] = (float)Math.Clamp(20.0 * Math.Log10(magnitude + 1e-10), -140.0, 0.0);
        }

        return spectrum;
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
