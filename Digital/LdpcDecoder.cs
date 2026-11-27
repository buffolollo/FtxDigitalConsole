// Ported from the MIT-licensed kgoba/ft8_lib C reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/ldpc.c: bp_decode)
// Copyright (c) Karlis Goba, YL3JG. MIT license.
//
// codeword[i] = log(P(x=0) / P(x=1)). Indices in the C parity tables are
// 1-origin; every table lookup below subtracts 1 exactly as the C code does.

namespace FtxDigitalConsole.Digital;

/// <summary>LDPC(174,91) belief-propagation decoder for FT8/FT4.</summary>
internal static class Ldpc
{
    /// <summary>
    /// Decode 174 log-likelihood values into 174 hard bits (0/1) in
    /// <paramref name="plain174"/>. Returns true when every LDPC parity check passes.
    /// </summary>
    public static bool Decode(float[] codeword174, int maxIterations, byte[] plain174)
    {
        ArgumentNullException.ThrowIfNull(codeword174);
        ArgumentNullException.ThrowIfNull(plain174);
        if (codeword174.Length < Ft8Constants.FTX_LDPC_N)
            throw new ArgumentException("Codeword must contain 174 log-likelihoods.", nameof(codeword174));
        if (plain174.Length < Ft8Constants.FTX_LDPC_N)
            throw new ArgumentException("Output must contain 174 bits.", nameof(plain174));

        const int n = Ft8Constants.FTX_LDPC_N;
        const int mCount = Ft8Constants.FTX_LDPC_M;

        // Messages: variable nodes -> check nodes, and check nodes -> variable nodes.
        var tov = new float[n, 3];
        var toc = new float[mCount, 7];

        int minErrors = mCount;

        for (int iter = 0; iter < maxIterations; ++iter)
        {
            // Hard decision (tov == 0 on the first iteration).
            int plainSum = 0;
            for (int ni = 0; ni < n; ++ni)
            {
                float vote = codeword174[ni] + tov[ni, 0] + tov[ni, 1] + tov[ni, 2];
                plain174[ni] = vote > 0 ? (byte)1 : (byte)0;
                plainSum += plain174[ni];
            }

            // The all-zero message is prohibited by the LDPC code.
            if (plainSum == 0)
                break;

            int errors = CountErrors(plain174);
            if (errors < minErrors)
            {
                minErrors = errors;
                if (errors == 0)
                    break; // Found a perfect answer.
            }

            // Send messages from bits to check nodes.
            for (int m = 0; m < mCount; ++m)
            {
                for (int nIdx = 0; nIdx < Ft8Constants.kFTX_LDPC_NumRows[m]; ++nIdx)
                {
                    int ni = Ft8Constants.kFTX_LDPC_Nm[m][nIdx] - 1;
                    float tnm = codeword174[ni];
                    for (int mIdx = 0; mIdx < 3; ++mIdx)
                    {
                        if (Ft8Constants.kFTX_LDPC_Mn[ni][mIdx] - 1 != m)
                            tnm += tov[ni, mIdx];
                    }
                    toc[m, nIdx] = FastTanh(-tnm / 2.0f);
                }
            }

            // Send messages from check nodes to variable nodes.
            for (int ni = 0; ni < n; ++ni)
            {
                for (int mIdx = 0; mIdx < 3; ++mIdx)
                {
                    int m = Ft8Constants.kFTX_LDPC_Mn[ni][mIdx] - 1;
                    float tmn = 1.0f;
                    for (int nIdx = 0; nIdx < Ft8Constants.kFTX_LDPC_NumRows[m]; ++nIdx)
                    {
                        if (Ft8Constants.kFTX_LDPC_Nm[m][nIdx] - 1 != ni)
                            tmn *= toc[m, nIdx];
                    }
                    tov[ni, mIdx] = -2.0f * FastAtanh(tmn);
                }
            }
        }

        return minErrors == 0;
    }

    /// <summary>Count failing LDPC parity checks for a 174-bit hard decision.</summary>
    private static int CountErrors(byte[] codeword)
    {
        int errors = 0;
        for (int m = 0; m < Ft8Constants.FTX_LDPC_M; ++m)
        {
            byte x = 0;
            for (int i = 0; i < Ft8Constants.kFTX_LDPC_NumRows[m]; ++i)
                x ^= codeword[Ft8Constants.kFTX_LDPC_Nm[m][i] - 1];
            if (x != 0)
                ++errors;
        }
        return errors;
    }

    // Rational approximations from kgoba/ft8_lib (ldpc.c, fast_tanh/fast_atanh).
    private static float FastTanh(float x)
    {
        if (x < -4.97f)
            return -1.0f;
        if (x > 4.97f)
            return 1.0f;

        float x2 = x * x;
        float a = x * (945.0f + x2 * (105.0f + x2));
        float b = 945.0f + x2 * (420.0f + x2 * 15.0f);
        return a / b;
    }

    private static float FastAtanh(float x)
    {
        float x2 = x * x;
        float a = x * (945.0f + x2 * (-735.0f + x2 * 64.0f));
        float b = 945.0f + x2 * (-1050.0f + x2 * 225.0f);
        return a / b;
    }
}
