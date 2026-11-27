using System.Text;

namespace FtxDigitalConsole.Digital;

/// <summary>
/// C# port of the read-only message-unpacking path of kgoba/ft8_lib
/// (ft8/message.c + ft8/text.c, MIT licensed).
/// <para>
/// The caller supplies the first 91 LDPC-decoded bits (MSB first, packed into a
/// 12-byte array, i.e. the <c>a91</c> array of ft8_lib). The first 77 bits form the
/// packed message. For FT4 the 77-bit message is XOR-ed with the standard FT4
/// pseudo-random sequence before it is decoded, exactly as in the reference code.
/// </para>
/// </summary>
public static class Ft8Message
{
    // Constants from ft8/message.c
    private const uint Max22 = 4194304u;   // 1 << 22
    private const uint NTokens = 2063592u; // special tokens + 22-bit hashes
    private const uint MaxGrid4 = 32400u;  // 18 * 18 * 10 * 10

    /// <summary>
    /// Unpack an FT8/FT4 message from the first 91 bits produced by the LDPC decoder.
    /// </summary>
    /// <param name="payload91">12 bytes holding the first 91 bits, MSB first.</param>
    /// <param name="protocol">FT8 (no XOR) or FT4 (XOR with <see cref="Ft8Constants.kFT4_XOR_sequence"/>).</param>
    /// <param name="hashLookup">
    /// Optional callback used to resolve hashed callsigns. It receives the 22-bit or
    /// 12-bit hash value; a non-null result is rendered in angle brackets. Returning
    /// null produces the ft8_lib placeholder <c>&lt;...&gt;</c>.
    /// </param>
    /// <returns>The decoded, single-line message, or an empty string for unsupported/unpackable types.</returns>
    public static string Unpack(byte[] payload91, Ft8Protocol protocol, Func<uint, string?>? hashLookup = null)
    {
        if (payload91 == null || payload91.Length < 10)
            return string.Empty;

        // Extract the first 77 bits (10 bytes) from a91 and undo the FT4 whitening.
        byte[] p = new byte[10];
        if (protocol == Ft8Protocol.Ft4)
        {
            byte[] xor = Ft8Constants.kFT4_XOR_sequence;
            for (int i = 0; i < 10; ++i)
                p[i] = (byte)(payload91[i] ^ xor[i]);
        }
        else
        {
            for (int i = 0; i < 10; ++i)
                p[i] = payload91[i];
        }

        // i3 = bits 74..76, n3 = bits 71..73 (ftx_message_get_type).
        uint i3 = (uint)(p[9] >> 3) & 0x07u;
        uint n3 = (uint)((p[8] << 2) & 0x04u) | ((uint)(p[9] >> 6) & 0x03u);

        if (i3 == 1 || i3 == 2) // Standard message (with optional /P suffix)
        {
            if (!DecodeStandard(p, hashLookup, out string call1, out string call2, out string extra))
                return string.Empty;
            return JoinFields(call1, call2, extra);
        }
        if (i3 == 4) // Non-standard callsign (12-bit hash + 58-bit plain call)
        {
            if (!DecodeNonstandard(p, hashLookup, out string call1, out string call2, out string extra))
                return string.Empty;
            return JoinFields(call1, call2, extra);
        }
        if (i3 == 0 && n3 == 0) // Free text
            return DecodeFreeText(p);
        if (i3 == 0 && n3 == 5) // Telemetry (18 hex digits)
            return DecodeTelemetryHex(p);

        // Contest / DXpedition / ARRL / RTTY / WWROF types are intentionally not
        // handled by ft8_lib's decoder either (ftx_message_decode default branch).
        return string.Empty;
    }

    // ----------------------------------------------------------------------------------------------
    // Public callsign hash helpers (save_callsign from ft8/message.c)
    // ----------------------------------------------------------------------------------------------

    /// <summary>Compute the 22-bit callsign hash used by FT8/FT4.</summary>
    public static uint Hash22(string callsign) => SaveCallsign(callsign, out uint n22, out _, out _) ? n22 : 0u;

    /// <summary>Compute the 12-bit callsign hash (used by type-4 messages).</summary>
    public static uint Hash12(string callsign) => SaveCallsign(callsign, out _, out uint n12, out _) ? n12 : 0u;

    /// <summary>Compute the 10-bit callsign hash.</summary>
    public static uint Hash10(string callsign) => SaveCallsign(callsign, out _, out _, out uint n10) ? n10 : 0u;

    // ----------------------------------------------------------------------------------------------
    // Message type decoders
    // ----------------------------------------------------------------------------------------------

    private static bool DecodeStandard(byte[] p, Func<uint, string?>? lookup,
        out string call1, out string call2, out string extra)
    {
        call1 = call2 = extra = string.Empty;

        uint n29a = ((uint)p[0] << 21) | ((uint)p[1] << 13) | ((uint)p[2] << 5) | ((uint)p[3] >> 3);
        uint n29b = (((uint)p[3] & 0x07u) << 26) | ((uint)p[4] << 18) |
                    ((uint)p[5] << 10) | ((uint)p[6] << 2) | ((uint)p[7] >> 6);
        uint ir = ((uint)p[7] & 0x20u) >> 5;
        uint igrid4 = (((uint)p[7] & 0x1Fu) << 10) | ((uint)p[8] << 2) | ((uint)p[9] >> 6);
        uint i3 = (uint)(p[9] >> 3) & 0x07u;

        if (!Unpack28(n29a >> 1, n29a & 1u, i3, lookup, out call1))
            return false;
        if (!Unpack28(n29b >> 1, n29b & 1u, i3, lookup, out call2))
            return false;
        if (!UnpackGrid(igrid4, ir, out extra))
            return false;
        return true;
    }

    private static bool DecodeNonstandard(byte[] p, Func<uint, string?>? lookup,
        out string call1, out string call2, out string extra)
    {
        call1 = call2 = extra = string.Empty;

        uint n12 = ((uint)p[0] << 4) | ((uint)p[1] >> 4);

        ulong n58 = ((ulong)(p[1] & 0x0Fu) << 54) |
                    ((ulong)p[2] << 46) | ((ulong)p[3] << 38) | ((ulong)p[4] << 30) |
                    ((ulong)p[5] << 22) | ((ulong)p[6] << 14) | ((ulong)p[7] << 6) |
                    ((ulong)p[8] >> 2);

        uint iflip = ((uint)p[8] >> 1) & 0x01u;
        uint nrpt = (((uint)p[8] & 0x01u) << 1) | ((uint)p[9] >> 7);
        uint icq = ((uint)p[9] >> 6) & 0x01u;

        string callDecoded = Unpack58(n58);
        string callHashed = LookupHash(n12, lookup);

        string first = iflip != 0 ? callDecoded : callHashed;
        string second = iflip != 0 ? callHashed : callDecoded;

        if (icq == 0)
        {
            call1 = first;
            extra = nrpt switch
            {
                1 => "RRR",
                2 => "RR73",
                3 => "73",
                _ => string.Empty
            };
        }
        else
        {
            call1 = "CQ";
        }
        call2 = second;
        return true;
    }

    private static string DecodeFreeText(byte[] p)
    {
        byte[] b71 = DecodeTelemetry(p);

        char[] text = new char[13];
        for (int idx = 12; idx >= 0; --idx)
        {
            uint rem = 0;
            for (int i = 0; i < 9; ++i)
            {
                rem = (rem << 8) | b71[i];
                b71[i] = (byte)(rem / 42);
                rem %= 42;
            }
            text[idx] = Charn((int)rem, CharTable.Full);
        }
        return new string(text).Trim(' ');
    }

    private static string DecodeTelemetryHex(byte[] p)
    {
        byte[] b71 = DecodeTelemetry(p);
        StringBuilder sb = new StringBuilder(18);
        const string hex = "0123456789ABCDEF";
        for (int i = 0; i < 9; ++i)
        {
            sb.Append(hex[b71[i] >> 4]);
            sb.Append(hex[(int)(b71[i] & 0x0Fu)]);
        }
        return sb.ToString();
    }

    /// <summary>ftx_message_decode_telemetry: shift payload right by one bit.</summary>
    private static byte[] DecodeTelemetry(byte[] p)
    {
        byte[] telemetry = new byte[9];
        uint carry = 0;
        for (int i = 0; i < 9; ++i)
        {
            telemetry[i] = (byte)((carry << 7) | ((uint)p[i] >> 1));
            carry = (uint)p[i] & 0x01u;
        }
        return telemetry;
    }

    private static string JoinFields(string call1, string call2, string extra)
    {
        string result = call1;
        if (call2.Length > 0)
        {
            result += " " + call2;
            if (extra.Length > 0)
                result += " " + extra;
        }
        return result;
    }

    // ----------------------------------------------------------------------------------------------
    // Callsign unpacking (unpack28 / unpack58 / unpackgrid)
    // ----------------------------------------------------------------------------------------------

    private static bool Unpack28(uint n28, uint ip, uint i3, Func<uint, string?>? lookup, out string result)
    {
        result = string.Empty;

        // Special tokens: DE, QRZ, CQ, CQ nnn, CQ a[bcd]
        if (n28 < NTokens)
        {
            if (n28 <= 2u)
            {
                result = n28 switch { 0u => "DE", 1u => "QRZ", _ => "CQ" };
                return true;
            }
            if (n28 <= 1002u)
            {
                result = "CQ " + IntToDecimal((int)(n28 - 3u), 3, false);
                return true;
            }
            if (n28 <= 532443u)
            {
                uint n = n28 - 1003u;
                char[] letters = new char[4];
                for (int i = 3; i >= 0; --i)
                {
                    letters[i] = Charn((int)(n % 27u), CharTable.LettersSpace);
                    if (i == 0) break;
                    n /= 27u;
                }
                result = "CQ " + new string(letters).TrimStart(' ');
                return true;
            }
            return false;
        }

        n28 -= NTokens;
        if (n28 < Max22) // 22-bit hash of a nonstandard callsign
        {
            result = LookupHash(n28, lookup);
            return true;
        }

        // Standard (packed) basecall
        uint v = n28 - Max22;
        char[] c6 = new char[6];
        c6[5] = Charn((int)(v % 27u), CharTable.LettersSpace); v /= 27u;
        c6[4] = Charn((int)(v % 27u), CharTable.LettersSpace); v /= 27u;
        c6[3] = Charn((int)(v % 27u), CharTable.LettersSpace); v /= 27u;
        c6[2] = Charn((int)(v % 10u), CharTable.Numeric); v /= 10u;
        c6[1] = Charn((int)(v % 36u), CharTable.Alphanum); v /= 36u;
        c6[0] = Charn((int)(v % 37u), CharTable.AlphanumSpace);

        string call = new string(c6);
        if (call.StartsWith("3D0", StringComparison.Ordinal) && call[3] != ' ')
        {
            // 3DA0XYZ work-around for Swaziland prefixes.
            result = "3DA0" + call.Substring(3).Trim(' ');
        }
        else if (call[0] == 'Q' && IsLetter(call[1]))
        {
            // 3XA0XYZ work-around for Guinea prefixes.
            result = "3X" + call.Substring(1).Trim(' ');
        }
        else
        {
            result = call.Trim(' ');
        }

        if (result.Length < 3)
            return false;

        if (ip != 0)
        {
            if (i3 == 1) result += "/R";
            else if (i3 == 2) result += "/P";
            else return false;
        }
        return true;
    }

    private static string Unpack58(ulong n58)
    {
        char[] c11 = new char[11];
        for (int i = 10; i >= 0; --i)
        {
            c11[i] = Charn((int)(n58 % 38u), CharTable.AlphanumSpaceSlash);
            if (i == 0) break;
            n58 /= 38u;
        }
        return new string(c11).Trim(' ');
    }

    private static bool UnpackGrid(uint igrid4, uint ir, out string extra)
    {
        extra = string.Empty;
        if (igrid4 <= MaxGrid4)
        {
            // Standard 4-character grid locator, optionally prefixed by "R ".
            if (ir > 0) extra = "R ";
            uint n = igrid4;
            char[] grid = new char[4];
            grid[3] = (char)('0' + (n % 10u)); n /= 10u;
            grid[2] = (char)('0' + (n % 10u)); n /= 10u;
            grid[1] = (char)('A' + (n % 18u)); n /= 18u;
            grid[0] = (char)('A' + (n % 18u));
            extra += new string(grid);
        }
        else
        {
            int irpt = (int)(igrid4 - MaxGrid4);
            switch (irpt)
            {
                case 1: break; // empty (two callsigns only)
                case 2: extra = "RRR"; break;
                case 3: extra = "RR73"; break;
                case 4: extra = "73"; break;
                default:
                    extra = (ir > 0 ? "R" : string.Empty) + IntToDecimal(irpt - 35, 2, true);
                    break;
            }
        }
        return true;
    }

    // ----------------------------------------------------------------------------------------------
    // Hashed callsigns
    // ----------------------------------------------------------------------------------------------

    private static string LookupHash(uint hash, Func<uint, string?>? lookup)
    {
        string? call = lookup?.Invoke(hash);
        if (string.IsNullOrEmpty(call))
            return "<...>";
        return "<" + call.Trim().Trim('<', '>') + ">";
    }

    /// <summary>
    /// Port of save_callsign()'s hash calculation from ft8/message.c.
    /// Up to 11 characters from the FT8 alphanumeric/space/slash table, padded
    /// with spaces, then multiplied by the 64-bit magic constant.
    /// </summary>
    private static bool SaveCallsign(string callsign, out uint n22, out uint n12, out uint n10)
    {
        ulong n58 = 0;
        int i = 0;
        for (; i < callsign.Length && i < 11; ++i)
        {
            int j = Nchar(callsign[i], CharTable.AlphanumSpaceSlash);
            if (j < 0)
            {
                n22 = n12 = n10 = 0;
                return false;
            }
            n58 = 38u * n58 + (uint)j;
        }
        while (i < 11)
        {
            n58 = 38u * n58;
            ++i;
        }

        n22 = (uint)((47055833459UL * n58) >> (64 - 22)) & 0x3FFFFFu;
        n12 = n22 >> 10;
        n10 = n22 >> 12;
        return true;
    }

    // ----------------------------------------------------------------------------------------------
    // Character tables and text helpers (ft8/text.c)
    // ----------------------------------------------------------------------------------------------

    private enum CharTable
    {
        Full = 0,                 // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ+-./?"
        AlphanumSpaceSlash = 1,   // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ/"
        AlphanumSpace = 2,        // " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        LettersSpace = 3,         // " ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Alphanum = 4,             // "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Numeric = 5               // "0123456789"
    }

    private static char Charn(int c, CharTable table)
    {
        if (table != CharTable.Alphanum && table != CharTable.Numeric)
        {
            if (c == 0) return ' ';
            --c;
        }
        if (table != CharTable.LettersSpace)
        {
            if (c < 10) return (char)('0' + c);
            c -= 10;
        }
        if (table != CharTable.Numeric)
        {
            if (c < 26) return (char)('A' + c);
            c -= 26;
        }

        if (table == CharTable.Full)
        {
            if (c >= 0 && c < 5) return "+-./?"[c];
        }
        else if (table == CharTable.AlphanumSpaceSlash)
        {
            if (c == 0) return '/';
        }
        return '_'; // unreachable for valid indices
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

    private static bool IsLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    /// <summary>Port of int_to_dd() from ft8/text.c.</summary>
    private static string IntToDecimal(int value, int width, bool fullSign)
    {
        StringBuilder sb = new StringBuilder(width + 2);
        if (value < 0)
        {
            sb.Append('-');
            value = -value;
        }
        else if (fullSign)
        {
            sb.Append('+');
        }

        int divisor = 1;
        for (int i = 0; i < width - 1; ++i)
            divisor *= 10;

        while (divisor >= 1)
        {
            int digit = value / divisor;
            sb.Append((char)('0' + digit));
            value -= digit * divisor;
            divisor /= 10;
        }
        return sb.ToString();
    }
}
