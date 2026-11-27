// Ported from the MIT-licensed kgoba/ft8_lib reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/decode.c, ft8/constants.c)
// Copyright (c) Karlis Goba, YL3JG. MIT license.

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Native C# port of the ft8_lib ft8/decode.c receive pipeline:
/// waterfall -&gt; Costas candidates -&gt; soft likelihoods -&gt; LDPC -&gt; CRC.
/// No audio text unpacking happens here; only raw 91-bit payloads are returned.
/// </summary>
public static class Ft8Decoder
{
    private const int LdpcN = Ft8Constants.FTX_LDPC_N;
    private const int LdpcK = Ft8Constants.FTX_LDPC_K;
    private const int LdpcMaxIterations = 50;
    private const int MaxCandidates = 200;
    private const int MinCandidateScore = 6;

    /// <summary>
    /// Decode one complete slot of 12000 Hz mono float samples.
    /// </summary>
    public static List<Ft8RawDecode> Decode(float[] samples12k, Ft8Protocol protocol)
    {
        ArgumentNullException.ThrowIfNull(samples12k);

        var decoded = new List<Ft8RawDecode>();
        if (samples12k.Length == 0)
            return decoded;

        var waterfall = new Ft8Waterfall(samples12k, protocol);
        List<Ft8Candidate> candidates = Ft8Sync.FindCandidates(waterfall, MaxCandidates, MinCandidateScore);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var log174 = new float[LdpcN];
        var plain174 = new byte[LdpcN];

        foreach (Ft8Candidate candidate in candidates)
        {
            Array.Clear(log174);
            ExtractLikelihood(waterfall, candidate, log174);
            NormalizeLogLikelihood(log174);

            Array.Clear(plain174);
            if (!Ldpc.Decode(log174, LdpcMaxIterations, plain174))
                continue;

            byte[] a91 = PackBits(plain174, LdpcK);
            int crcExtracted = ExtractCrc(a91);

            // The CRC occupies 14 bits after the 77-bit source-encoded message;
            // clear it before recomputing over the 82 message bits (96 - 14).
            a91[9] &= 0xF8;
            a91[10] = 0x00;
            int crcCalculated = ComputeCrc(a91, 82);
            if (crcExtracted != crcCalculated)
                continue;

            // Return the raw first 91 packed bits (ft8_lib's a91). Ft8Message
            // applies the FT4 whitening XOR itself when it unpacks the payload.
            var payload = new byte[12];
            for (int i = 0; i < payload.Length; i++)
                payload[i] = a91[i];

            string key = Convert.ToHexString(payload);
            if (!seen.Add(key))
                continue;

            double freqHz = ((candidate.FreqOffset * waterfall.FreqOsr) + candidate.FreqSub)
                * waterfall.FftBinSizeHz;
            double timeSec = (candidate.TimeOffset + (candidate.TimeSub / (double)waterfall.TimeOsr))
                * waterfall.SymbolPeriod;

            decoded.Add(new Ft8RawDecode
            {
                Payload91 = payload,
                Snr = EstimateSnr(waterfall, candidate),
                FrequencyHz = freqHz,
                TimeSec = timeSec,
                Hash = crcCalculated,
                Protocol = protocol
            });
        }

        return decoded;
    }

    /// <summary>ft8_extract_likelihood / ft4_extract_likelihood from decode.c.</summary>
    private static void ExtractLikelihood(Ft8Waterfall wf, Ft8Candidate cand, float[] log174)
    {
        bool isFt4 = wf.Protocol == Ft8Protocol.Ft4;
        int numDataSymbols = isFt4 ? 87 : 58; // FT4_ND / FT8_ND
        int magBase = (((cand.TimeOffset * wf.TimeOsr) + cand.TimeSub) * wf.FreqOsr + cand.FreqSub)
            * wf.NumBins + cand.FreqOffset;
        int tones = isFt4 ? 4 : 8;

        for (int k = 0; k < numDataSymbols; k++)
        {
            int symIdx;
            int bitIdx;
            if (isFt4)
            {
                symIdx = k + (k < 29 ? 5 : (k < 58 ? 9 : 13));
                bitIdx = 2 * k;
            }
            else
            {
                symIdx = k + (k < 29 ? 7 : 14);
                bitIdx = 3 * k;
            }

            int block = cand.TimeOffset + symIdx;
            int offset = magBase + (symIdx * wf.BlockStride);
            if (block < 0 || block >= wf.NumBlocks || offset < 0 || offset + tones > wf.Mag.Length)
            {
                int bits = isFt4 ? 2 : 3;
                for (int b = 0; b < bits; b++) log174[bitIdx + b] = 0f;
                continue;
            }

            if (isFt4)
                ExtractFt4Symbol(wf.Mag, offset, log174, bitIdx);
            else
                ExtractFt8Symbol(wf.Mag, offset, log174, bitIdx);
        }
    }

    /// <summary>Unnormalized log-likelihoods for one 8-tone FT8 symbol.</summary>
    private static void ExtractFt8Symbol(byte[] mag, int offset, float[] log174, int bitIdx)
    {
        Span<float> s2 = stackalloc float[8];
        for (int j = 0; j < 8; j++)
            s2[j] = mag[offset + Ft8Constants.kFT8_CodeMap[j]] * 0.5f - 120f;

        log174[bitIdx + 0] = Max4(s2[4], s2[5], s2[6], s2[7]) - Max4(s2[0], s2[1], s2[2], s2[3]);
        log174[bitIdx + 1] = Max4(s2[2], s2[3], s2[6], s2[7]) - Max4(s2[0], s2[1], s2[4], s2[5]);
        log174[bitIdx + 2] = Max4(s2[1], s2[3], s2[5], s2[7]) - Max4(s2[0], s2[2], s2[4], s2[6]);
    }

    /// <summary>Unnormalized log-likelihoods for one 4-tone FT4 symbol.</summary>
    private static void ExtractFt4Symbol(byte[] mag, int offset, float[] log174, int bitIdx)
    {
        Span<float> s2 = stackalloc float[4];
        for (int j = 0; j < 4; j++)
            s2[j] = mag[offset + Ft8Constants.kFT4_CodeMap[j]] * 0.5f - 120f;

        log174[bitIdx + 0] = Max2(s2[2], s2[3]) - Max2(s2[0], s2[1]);
        log174[bitIdx + 1] = Max2(s2[1], s2[3]) - Max2(s2[0], s2[2]);
    }

    /// <summary>ftx_normalize_logl from decode.c (with a guard for silent input).</summary>
    private static void NormalizeLogLikelihood(float[] log174)
    {
        double sum = 0.0, sum2 = 0.0;
        for (int i = 0; i < LdpcN; i++)
        {
            sum += log174[i];
            sum2 += (double)log174[i] * log174[i];
        }

        double invN = 1.0 / LdpcN;
        double variance = (sum2 - (sum * sum * invN)) * invN;
        if (!double.IsFinite(variance) || variance <= 1e-9)
            return;

        float norm = (float)Math.Sqrt(24.0 / variance);
        for (int i = 0; i < LdpcN; i++)
            log174[i] *= norm;
    }

    private static byte[] PackBits(byte[] bits, int numBits)
    {
        var packed = new byte[(numBits + 7) / 8];
        byte mask = 0x80;
        int byteIdx = 0;
        for (int i = 0; i < numBits; i++)
        {
            if (bits[i] != 0)
                packed[byteIdx] |= mask;
            mask >>= 1;
            if (mask == 0)
            {
                mask = 0x80;
                byteIdx++;
            }
        }
        return packed;
    }

    /// <summary>
    /// Rough SNR (dB) from the candidate's Costas tone energy versus the
    /// waterfall noise floor; falls back to the sync score when unavailable.
    /// </summary>
    private static int EstimateSnr(Ft8Waterfall wf, Ft8Candidate cand)
    {
        bool isFt4 = wf.Protocol == Ft8Protocol.Ft4;
        double signalSum = 0.0;
        int signalCount = 0;
        int groups = isFt4 ? 4 : 3;
        int groupLen = isFt4 ? 4 : 7;

        for (int m = 0; m < groups; m++)
        {
            for (int k = 0; k < groupLen; k++)
            {
                int relative = isFt4 ? (1 + (33 * m) + k) : (36 * m) + k;
                int block = cand.TimeOffset + relative;
                if (block < 0 || block >= wf.NumBlocks) continue;
                int sm = isFt4 ? Ft8Constants.kFT4_Costas[m][k] : Ft8Constants.kFT8_Costas[k];
                if (cand.FreqOffset + sm >= wf.NumBins) continue;

                signalSum += wf.MagnitudeDb(block, cand.TimeSub, cand.FreqSub, cand.FreqOffset + sm);
                signalCount++;
            }
        }

        double noiseSum = 0.0;
        int noiseCount = 0;
        for (int block = 0; block < wf.NumBlocks; block += 3)
        {
            for (int bin = 0; bin < wf.NumBins; bin += 3)
            {
                noiseSum += wf.Mag[wf.Index(block, 0, 0, bin)] * 0.5 - 120.0;
                noiseCount++;
            }
        }

        double snr = signalCount > 0 && noiseCount > 0
            ? (signalSum / signalCount) - (noiseSum / noiseCount)
            : cand.Score * 0.5;
        if (!double.IsFinite(snr))
            snr = cand.Score * 0.5;

        return (int)Math.Round(Math.Clamp(snr, -30.0, 60.0));
    }

    private static float Max2(float a, float b) => a >= b ? a : b;

    private static float Max4(float a, float b, float c, float d) => Max2(Max2(a, b), Max2(c, d));

    private static ushort ExtractCrc(byte[] a91) => Ft8Crc.Extract(a91);

    private static ushort ComputeCrc(byte[] data, int numBits) => Ft8Crc.Compute(data, numBits);
}
