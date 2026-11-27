// Ported from the MIT-licensed kgoba/ft8_lib reference implementation:
//   https://github.com/kgoba/ft8_lib (common/monitor.c, fft/kiss_fft.c)
// Copyright (c) Karlis Goba, YL3JG. MIT license.

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Small dependency-free complex FFT used by the FT8/FT4 waterfall.
/// Power-of-two lengths use an in-place iterative radix-2 Cooley-Tukey FFT.
/// The non-power-of-two lengths used by the reference decoder (3840 for FT8 and
/// 1152 for FT4 at 12 kHz with freq_osr=2) are handled with Bluestein's chirp
/// convolution so that the bin grid matches ft8_lib exactly.
/// </summary>
internal static class Ft8Fft
{
    /// <summary>In-place complex FFT (forward transform, exp(-2*pi*i*j*k/n)).</summary>
    public static void Transform(float[] re, float[] im)
    {
        ArgumentNullException.ThrowIfNull(re);
        ArgumentNullException.ThrowIfNull(im);
        if (re.Length != im.Length)
            throw new ArgumentException("Real and imaginary arrays must have the same length.", nameof(im));

        int n = re.Length;
        if (n <= 1)
            return;

        if ((n & (n - 1)) == 0)
            Radix2(re, im, inverse: false);
        else
            Bluestein(re, im, n);
    }

    /// <summary>
    /// Hann-windowed half-spectrum magnitudes (DC through Nyquist, inclusive).
    /// The window includes the reference 2/nfft normalization, so squaring a
    /// returned value gives the same power that monitor.c feeds into its dB
    /// conversion.
    /// </summary>
    public static float[] Magnitudes(float[] input, int fftSize)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (fftSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(fftSize));

        var re = new float[fftSize];
        var im = new float[fftSize];
        int copy = Math.Min(input.Length, fftSize);
        float norm = 2f / fftSize;
        for (int i = 0; i < copy; i++)
        {
            double hann = Math.Sin(Math.PI * i / fftSize);
            re[i] = input[i] * norm * (float)(hann * hann);
        }

        Transform(re, im);

        int half = fftSize / 2 + 1;
        var result = new float[half];
        for (int i = 0; i < half; i++)
        {
            result[i] = MathF.Sqrt(re[i] * re[i] + im[i] * im[i]);
        }
        return result;
    }

    private static void Radix2(float[] re, float[] im, bool inverse)
    {
        int n = re.Length;

        // Bit-reversal permutation.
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

        double sign = inverse ? 2.0 * Math.PI : -2.0 * Math.PI;
        for (int len = 2; len <= n; len <<= 1)
        {
            int halfLen = len >> 1;
            double angle = sign / len;
            float stepCos = (float)Math.Cos(angle);
            float stepSin = (float)Math.Sin(angle);
            for (int start = 0; start < n; start += len)
            {
                // Twiddles restart at 1 for every butterfly group.
                double wr = 1.0, wi = 0.0;
                for (int j = 0; j < halfLen; j++)
                {
                    int a = start + j;
                    int b = a + halfLen;
                    float vr = (float)(re[b] * wr - im[b] * wi);
                    float vi = (float)(re[b] * wi + im[b] * wr);
                    float ur = re[a], ui = im[a];
                    re[a] = ur + vr;
                    im[a] = ui + vi;
                    re[b] = ur - vr;
                    im[b] = ui - vi;

                    double next = wr * stepCos - wi * stepSin;
                    wi = wr * stepSin + wi * stepCos;
                    wr = next;
                }
            }
        }

        if (inverse)
        {
            float scale = 1f / n;
            for (int i = 0; i < n; i++)
            {
                re[i] *= scale;
                im[i] *= scale;
            }
        }
    }

    /// <summary>Chirp-z convolution for arbitrary (non power-of-two) DFT lengths.</summary>
    private static void Bluestein(float[] re, float[] im, int n)
    {
        int m = 1;
        while (m < 2 * n - 1)
            m <<= 1;

        var ar = new float[m];
        var ai = new float[m];
        var br = new float[m];
        var bi = new float[m];

        // b[k] = exp(-i*pi*k^2/n); h[k] = conj(b[k]) = exp(+i*pi*k^2/n).
        // h is placed at indices 0..n-1 and again at m-k (negative offsets),
        // which makes the linear convolution equivalent to a circular one.
        br[0] = 1f;
        bi[0] = 0f;
        for (int k = 0; k < n; k++)
        {
            double angle = -Math.PI * (double)k * k / n;
            float cr = (float)Math.Cos(angle);
            float ci = (float)Math.Sin(angle);
            // The convolution kernel uses conj(b[k]) at both +k and -k.
            br[k] = cr;
            bi[k] = -ci;
            if (k > 0)
            {
                br[m - k] = cr;
                bi[m - k] = -ci;
            }

            ar[k] = re[k] * cr - im[k] * ci;
            ai[k] = re[k] * ci + im[k] * cr;
        }

        Radix2(ar, ai, inverse: false);
        Radix2(br, bi, inverse: false);
        for (int k = 0; k < m; k++)
        {
            float tr = ar[k] * br[k] - ai[k] * bi[k];
            float ti = ar[k] * bi[k] + ai[k] * br[k];
            ar[k] = tr;
            ai[k] = ti;
        }
        Radix2(ar, ai, inverse: true);

        for (int k = 0; k < n; k++)
        {
            double angle = -Math.PI * (double)k * k / n;
            float cr = (float)Math.Cos(angle);
            float ci = (float)Math.Sin(angle);
            re[k] = ar[k] * cr - ai[k] * ci;
            im[k] = ar[k] * ci + ai[k] * cr;
        }
    }
}
