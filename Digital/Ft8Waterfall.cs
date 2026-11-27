// Ported from the MIT-licensed kgoba/ft8_lib reference implementation:
//   https://github.com/kgoba/ft8_lib (common/monitor.c, ft8/decode.h)
// Copyright (c) Karlis Goba, YL3JG. MIT license.

namespace FtxDigitalConsole.Digital;

/// <summary>
/// FFT-magnitude waterfall built from 12 kHz mono float samples.
///
/// Port of ft8_lib common/monitor.c (monitor_init/monitor_process) and the
/// ftx_waterfall_t layout from ft8/decode.h. Magnitudes are stored as
/// uint8[block][time_osr][freq_osr][num_bins] with the same 0.5 dB mapping
/// (byte = 2*dB + 240, clamped) used by the reference implementation.
/// </summary>
internal sealed class Ft8Waterfall
{
    private const double Ft8SymbolPeriod = 0.160;
    private const double Ft4SymbolPeriod = 0.048;
    private const double Ft8SlotTime = 15.0;
    private const double Ft4SlotTime = 7.5;

    public Ft8Waterfall(
        float[] samples,
        Ft8Protocol protocol,
        int sampleRate = 12000,
        int timeOsr = 2,
        int freqOsr = 2,
        double fMin = 0.0,
        double fMax = 4000.0)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (timeOsr <= 0) throw new ArgumentOutOfRangeException(nameof(timeOsr));
        if (freqOsr <= 0) throw new ArgumentOutOfRangeException(nameof(freqOsr));

        Protocol = protocol;
        SampleRate = sampleRate;
        TimeOsr = timeOsr;
        FreqOsr = freqOsr;

        SymbolPeriod = protocol == Ft8Protocol.Ft4 ? Ft4SymbolPeriod : Ft8SymbolPeriod;
        double slotTime = protocol == Ft8Protocol.Ft4 ? Ft4SlotTime : Ft8SlotTime;

        BlockSize = (int)(sampleRate * SymbolPeriod);
        SubblockSize = Math.Max(1, BlockSize / timeOsr);
        Nfft = BlockSize * freqOsr;

        MinBin = Math.Max(0, (int)(fMin * SymbolPeriod));
        int maxBin = (int)(fMax * SymbolPeriod) + 1;
        NumBins = Math.Max(1, maxBin - MinBin);
        BlockStride = timeOsr * freqOsr * NumBins;
        MaxBlocks = (int)(slotTime / SymbolPeriod);

        Mag = new byte[MaxBlocks * BlockStride];

        int frames = Math.Min(MaxBlocks, samples.Length / Math.Max(1, BlockSize));
        NumBlocks = frames;

        var frame = new float[Nfft]; // overlapping STFT analysis frame (last_frame in monitor.c)
        int framePos = 0;
        double maxMag = -120.0;

        for (int block = 0; block < frames; block++)
        {
            int offset = block * BlockStride;
            for (int timeSub = 0; timeSub < timeOsr; timeSub++)
            {
                // Shift in one subblock of new samples.
                Array.Copy(frame, SubblockSize, frame, 0, Nfft - SubblockSize);
                for (int i = Nfft - SubblockSize; i < Nfft; i++)
                {
                    frame[i] = framePos < samples.Length ? samples[framePos++] : 0f;
                }

                float[] spectrum = Ft8Fft.Magnitudes(frame, Nfft);
                for (int freqSub = 0; freqSub < freqOsr; freqSub++)
                {
                    for (int bin = 0; bin < NumBins; bin++)
                    {
                        int srcBin = ((bin + MinBin) * freqOsr) + freqSub;
                        float power = srcBin < spectrum.Length
                            ? spectrum[srcBin] * spectrum[srcBin]
                            : 0f;
                        double db = 10.0 * Math.Log10(1e-12 + power);
                        int scaled = (int)(2.0 * db + 240.0);
                        Mag[offset++] = (byte)(scaled < 0 ? 0 : (scaled > 255 ? 255 : scaled));
                        if (db > maxMag) maxMag = db;
                    }
                }
            }
        }

        MaxMagnitudeDb = (float)maxMag;
    }

    /// <summary>FFT magnitudes, byte-encoded as 2*dB + 240 (0..255).</summary>
    public byte[] Mag { get; }

    public int MaxBlocks { get; }
    public int NumBlocks { get; }
    public int NumBins { get; }
    public int TimeOsr { get; }
    public int FreqOsr { get; }
    public int BlockStride { get; }
    public Ft8Protocol Protocol { get; }

    public int SampleRate { get; }
    public int BlockSize { get; }
    public int SubblockSize { get; }
    public int Nfft { get; }
    public int MinBin { get; }
    public double SymbolPeriod { get; }
    public float MaxMagnitudeDb { get; }

    /// <summary>Spacing of one stored waterfall bin, in Hz.</summary>
    public double BinSizeHz => (double)SampleRate * FreqOsr / Nfft;

    /// <summary>Spacing of one raw FFT bin, in Hz.</summary>
    public double FftBinSizeHz => (double)SampleRate / Nfft;

    /// <summary>Flat index into <see cref="Mag"/> for one STFT cell.</summary>
    public int Index(int block, int timeSub, int freqSub, int bin)
    {
        return (((block * TimeOsr) + timeSub) * FreqOsr + freqSub) * NumBins + bin;
    }

    /// <summary>Convert a stored magnitude byte back to decibels.</summary>
    public float MagnitudeDb(int block, int timeSub, int freqSub, int bin)
    {
        int index = Index(block, timeSub, freqSub, bin);
        return (index >= 0 && index < Mag.Length) ? Mag[index] * 0.5f - 120f : -120f;
    }
}
