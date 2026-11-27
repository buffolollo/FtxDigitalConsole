// C# port of the MIT-licensed kgoba/ft8_lib C reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/encode.c, ft8/crc.c, ft8/constants.c)
// Copyright (c) Karlis Goba, YL3JG. MIT license.
//
// Ft8Primitives.cs already holds the LDPC generator matrix, Costas patterns,
// Gray maps, FT4 whitening sequence and the CRC-14 calculator. Nothing is
// redefined here: only the encode-side glue is added.

namespace FtxDigitalConsole.Digital;

/// <summary>
/// FT8 / FT4 channel encoder: text -> 10-byte payload -> CRC -> LDPC(174,91)
/// -> 79 (FT8) or 105 (FT4) channel tones.
/// </summary>
public static class Ft8Encoder
{
    private const int Ft8SymbolCount = 79;
    private const int Ft8DataSymbols = 58;
    private const int Ft8SyncLength = 7;
    private const int Ft8SyncOffset = 36;

    private const int Ft4SymbolCount = 105;
    private const int Ft4SyncLength = 4;
    private const int Ft4SyncOffset = 33;

    /// <summary>
    /// Encode a text message into the channel tone sequence.
    /// FT8 tones are 0..7, FT4 tones are 0..3.
    /// </summary>
    /// <param name="message">Message text (e.g. "CQ IU3SJD JN65FQ", "IU3SJD W1ABC -10", or free text).</param>
    /// <param name="protocol">FT8 (79 tones) or FT4 (105 tones).</param>
    /// <returns>The channel symbols; 79 bytes for FT8, 105 bytes for FT4.</returns>
    /// <exception cref="ArgumentException">The text cannot be packed into a 77-bit payload.</exception>
    public static byte[] Encode(string message, Ft8Protocol protocol)
    {
        if (!Ft8MessagePacker.TryPack(message, out byte[] payload10))
            throw new ArgumentException("Message cannot be packed into the 77-bit FT8/FT4 payload.", nameof(message));

        byte[] a91 = new byte[Ft8Constants.FTX_LDPC_K_BYTES]; // 77 payload bits + 14 CRC bits

        if (protocol == Ft8Protocol.Ft4)
        {
            // FT4 whitens the message before CRC and FEC to avoid long runs of zero bits.
            byte[] payloadXor = new byte[10];
            byte[] whitening = Ft8Constants.kFT4_XOR_sequence;
            for (int i = 0; i < 10; ++i)
                payloadXor[i] = (byte)(payload10[i] ^ whitening[i]);
            Ft8CrcAdd.Add(payloadXor, a91);
        }
        else
        {
            Ft8CrcAdd.Add(payload10, a91);
        }

        byte[] codeword = new byte[Ft8Constants.FTX_LDPC_N_BYTES]; // 174 bits
        Encode174(a91, codeword);

        return protocol == Ft8Protocol.Ft4 ? BuildFt4Tones(codeword) : BuildFt8Tones(codeword);
    }

    // ----------------------------------------------------------------------------------------------
    // ft8_encode(): S7 D29 S7 D29 S7
    // ----------------------------------------------------------------------------------------------

    private static byte[] BuildFt8Tones(byte[] codeword)
    {
        byte[] tones = new byte[Ft8SymbolCount];
        byte mask = 0x80;
        int byteIndex = 0;

        for (int tone = 0; tone < Ft8SymbolCount; ++tone)
        {
            if (tone < Ft8SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT8_Costas[tone];
            }
            else if (tone >= Ft8SyncOffset && tone < Ft8SyncOffset + Ft8SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT8_Costas[tone - Ft8SyncOffset];
            }
            else if (tone >= 2 * Ft8SyncOffset && tone < Ft8SymbolCount)
            {
                tones[tone] = (byte)Ft8Constants.kFT8_Costas[tone - 2 * Ft8SyncOffset];
            }
            else
            {
                int bits3 = 0;
                if ((codeword[byteIndex] & mask) != 0) bits3 |= 4;
                if ((mask >>= 1) == 0) { mask = 0x80; ++byteIndex; }
                if ((codeword[byteIndex] & mask) != 0) bits3 |= 2;
                if ((mask >>= 1) == 0) { mask = 0x80; ++byteIndex; }
                if ((codeword[byteIndex] & mask) != 0) bits3 |= 1;
                if ((mask >>= 1) == 0) { mask = 0x80; ++byteIndex; }

                tones[tone] = Ft8Constants.kFT8_CodeMap[bits3];
            }
        }
        return tones;
    }

    // ----------------------------------------------------------------------------------------------
    // ft4_encode(): R S4 D29 S4 D29 S4 D29 S4 R
    // ----------------------------------------------------------------------------------------------

    private static byte[] BuildFt4Tones(byte[] codeword)
    {
        byte[] tones = new byte[Ft4SymbolCount];
        byte mask = 0x80;
        int byteIndex = 0;

        for (int tone = 0; tone < Ft4SymbolCount; ++tone)
        {
            if (tone == 0 || tone == Ft4SymbolCount - 1)
            {
                tones[tone] = 0; // ramp symbol
            }
            else if (tone >= 1 && tone < 1 + Ft4SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT4_Costas[0][tone - 1];
            }
            else if (tone >= 1 + Ft4SyncOffset && tone < 1 + Ft4SyncOffset + Ft4SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT4_Costas[1][tone - (1 + Ft4SyncOffset)];
            }
            else if (tone >= 1 + 2 * Ft4SyncOffset && tone < 1 + 2 * Ft4SyncOffset + Ft4SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT4_Costas[2][tone - (1 + 2 * Ft4SyncOffset)];
            }
            else if (tone >= 1 + 3 * Ft4SyncOffset && tone < 1 + 3 * Ft4SyncOffset + Ft4SyncLength)
            {
                tones[tone] = (byte)Ft8Constants.kFT4_Costas[3][tone - (1 + 3 * Ft4SyncOffset)];
            }
            else
            {
                int bits2 = 0;
                if ((codeword[byteIndex] & mask) != 0) bits2 |= 2;
                if ((mask >>= 1) == 0) { mask = 0x80; ++byteIndex; }
                if ((codeword[byteIndex] & mask) != 0) bits2 |= 1;
                if ((mask >>= 1) == 0) { mask = 0x80; ++byteIndex; }

                tones[tone] = Ft8Constants.kFT4_CodeMap[bits2];
            }
        }
        return tones;
    }

    // ----------------------------------------------------------------------------------------------
    // encode174(): LDPC(174,91) systematic encoder using the bit-packed generator matrix.
    // ----------------------------------------------------------------------------------------------

    private static void Encode174(byte[] message, byte[] codeword)
    {
        for (int j = 0; j < Ft8Constants.FTX_LDPC_N_BYTES; ++j)
            codeword[j] = j < Ft8Constants.FTX_LDPC_K_BYTES ? message[j] : (byte)0;

        // The first checksum bit is bit 91, i.e. bit 4 (0x10) of byte 11.
        byte columnMask = (byte)(0x80u >> (Ft8Constants.FTX_LDPC_K % 8));
        int columnIndex = Ft8Constants.FTX_LDPC_K_BYTES - 1;

        for (int i = 0; i < Ft8Constants.FTX_LDPC_M; ++i)
        {
            uint sum = 0;
            for (int j = 0; j < Ft8Constants.FTX_LDPC_K_BYTES; ++j)
            {
                byte bits = (byte)(message[j] & Ft8Constants.kFTX_LDPC_generator[i][j]);
                sum ^= Parity8(bits); // dot product modulo 2
            }

            if ((sum & 1u) != 0)
                codeword[columnIndex] |= columnMask;

            columnMask >>= 1;
            if (columnMask == 0)
            {
                columnMask = 0x80;
                ++columnIndex;
            }
        }
    }

    /// <summary>Returns 1 for an odd number of set bits in <paramref name="x"/>.</summary>
    private static byte Parity8(byte x)
    {
        x ^= (byte)(x >> 4);
        x ^= (byte)(x >> 2);
        x ^= (byte)(x >> 1);
        return (byte)(x & 1u);
    }
}

/// <summary>
/// ftx_add_crc() from ft8/crc.c. Kept as a separate helper (rather than editing
/// Ft8Primitives.cs) so the existing read-only CRC API stays untouched.
/// </summary>
internal static class Ft8CrcAdd
{
    /// <summary>
    /// Copy the 77 payload bits into <paramref name="a91"/>, append the 14-bit CRC
    /// computed over the payload zero-extended to 82 bits.
    /// </summary>
    public static void Add(byte[] payload10, byte[] a91)
    {
        for (int i = 0; i < 10; ++i)
            a91[i] = payload10[i];

        a91[9] = (byte)(a91[9] & 0xF8u); // clear the 3 payload bits that overlap the CRC
        a91[10] = 0;

        ushort checksum = Ft8Crc.Compute(a91, 96 - 14); // 82 bits
        a91[9] |= (byte)(checksum >> 11);
        a91[10] = (byte)(checksum >> 3);
        a91[11] = (byte)(checksum << 5);
    }
}
