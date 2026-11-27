// C# port of the message PACKING (encode) paths of the MIT-licensed
// kgoba/ft8_lib C reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/message.c, ft8/text.c)
// Copyright (c) Karlis Goba, YL3JG. MIT license.
// The decode/unpack paths already live in Ft8Message.cs and are not duplicated here.

using System.Text;

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Packs a text message into the 77-bit (10 byte, MSB first) FT8/FT4 payload.
/// This is the encode-side counterpart of <see cref="Ft8Message"/>.
/// </summary>
public static class Ft8MessagePacker
{
    // Constants from ft8/message.c
    private const uint Max22 = 4194304u;   // 1 << 22
    private const uint NTokens = 2063592u; // special tokens + 22-bit hashes
    private const uint MaxGrid4 = 32400u;  // 18 * 18 * 10 * 10

    // copy_token() destination sizes from ftx_message_encode(): the last byte is
    // reserved for the terminating zero, so a token may occupy at most size-1 chars.
    private const int CallTokenBufferSize = 12;
    private const int ExtraTokenBufferSize = 20;
    private const int FreeTextMaxLength = 13;

    /// <summary>
    /// Pack a text message into the first 77 bits of the payload (10 bytes, MSB first).
    /// Standard messages (type 1/2), nonstandard calls (type 4) and free text
    /// (type 0) are supported, in that order of preference, exactly as in
    /// <c>ftx_message_encode()</c>.
    /// <para>
    /// A six-character locator is accepted and encoded using its first four
    /// characters (the only locator information a type-1 FT8/FT4 message can
    /// carry; this matches WSJT-X behaviour).
    /// </para>
    /// </summary>
    public static bool TryPack(string text, out byte[] payload10)
    {
        payload10 = new byte[10];
        if (text is null)
            return false;

        // WSJT-X/ft8_lib work with upper-case text only.
        string message = text.ToUpperInvariant();
        int position = 0;

        string callTo;
        bool isCq = message.StartsWith("CQ ", StringComparison.Ordinal);
        if (isCq)
        {
            position = 3;
            if (ParseCqModifier(message) >= 0)
            {
                // "CQ nnn" / "CQ abcd" is a single token.
                string modifier = CopyToken(message, ref position, CallTokenBufferSize - 3, out bool tooLong);
                if (tooLong)
                    return false;
                callTo = "CQ " + modifier;
            }
            else
            {
                callTo = "CQ";
            }
        }
        else
        {
            callTo = CopyToken(message, ref position, CallTokenBufferSize, out bool tooLong);
            if (tooLong)
                return false;
        }

        string callDe = CopyToken(message, ref position, CallTokenBufferSize, out bool tooLongDe);
        string extra = CopyToken(message, ref position, ExtraTokenBufferSize, out bool tooLongExtra);
        if (tooLongDe || tooLongExtra)
            return false;

        bool noLeftovers = position >= message.Length;
        if (noLeftovers)
        {
            if (TryPackStandard(callTo, callDe, extra, out payload10))
                return true;
            if (TryPackNonstandard(callTo, callDe, extra, out payload10))
                return true;
        }

        return TryPackFree(message, out payload10);
    }

    /// <summary>
    /// Pack a plain basecall into the 28-bit value used by type 1/2 messages,
    /// including the 3DA0 and 3X prefix work-arounds and /R, /P suffix stripping.
    /// Returns -1 when the call cannot be represented as a standard basecall.
    /// </summary>
    public static int PackBasecall(string call)
    {
        if (string.IsNullOrEmpty(call))
            return -1;
        return PackBasecall(call, call.Length);
    }

    /// <summary>
    /// Pack a locator or signal report into the 15-bit grid field plus the
    /// 1-bit "R" flag (returned together as a 16-bit integer, bit 15 = R).
    /// Accepts 4- and 6-character locators (only the first 4 characters of a
    /// 6-character locator are transmitted), RRR, RR73, 73, +/-dd and R+/-dd.
    /// </summary>
    public static int PackGrid(string grid)
    {
        string g = (grid ?? string.Empty).ToUpperInvariant();

        if (g.Length == 0)
            return (int)MaxGrid4 + 1; // two callsigns only

        if (g == "RRR")
            return (int)MaxGrid4 + 2;
        if (g == "RR73")
            return (int)MaxGrid4 + 3;
        if (g == "73")
            return (int)MaxGrid4 + 4;

        // ft8_lib only packs 4-character grids. A 6-character locator is encoded
        // via its first four characters, the same way WSJT-X packs standard messages.
        if ((g.Length == 4 || g.Length == 6) && IsGrid4(g.AsSpan(0, 4)))
        {
            uint value = (uint)(g[0] - 'A');
            value = value * 18u + (uint)(g[1] - 'A');
            value = value * 10u + (uint)(g[2] - '0');
            value = value * 10u + (uint)(g[3] - '0');
            return (int)(value & 0xFFFFu);
        }

        // Signal report: +dd / -dd / R+dd / R-dd
        uint irpt;
        int ir = 0;
        if (g[0] == 'R')
        {
            int dd = DdToInt(g.Substring(1), 3);
            irpt = (uint)(35 + dd);
            ir = 1;
        }
        else
        {
            int dd = DdToInt(g, 3);
            irpt = (uint)(35 + dd);
        }

        return (int)(((MaxGrid4 + irpt) | ((uint)ir << 15)) & 0xFFFFu);
    }

    // ----------------------------------------------------------------------------------------------
    // ftx_message_encode_std
    // ----------------------------------------------------------------------------------------------

    private static bool TryPackStandard(string callTo, string callDe, string extra, out byte[] payload10)
    {
        payload10 = new byte[10];

        int n28a = Pack28(callTo, out byte ipa);
        int n28b = Pack28(callDe, out byte ipb);
        if (n28a < 0 || n28b < 0)
            return false;

        int i3 = 1; // no suffix or /R
        if (EndsWith(callTo, "/P") || EndsWith(callDe, "/P"))
        {
            i3 = 2;
            if (EndsWith(callTo, "/R") || EndsWith(callDe, "/R"))
                return false;
        }

        bool icq = callTo == "CQ" || callTo.StartsWith("CQ ", StringComparison.Ordinal);
        int slashDe = callDe.IndexOf('/');
        if (slashDe >= 2 && icq && callDe.Substring(slashDe) != "/P" && callDe.Substring(slashDe) != "/R")
            return false; // nonstandard call after CQ: requires a type-4 message

        uint igrid4 = (uint)PackGrid(extra);

        uint n29a = ((uint)n28a << 1) | ipa;
        uint n29b = ((uint)n28b << 1) | ipb;

        if (EndsWith(callTo, "/R"))
            n29a |= 1u;
        else if (EndsWith(callTo, "/P"))
        {
            n29a |= 1u;
            i3 = 2;
        }

        payload10[0] = (byte)(n29a >> 21);
        payload10[1] = (byte)(n29a >> 13);
        payload10[2] = (byte)(n29a >> 5);
        payload10[3] = (byte)((byte)(n29a << 3) | (byte)(n29b >> 26));
        payload10[4] = (byte)(n29b >> 18);
        payload10[5] = (byte)(n29b >> 10);
        payload10[6] = (byte)(n29b >> 2);
        payload10[7] = (byte)((byte)(n29b << 6) | (byte)(igrid4 >> 10));
        payload10[8] = (byte)(igrid4 >> 2);
        payload10[9] = (byte)((byte)(igrid4 << 6) | (byte)(i3 << 3));
        return true;
    }

    // ----------------------------------------------------------------------------------------------
    // ftx_message_encode_nonstd
    // ----------------------------------------------------------------------------------------------

    private static bool TryPackNonstandard(string callTo, string callDe, string extra, out byte[] payload10)
    {
        payload10 = new byte[10];
        const int i3 = 4;

        bool icq = callTo == "CQ" || callTo.StartsWith("CQ ", StringComparison.Ordinal);
        if (!icq && callTo.Length < 3)
            return false;
        if (callDe.Length < 3)
            return false;

        int iflip = 0;
        uint n12 = 0;
        string call58;

        if (!icq)
        {
            // A hashed call in angle brackets is encoded as the 12-bit hash and the
            // other call as the 58-bit plain text. No hash table is used by this port.
            if (callDe.StartsWith('<') && callDe.EndsWith('>'))
                iflip = 1;

            string call12 = iflip == 0 ? callTo : callDe;
            call58 = iflip == 0 ? callDe : callTo;
            if (!TrySaveCallsign(call12, out uint n22))
                return false;
            n12 = n22 >> 10;
        }
        else
        {
            iflip = 0;
            call58 = callDe; // the grid/report is dropped for CQ type-4 messages
        }

        if (!TryPack58(call58, out ulong n58))
            return false;

        int nrpt = extra switch
        {
            "RRR" => 1,
            "RR73" => 2,
            "73" => 3,
            _ => 0
        };

        int icqBit = icq ? 1 : 0;

        // 12 + 58 + 1 + 2 + 1 + 3 == 77 bits
        payload10[0] = (byte)(n12 >> 4);
        payload10[1] = (byte)((byte)(n12 << 4) | (byte)(n58 >> 54));
        payload10[2] = (byte)(n58 >> 46);
        payload10[3] = (byte)(n58 >> 38);
        payload10[4] = (byte)(n58 >> 30);
        payload10[5] = (byte)(n58 >> 22);
        payload10[6] = (byte)(n58 >> 14);
        payload10[7] = (byte)(n58 >> 6);
        payload10[8] = (byte)((byte)(n58 << 2) | (byte)(iflip << 1) | (byte)(nrpt >> 1));
        payload10[9] = (byte)((byte)(nrpt << 7) | (byte)(icqBit << 6) | (byte)(i3 << 3));
        return true;
    }

    // ----------------------------------------------------------------------------------------------
    // ftx_message_encode_free / ftx_message_encode_telemetry
    // ----------------------------------------------------------------------------------------------

    private static bool TryPackFree(string text, out byte[] payload10)
    {
        payload10 = new byte[10];
        if (text.Length > FreeTextMaxLength)
            return false;

        byte[] b71 = new byte[9];
        for (int idx = 0; idx < FreeTextMaxLength; ++idx)
        {
            char c = idx < text.Length ? text[idx] : ' ';
            int cid = Nchar(c, CharTable.Full);
            if (cid < 0)
                return false;

            uint rem = (uint)cid;
            for (int i = 8; i >= 0; --i)
            {
                rem += (uint)b71[i] * 42u;
                b71[i] = (byte)(rem & 0xFFu);
                rem >>= 8;
            }
        }

        // Right-align the 71-bit integer in the 10-byte payload (shift left by one).
        byte carry = 0;
        for (int i = 8; i >= 0; --i)
        {
            payload10[i] = (byte)((b71[i] << 1) | (carry >> 7));
            carry = (byte)(b71[i] & 0x80u);
        }
        payload10[9] = 0; // i3.n3 = 0.0
        return true;
    }

    // ----------------------------------------------------------------------------------------------
    // Callsign packing (pack28, pack_basecall, pack58, save_callsign)
    // ----------------------------------------------------------------------------------------------

    private static int Pack28(string callsign, out byte ip)
    {
        ip = 0;

        if (callsign == "DE") return 0;
        if (callsign == "QRZ") return 1;
        if (callsign == "CQ") return 2;

        int length = callsign.Length;
        if (callsign.StartsWith("CQ ", StringComparison.Ordinal) && length < 8)
        {
            int v = ParseCqModifier(callsign);
            if (v < 0)
                return -1;
            return 3 + v;
        }

        int lengthBase = length;
        if (EndsWith(callsign, "/P") || EndsWith(callsign, "/R"))
        {
            ip = 1;
            lengthBase -= 2;
        }

        int n28 = PackBasecall(callsign, lengthBase);
        if (n28 >= 0)
        {
            if (!TrySaveCallsign(callsign, out _))
                return -1;
            return (int)(NTokens + Max22 + (uint)n28);
        }

        if (length >= 3 && length <= 11)
        {
            if (!TrySaveCallsign(callsign, out uint n22))
                return -1;
            ip = 0;
            return (int)(NTokens + n22);
        }

        return -1;
    }

    private static int PackBasecall(string callsign, int length)
    {
        if (length > 2)
        {
            string s = callsign.Substring(0, Math.Min(length, callsign.Length));
            char[] c6 = { ' ', ' ', ' ', ' ', ' ', ' ' };

            if (s.StartsWith("3DA0", StringComparison.Ordinal) && s.Length > 4 && s.Length <= 7)
            {
                // Swaziland prefix: 3DA0XYZ -> 3D0XYZ
                c6[0] = '3'; c6[1] = 'D'; c6[2] = '0';
                for (int i = 4; i < s.Length; ++i)
                    c6[3 + (i - 4)] = s[i];
            }
            else if (s.StartsWith("3X", StringComparison.Ordinal) && s.Length > 2 && IsLetter(s[2]) && s.Length <= 7)
            {
                // Guinea prefix: 3XA0XYZ -> QA0XYZ
                c6[0] = 'Q';
                for (int i = 2; i < s.Length; ++i)
                    c6[1 + (i - 2)] = s[i];
            }
            else
            {
                if (IsDigit(s[2]) && s.Length <= 6)
                {
                    // AB0XYZ
                    for (int i = 0; i < s.Length; ++i)
                        c6[i] = s[i];
                }
                else if (IsDigit(s[1]) && s.Length <= 5)
                {
                    // A0XYZ -> " A0XYZ"
                    for (int i = 0; i < s.Length; ++i)
                        c6[i + 1] = s[i];
                }
            }

            int i0 = Nchar(c6[0], CharTable.AlphanumSpace);
            int i1 = Nchar(c6[1], CharTable.Alphanum);
            int i2 = Nchar(c6[2], CharTable.Numeric);
            int i3 = Nchar(c6[3], CharTable.LettersSpace);
            int i4 = Nchar(c6[4], CharTable.LettersSpace);
            int i5 = Nchar(c6[5], CharTable.LettersSpace);

            if (i0 >= 0 && i1 >= 0 && i2 >= 0 && i3 >= 0 && i4 >= 0 && i5 >= 0)
            {
                int n = i0;
                n = n * 36 + i1;
                n = n * 10 + i2;
                n = n * 27 + i3;
                n = n * 27 + i4;
                n = n * 27 + i5;
                return n;
            }
        }
        return -1;
    }

    private static bool TryPack58(string callsign, out ulong n58)
    {
        n58 = 0;
        int start = callsign.StartsWith('<') ? 1 : 0;
        int length = 0;
        for (int i = start; i < callsign.Length && callsign[i] != '<' && length < 11; ++i)
        {
            int j = Nchar(callsign[i], CharTable.AlphanumSpaceSlash);
            if (j < 0)
                return false;
            n58 = unchecked(n58 * 38u + (uint)j);
            ++length;
        }
        return true;
    }

    private static bool TrySaveCallsign(string callsign, out uint n22)
    {
        n22 = 0;
        unchecked
        {
            ulong n58 = 0;
            int i = 0;
            for (; i < callsign.Length && i < 11; ++i)
            {
                int j = Nchar(callsign[i], CharTable.AlphanumSpaceSlash);
                if (j < 0)
                    return false;
                n58 = 38u * n58 + (uint)j;
            }
            while (i < 11)
            {
                n58 = 38u * n58;
                ++i;
            }

            n22 = (uint)((47055833459UL * n58) >> (64 - 22)) & 0x3FFFFFu;
            return true;
        }
    }

    // ----------------------------------------------------------------------------------------------
    // Grid/report helpers
    // ----------------------------------------------------------------------------------------------

    private static bool IsGrid4(ReadOnlySpan<char> g) =>
        g.Length >= 4 &&
        g[0] >= 'A' && g[0] <= 'R' &&
        g[1] >= 'A' && g[1] <= 'R' &&
        g[2] >= '0' && g[2] <= '9' &&
        g[3] >= '0' && g[3] <= '9';

    /// <summary>Port of dd_to_int() from ft8/text.c (reads at most <paramref name="length"/> chars).</summary>
    private static int DdToInt(string s, int length)
    {
        if (s.Length == 0)
            return 0;

        int result = 0;
        int i = 0;
        bool negative = s[0] == '-';
        if (negative || s[0] == '+')
            i = 1;

        while (i < length && i < s.Length)
        {
            if (s[i] < '0' || s[i] > '9')
                break;
            result = result * 10 + (s[i] - '0');
            ++i;
        }
        return negative ? -result : result;
    }

    // ----------------------------------------------------------------------------------------------
    // Token parsing (ft8/text.c) and character tables (ft8/text.c)
    // ----------------------------------------------------------------------------------------------

    private static string CopyToken(string s, ref int position, int bufferLength, out bool tooLong)
    {
        StringBuilder token = new StringBuilder(bufferLength - 1);
        tooLong = false;
        while (position < s.Length && s[position] != ' ')
        {
            if (token.Length < bufferLength - 1)
                token.Append(s[position]);
            else
                tooLong = true;
            ++position;
        }
        while (position < s.Length && s[position] == ' ')
            ++position;
        return token.ToString();
    }

    /// <summary>Returns the numeric value of "CQ nnn" or "CQ a[bcd]", otherwise -1.</summary>
    private static int ParseCqModifier(string s)
    {
        int nnum = 0, nlet = 0, m = 0;
        for (int i = 3; i < 8; ++i)
        {
            if (i >= s.Length || s[i] == ' ')
                break;
            char c = s[i];
            if (c >= '0' && c <= '9')
            {
                ++nnum;
            }
            else if (c >= 'A' && c <= 'Z')
            {
                ++nlet;
                m = 27 * m + (c - 'A' + 1);
            }
            else
            {
                return -1; // '/' and other separators are not allowed
            }
        }

        if (nnum == 3 && nlet == 0)
        {
            int value = 0;
            for (int i = 3; i < 6; ++i)
                value = value * 10 + (s[i] - '0');
            return value;
        }
        if (nnum == 0 && nlet <= 4)
            return 1000 + m;
        return -1;
    }

    private static bool EndsWith(string s, string suffix) =>
        s.Length >= suffix.Length && s.AsSpan(s.Length - suffix.Length).SequenceEqual(suffix.AsSpan());

    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    private static bool IsLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private enum CharTable
    {
        Full = 0,                 // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?"
        AlphanumSpaceSlash = 1,   // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ/"
        AlphanumSpace = 2,        // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        LettersSpace = 3,         // " ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Alphanum = 4,             // "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Numeric = 5               // "0123456789"
    }

    private static int Nchar(char c, CharTable table)
    {
        int n = 0;
        if (table != CharTable.Alphanum && table != CharTable.Numeric)
        {
            if (c == ' ') return n;
            n += 1;
        }
        if (table != CharTable.LettersSpace)
        {
            if (c >= '0' && c <= '9') return n + (c - '0');
            n += 10;
        }
        if (table != CharTable.Numeric)
        {
            if (c >= 'A' && c <= 'Z') return n + (c - 'A');
            n += 26;
        }

        if (table == CharTable.Full)
        {
            if (c == '+') return n + 0;
            if (c == '-') return n + 1;
            if (c == '.') return n + 2;
            if (c == '/') return n + 3;
            if (c == '?') return n + 4;
        }
        else if (table == CharTable.AlphanumSpaceSlash)
        {
            if (c == '/') return n;
        }
        return -1;
    }
}
