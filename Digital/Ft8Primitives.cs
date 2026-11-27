// Ported from the MIT-licensed kgoba/ft8_lib C reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/constants.c, ft8/constants.h, ft8/crc.c)
// Array contents and index conventions are kept identical to the C sources.
// Copyright (c) Karlis Goba, YL3JG. MIT license.

namespace FtxDigitalConsole.Digital;

/// <summary>FT8/FT4 constants and lookup tables from kgoba/ft8_lib.</summary>
internal static class Ft8Constants
{
    public const int FTX_LDPC_N = 174;
    public const int FTX_LDPC_K = 91;
    public const int FTX_LDPC_M = 83;
    public const int FTX_LDPC_N_BYTES = (FTX_LDPC_N + 7) / 8;
    public const int FTX_LDPC_K_BYTES = (FTX_LDPC_K + 7) / 8;

    public const int FT8_CRC_POLYNOMIAL = 0x2757;
    public const int FT8_CRC_WIDTH = 14;

    static Ft8Constants()
    {
        VerifyArrays();
    }

    /// <summary>Costas 7x7 sync tone pattern for FT8.</summary>
    public static readonly int[] kFT8_Costas = { 3, 1, 4, 0, 6, 5, 2 };

    /// <summary>Four Costas 4x4 sync patterns for FT4 (C: kFT4_Costas_pattern[4][4]).</summary>
    public static readonly int[][] kFT4_Costas =
    {
        new[] { 0, 1, 3, 2 },
        new[] { 1, 0, 2, 3 },
        new[] { 2, 3, 1, 0 },
        new[] { 3, 2, 0, 1 }
    };

    /// <summary>The first FT4 Costas pattern, as a flat array (convenience).</summary>
    public static readonly int[] kFT4_CostasFirst = { 0, 1, 3, 2 };

    /// <summary>Gray code map: FT8 bits to channel symbols (C: kFT8_Gray_map[8]).</summary>
    public static readonly byte[] kFT8_CodeMap = { 0, 1, 3, 2, 5, 6, 4, 7 };

    /// <summary>Gray code map: FT4 bits to channel symbols (C: kFT4_Gray_map[4]).</summary>
    public static readonly byte[] kFT4_CodeMap = { 0, 1, 3, 2 };

    /// <summary>FT4 payload whitening sequence, applied before CRC/FEC.</summary>
    public static readonly byte[] kFT4_XOR_sequence =
    {
        0x4A, 0x5E, 0x89, 0xB4, 0xB0, 0x8A, 0x79, 0x55, 0xBE, 0x28
    };

    /// <summary>
    /// LDPC(174,91) parity check matrix: [M][7]. Entries are 1-based codeword
    /// indices; unused slots in a row are zero. The listed bits must XOR to zero.
    /// </summary>
    public static readonly int[][] kFTX_LDPC_Nm =
    {
        new[] { 4, 31, 59, 91, 92, 96, 153 },
        new[] { 5, 32, 60, 93, 115, 146, 0 },
        new[] { 6, 24, 61, 94, 122, 151, 0 },
        new[] { 7, 33, 62, 95, 96, 143, 0 },
        new[] { 8, 25, 63, 83, 93, 96, 148 },
        new[] { 6, 32, 64, 97, 126, 138, 0 },
        new[] { 5, 34, 65, 78, 98, 107, 154 },
        new[] { 9, 35, 66, 99, 139, 146, 0 },
        new[] { 10, 36, 67, 100, 107, 126, 0 },
        new[] { 11, 37, 67, 87, 101, 139, 158 },
        new[] { 12, 38, 68, 102, 105, 155, 0 },
        new[] { 13, 39, 69, 103, 149, 162, 0 },
        new[] { 8, 40, 70, 82, 104, 114, 145 },
        new[] { 14, 41, 71, 88, 102, 123, 156 },
        new[] { 15, 42, 59, 106, 123, 159, 0 },
        new[] { 1, 33, 72, 106, 107, 157, 0 },
        new[] { 16, 43, 73, 108, 141, 160, 0 },
        new[] { 17, 37, 74, 81, 109, 131, 154 },
        new[] { 11, 44, 75, 110, 121, 166, 0 },
        new[] { 45, 55, 64, 111, 130, 161, 173 },
        new[] { 8, 46, 71, 112, 119, 166, 0 },
        new[] { 18, 36, 76, 89, 113, 114, 143 },
        new[] { 19, 38, 77, 104, 116, 163, 0 },
        new[] { 20, 47, 70, 92, 138, 165, 0 },
        new[] { 2, 48, 74, 113, 128, 160, 0 },
        new[] { 21, 45, 78, 83, 117, 121, 151 },
        new[] { 22, 47, 58, 118, 127, 164, 0 },
        new[] { 16, 39, 62, 112, 134, 158, 0 },
        new[] { 23, 43, 79, 120, 131, 145, 0 },
        new[] { 19, 35, 59, 73, 110, 125, 161 },
        new[] { 20, 36, 63, 94, 136, 161, 0 },
        new[] { 14, 31, 79, 98, 132, 164, 0 },
        new[] { 3, 44, 80, 124, 127, 169, 0 },
        new[] { 19, 46, 81, 117, 135, 167, 0 },
        new[] { 7, 49, 58, 90, 100, 105, 168 },
        new[] { 12, 50, 61, 118, 119, 144, 0 },
        new[] { 13, 51, 64, 114, 118, 157, 0 },
        new[] { 24, 52, 76, 129, 148, 149, 0 },
        new[] { 25, 53, 69, 90, 101, 130, 156 },
        new[] { 20, 46, 65, 80, 120, 140, 170 },
        new[] { 21, 54, 77, 100, 140, 171, 0 },
        new[] { 35, 82, 133, 142, 171, 174, 0 },
        new[] { 14, 30, 83, 113, 125, 170, 0 },
        new[] { 4, 29, 68, 120, 134, 173, 0 },
        new[] { 1, 4, 52, 57, 86, 136, 152 },
        new[] { 26, 51, 56, 91, 122, 137, 168 },
        new[] { 52, 84, 110, 115, 145, 168, 0 },
        new[] { 7, 50, 81, 99, 132, 173, 0 },
        new[] { 23, 55, 67, 95, 172, 174, 0 },
        new[] { 26, 41, 77, 109, 141, 148, 0 },
        new[] { 2, 27, 41, 61, 62, 115, 133 },
        new[] { 27, 40, 56, 124, 125, 126, 0 },
        new[] { 18, 49, 55, 124, 141, 167, 0 },
        new[] { 6, 33, 85, 108, 116, 156, 0 },
        new[] { 28, 48, 70, 85, 105, 129, 158 },
        new[] { 9, 54, 63, 131, 147, 155, 0 },
        new[] { 22, 53, 68, 109, 121, 174, 0 },
        new[] { 3, 13, 48, 78, 95, 123, 0 },
        new[] { 31, 69, 133, 150, 155, 169, 0 },
        new[] { 12, 43, 66, 89, 97, 135, 159 },
        new[] { 5, 39, 75, 102, 136, 167, 0 },
        new[] { 2, 54, 86, 101, 135, 164, 0 },
        new[] { 15, 56, 87, 108, 119, 171, 0 },
        new[] { 10, 44, 82, 91, 111, 144, 149 },
        new[] { 23, 34, 71, 94, 127, 153, 0 },
        new[] { 11, 49, 88, 92, 142, 157, 0 },
        new[] { 29, 34, 87, 97, 147, 162, 0 },
        new[] { 30, 50, 60, 86, 137, 142, 162 },
        new[] { 10, 53, 66, 84, 112, 128, 165 },
        new[] { 22, 57, 85, 93, 140, 159, 0 },
        new[] { 28, 32, 72, 103, 132, 166, 0 },
        new[] { 28, 29, 84, 88, 117, 143, 150 },
        new[] { 1, 26, 45, 80, 128, 147, 0 },
        new[] { 17, 27, 89, 103, 116, 153, 0 },
        new[] { 51, 57, 98, 163, 165, 172, 0 },
        new[] { 21, 37, 73, 138, 152, 169, 0 },
        new[] { 16, 47, 76, 130, 137, 154, 0 },
        new[] { 3, 24, 30, 72, 104, 139, 0 },
        new[] { 9, 40, 90, 106, 134, 151, 0 },
        new[] { 15, 58, 60, 74, 111, 150, 163 },
        new[] { 18, 42, 79, 144, 146, 152, 0 },
        new[] { 25, 38, 65, 99, 122, 160, 0 },
        new[] { 17, 42, 75, 129, 170, 172, 0 }
    };

    /// <summary>Number of active (non-zero) entries in each row of <see cref="kFTX_LDPC_Nm"/>.</summary>
    public static readonly int[] kFTX_LDPC_NumRows =
    {
        7, 6, 6, 6, 7, 6, 7, 6, 6, 7, 6, 6, 7, 7, 6, 6,
        6, 7, 6, 7, 6, 7, 6, 6, 6, 7, 6, 6, 6, 7, 6, 6,
        6, 6, 7, 6, 6, 6, 7, 7, 6, 6, 6, 6, 7, 7, 6, 6,
        6, 6, 7, 6, 6, 6, 7, 6, 6, 6, 6, 7, 6, 6, 6, 7,
        6, 6, 6, 7, 7, 6, 6, 7, 6, 6, 6, 6, 6, 6, 6, 7,
        6, 6, 6
    };

    /// <summary>
    /// For each of the 174 codeword bits, the three 1-based parity-check rows
    /// (in <see cref="kFTX_LDPC_Nm"/>) that reference it.
    /// </summary>
    public static readonly int[][] kFTX_LDPC_Mn =
    {
        new[] { 16, 45, 73 },
        new[] { 25, 51, 62 },
        new[] { 33, 58, 78 },
        new[] { 1, 44, 45 },
        new[] { 2, 7, 61 },
        new[] { 3, 6, 54 },
        new[] { 4, 35, 48 },
        new[] { 5, 13, 21 },
        new[] { 8, 56, 79 },
        new[] { 9, 64, 69 },
        new[] { 10, 19, 66 },
        new[] { 11, 36, 60 },
        new[] { 12, 37, 58 },
        new[] { 14, 32, 43 },
        new[] { 15, 63, 80 },
        new[] { 17, 28, 77 },
        new[] { 18, 74, 83 },
        new[] { 22, 53, 81 },
        new[] { 23, 30, 34 },
        new[] { 24, 31, 40 },
        new[] { 26, 41, 76 },
        new[] { 27, 57, 70 },
        new[] { 29, 49, 65 },
        new[] { 3, 38, 78 },
        new[] { 5, 39, 82 },
        new[] { 46, 50, 73 },
        new[] { 51, 52, 74 },
        new[] { 55, 71, 72 },
        new[] { 44, 67, 72 },
        new[] { 43, 68, 78 },
        new[] { 1, 32, 59 },
        new[] { 2, 6, 71 },
        new[] { 4, 16, 54 },
        new[] { 7, 65, 67 },
        new[] { 8, 30, 42 },
        new[] { 9, 22, 31 },
        new[] { 10, 18, 76 },
        new[] { 11, 23, 82 },
        new[] { 12, 28, 61 },
        new[] { 13, 52, 79 },
        new[] { 14, 50, 51 },
        new[] { 15, 81, 83 },
        new[] { 17, 29, 60 },
        new[] { 19, 33, 64 },
        new[] { 20, 26, 73 },
        new[] { 21, 34, 40 },
        new[] { 24, 27, 77 },
        new[] { 25, 55, 58 },
        new[] { 35, 53, 66 },
        new[] { 36, 48, 68 },
        new[] { 37, 46, 75 },
        new[] { 38, 45, 47 },
        new[] { 39, 57, 69 },
        new[] { 41, 56, 62 },
        new[] { 20, 49, 53 },
        new[] { 46, 52, 63 },
        new[] { 45, 70, 75 },
        new[] { 27, 35, 80 },
        new[] { 1, 15, 30 },
        new[] { 2, 68, 80 },
        new[] { 3, 36, 51 },
        new[] { 4, 28, 51 },
        new[] { 5, 31, 56 },
        new[] { 6, 20, 37 },
        new[] { 7, 40, 82 },
        new[] { 8, 60, 69 },
        new[] { 9, 10, 49 },
        new[] { 11, 44, 57 },
        new[] { 12, 39, 59 },
        new[] { 13, 24, 55 },
        new[] { 14, 21, 65 },
        new[] { 16, 71, 78 },
        new[] { 17, 30, 76 },
        new[] { 18, 25, 80 },
        new[] { 19, 61, 83 },
        new[] { 22, 38, 77 },
        new[] { 23, 41, 50 },
        new[] { 7, 26, 58 },
        new[] { 29, 32, 81 },
        new[] { 33, 40, 73 },
        new[] { 18, 34, 48 },
        new[] { 13, 42, 64 },
        new[] { 5, 26, 43 },
        new[] { 47, 69, 72 },
        new[] { 54, 55, 70 },
        new[] { 45, 62, 68 },
        new[] { 10, 63, 67 },
        new[] { 14, 66, 72 },
        new[] { 22, 60, 74 },
        new[] { 35, 39, 79 },
        new[] { 1, 46, 64 },
        new[] { 1, 24, 66 },
        new[] { 2, 5, 70 },
        new[] { 3, 31, 65 },
        new[] { 4, 49, 58 },
        new[] { 1, 4, 5 },
        new[] { 6, 60, 67 },
        new[] { 7, 32, 75 },
        new[] { 8, 48, 82 },
        new[] { 9, 35, 41 },
        new[] { 10, 39, 62 },
        new[] { 11, 14, 61 },
        new[] { 12, 71, 74 },
        new[] { 13, 23, 78 },
        new[] { 11, 35, 55 },
        new[] { 15, 16, 79 },
        new[] { 7, 9, 16 },
        new[] { 17, 54, 63 },
        new[] { 18, 50, 57 },
        new[] { 19, 30, 47 },
        new[] { 20, 64, 80 },
        new[] { 21, 28, 69 },
        new[] { 22, 25, 43 },
        new[] { 13, 22, 37 },
        new[] { 2, 47, 51 },
        new[] { 23, 54, 74 },
        new[] { 26, 34, 72 },
        new[] { 27, 36, 37 },
        new[] { 21, 36, 63 },
        new[] { 29, 40, 44 },
        new[] { 19, 26, 57 },
        new[] { 3, 46, 82 },
        new[] { 14, 15, 58 },
        new[] { 33, 52, 53 },
        new[] { 30, 43, 52 },
        new[] { 6, 9, 52 },
        new[] { 27, 33, 65 },
        new[] { 25, 69, 73 },
        new[] { 38, 55, 83 },
        new[] { 20, 39, 77 },
        new[] { 18, 29, 56 },
        new[] { 32, 48, 71 },
        new[] { 42, 51, 59 },
        new[] { 28, 44, 79 },
        new[] { 34, 60, 62 },
        new[] { 31, 45, 61 },
        new[] { 46, 68, 77 },
        new[] { 6, 24, 76 },
        new[] { 8, 10, 78 },
        new[] { 40, 41, 70 },
        new[] { 17, 50, 53 },
        new[] { 42, 66, 68 },
        new[] { 4, 22, 72 },
        new[] { 36, 64, 81 },
        new[] { 13, 29, 47 },
        new[] { 2, 8, 81 },
        new[] { 56, 67, 73 },
        new[] { 5, 38, 50 },
        new[] { 12, 38, 64 },
        new[] { 59, 72, 80 },
        new[] { 3, 26, 79 },
        new[] { 45, 76, 81 },
        new[] { 1, 65, 74 },
        new[] { 7, 18, 77 },
        new[] { 11, 56, 59 },
        new[] { 14, 39, 54 },
        new[] { 16, 37, 66 },
        new[] { 10, 28, 55 },
        new[] { 15, 60, 70 },
        new[] { 17, 25, 82 },
        new[] { 20, 30, 31 },
        new[] { 12, 67, 68 },
        new[] { 23, 75, 80 },
        new[] { 27, 32, 62 },
        new[] { 24, 69, 75 },
        new[] { 19, 21, 71 },
        new[] { 34, 53, 61 },
        new[] { 35, 46, 47 },
        new[] { 33, 59, 76 },
        new[] { 40, 43, 83 },
        new[] { 41, 42, 63 },
        new[] { 49, 75, 83 },
        new[] { 20, 44, 48 },
        new[] { 42, 49, 57 }
    };

    /// <summary>Parity generator matrix [M][12], bit-packed MSB first.</summary>
    public static readonly byte[][] kFTX_LDPC_generator =
    {
        new byte[] { 0x83, 0x29, 0xce, 0x11, 0xbf, 0x31, 0xea, 0xf5, 0x09, 0xf2, 0x7f, 0xc0 },
        new byte[] { 0x76, 0x1c, 0x26, 0x4e, 0x25, 0xc2, 0x59, 0x33, 0x54, 0x93, 0x13, 0x20 },
        new byte[] { 0xdc, 0x26, 0x59, 0x02, 0xfb, 0x27, 0x7c, 0x64, 0x10, 0xa1, 0xbd, 0xc0 },
        new byte[] { 0x1b, 0x3f, 0x41, 0x78, 0x58, 0xcd, 0x2d, 0xd3, 0x3e, 0xc7, 0xf6, 0x20 },
        new byte[] { 0x09, 0xfd, 0xa4, 0xfe, 0xe0, 0x41, 0x95, 0xfd, 0x03, 0x47, 0x83, 0xa0 },
        new byte[] { 0x07, 0x7c, 0xcc, 0xc1, 0x1b, 0x88, 0x73, 0xed, 0x5c, 0x3d, 0x48, 0xa0 },
        new byte[] { 0x29, 0xb6, 0x2a, 0xfe, 0x3c, 0xa0, 0x36, 0xf4, 0xfe, 0x1a, 0x9d, 0xa0 },
        new byte[] { 0x60, 0x54, 0xfa, 0xf5, 0xf3, 0x5d, 0x96, 0xd3, 0xb0, 0xc8, 0xc3, 0xe0 },
        new byte[] { 0xe2, 0x07, 0x98, 0xe4, 0x31, 0x0e, 0xed, 0x27, 0x88, 0x4a, 0xe9, 0x00 },
        new byte[] { 0x77, 0x5c, 0x9c, 0x08, 0xe8, 0x0e, 0x26, 0xdd, 0xae, 0x56, 0x31, 0x80 },
        new byte[] { 0xb0, 0xb8, 0x11, 0x02, 0x8c, 0x2b, 0xf9, 0x97, 0x21, 0x34, 0x87, 0xc0 },
        new byte[] { 0x18, 0xa0, 0xc9, 0x23, 0x1f, 0xc6, 0x0a, 0xdf, 0x5c, 0x5e, 0xa3, 0x20 },
        new byte[] { 0x76, 0x47, 0x1e, 0x83, 0x02, 0xa0, 0x72, 0x1e, 0x01, 0xb1, 0x2b, 0x80 },
        new byte[] { 0xff, 0xbc, 0xcb, 0x80, 0xca, 0x83, 0x41, 0xfa, 0xfb, 0x47, 0xb2, 0xe0 },
        new byte[] { 0x66, 0xa7, 0x2a, 0x15, 0x8f, 0x93, 0x25, 0xa2, 0xbf, 0x67, 0x17, 0x00 },
        new byte[] { 0xc4, 0x24, 0x36, 0x89, 0xfe, 0x85, 0xb1, 0xc5, 0x13, 0x63, 0xa1, 0x80 },
        new byte[] { 0x0d, 0xff, 0x73, 0x94, 0x14, 0xd1, 0xa1, 0xb3, 0x4b, 0x1c, 0x27, 0x00 },
        new byte[] { 0x15, 0xb4, 0x88, 0x30, 0x63, 0x6c, 0x8b, 0x99, 0x89, 0x49, 0x72, 0xe0 },
        new byte[] { 0x29, 0xa8, 0x9c, 0x0d, 0x3d, 0xe8, 0x1d, 0x66, 0x54, 0x89, 0xb0, 0xe0 },
        new byte[] { 0x4f, 0x12, 0x6f, 0x37, 0xfa, 0x51, 0xcb, 0xe6, 0x1b, 0xd6, 0xb9, 0x40 },
        new byte[] { 0x99, 0xc4, 0x72, 0x39, 0xd0, 0xd9, 0x7d, 0x3c, 0x84, 0xe0, 0x94, 0x00 },
        new byte[] { 0x19, 0x19, 0xb7, 0x51, 0x19, 0x76, 0x56, 0x21, 0xbb, 0x4f, 0x1e, 0x80 },
        new byte[] { 0x09, 0xdb, 0x12, 0xd7, 0x31, 0xfa, 0xee, 0x0b, 0x86, 0xdf, 0x6b, 0x80 },
        new byte[] { 0x48, 0x8f, 0xc3, 0x3d, 0xf4, 0x3f, 0xbd, 0xee, 0xa4, 0xea, 0xfb, 0x40 },
        new byte[] { 0x82, 0x74, 0x23, 0xee, 0x40, 0xb6, 0x75, 0xf7, 0x56, 0xeb, 0x5f, 0xe0 },
        new byte[] { 0xab, 0xe1, 0x97, 0xc4, 0x84, 0xcb, 0x74, 0x75, 0x71, 0x44, 0xa9, 0xa0 },
        new byte[] { 0x2b, 0x50, 0x0e, 0x4b, 0xc0, 0xec, 0x5a, 0x6d, 0x2b, 0xdb, 0xdd, 0x00 },
        new byte[] { 0xc4, 0x74, 0xaa, 0x53, 0xd7, 0x02, 0x18, 0x76, 0x16, 0x69, 0x36, 0x00 },
        new byte[] { 0x8e, 0xba, 0x1a, 0x13, 0xdb, 0x33, 0x90, 0xbd, 0x67, 0x18, 0xce, 0xc0 },
        new byte[] { 0x75, 0x38, 0x44, 0x67, 0x3a, 0x27, 0x78, 0x2c, 0xc4, 0x20, 0x12, 0xe0 },
        new byte[] { 0x06, 0xff, 0x83, 0xa1, 0x45, 0xc3, 0x70, 0x35, 0xa5, 0xc1, 0x26, 0x80 },
        new byte[] { 0x3b, 0x37, 0x41, 0x78, 0x58, 0xcc, 0x2d, 0xd3, 0x3e, 0xc3, 0xf6, 0x20 },
        new byte[] { 0x9a, 0x4a, 0x5a, 0x28, 0xee, 0x17, 0xca, 0x9c, 0x32, 0x48, 0x42, 0xc0 },
        new byte[] { 0xbc, 0x29, 0xf4, 0x65, 0x30, 0x9c, 0x97, 0x7e, 0x89, 0x61, 0x0a, 0x40 },
        new byte[] { 0x26, 0x63, 0xae, 0x6d, 0xdf, 0x8b, 0x5c, 0xe2, 0xbb, 0x29, 0x48, 0x80 },
        new byte[] { 0x46, 0xf2, 0x31, 0xef, 0xe4, 0x57, 0x03, 0x4c, 0x18, 0x14, 0x41, 0x80 },
        new byte[] { 0x3f, 0xb2, 0xce, 0x85, 0xab, 0xe9, 0xb0, 0xc7, 0x2e, 0x06, 0xfb, 0xe0 },
        new byte[] { 0xde, 0x87, 0x48, 0x1f, 0x28, 0x2c, 0x15, 0x39, 0x71, 0xa0, 0xa2, 0xe0 },
        new byte[] { 0xfc, 0xd7, 0xcc, 0xf2, 0x3c, 0x69, 0xfa, 0x99, 0xbb, 0xa1, 0x41, 0x20 },
        new byte[] { 0xf0, 0x26, 0x14, 0x47, 0xe9, 0x49, 0x0c, 0xa8, 0xe4, 0x74, 0xce, 0xc0 },
        new byte[] { 0x44, 0x10, 0x11, 0x58, 0x18, 0x19, 0x6f, 0x95, 0xcd, 0xd7, 0x01, 0x20 },
        new byte[] { 0x08, 0x8f, 0xc3, 0x1d, 0xf4, 0xbf, 0xbd, 0xe2, 0xa4, 0xea, 0xfb, 0x40 },
        new byte[] { 0xb8, 0xfe, 0xf1, 0xb6, 0x30, 0x77, 0x29, 0xfb, 0x0a, 0x07, 0x8c, 0x00 },
        new byte[] { 0x5a, 0xfe, 0xa7, 0xac, 0xcc, 0xb7, 0x7b, 0xbc, 0x9d, 0x99, 0xa9, 0x00 },
        new byte[] { 0x49, 0xa7, 0x01, 0x6a, 0xc6, 0x53, 0xf6, 0x5e, 0xcd, 0xc9, 0x07, 0x60 },
        new byte[] { 0x19, 0x44, 0xd0, 0x85, 0xbe, 0x4e, 0x7d, 0xa8, 0xd6, 0xcc, 0x7d, 0x00 },
        new byte[] { 0x25, 0x1f, 0x62, 0xad, 0xc4, 0x03, 0x2f, 0x0e, 0xe7, 0x14, 0x00, 0x20 },
        new byte[] { 0x56, 0x47, 0x1f, 0x87, 0x02, 0xa0, 0x72, 0x1e, 0x00, 0xb1, 0x2b, 0x80 },
        new byte[] { 0x2b, 0x8e, 0x49, 0x23, 0xf2, 0xdd, 0x51, 0xe2, 0xd5, 0x37, 0xfa, 0x00 },
        new byte[] { 0x6b, 0x55, 0x0a, 0x40, 0xa6, 0x6f, 0x47, 0x55, 0xde, 0x95, 0xc2, 0x60 },
        new byte[] { 0xa1, 0x8a, 0xd2, 0x8d, 0x4e, 0x27, 0xfe, 0x92, 0xa4, 0xf6, 0xc8, 0x40 },
        new byte[] { 0x10, 0xc2, 0xe5, 0x86, 0x38, 0x8c, 0xb8, 0x2a, 0x3d, 0x80, 0x75, 0x80 },
        new byte[] { 0xef, 0x34, 0xa4, 0x18, 0x17, 0xee, 0x02, 0x13, 0x3d, 0xb2, 0xeb, 0x00 },
        new byte[] { 0x7e, 0x9c, 0x0c, 0x54, 0x32, 0x5a, 0x9c, 0x15, 0x83, 0x6e, 0x00, 0x00 },
        new byte[] { 0x36, 0x93, 0xe5, 0x72, 0xd1, 0xfd, 0xe4, 0xcd, 0xf0, 0x79, 0xe8, 0x60 },
        new byte[] { 0xbf, 0xb2, 0xce, 0xc5, 0xab, 0xe1, 0xb0, 0xc7, 0x2e, 0x07, 0xfb, 0xe0 },
        new byte[] { 0x7e, 0xe1, 0x82, 0x30, 0xc5, 0x83, 0xcc, 0xcc, 0x57, 0xd4, 0xb0, 0x80 },
        new byte[] { 0xa0, 0x66, 0xcb, 0x2f, 0xed, 0xaf, 0xc9, 0xf5, 0x26, 0x64, 0x12, 0x60 },
        new byte[] { 0xbb, 0x23, 0x72, 0x5a, 0xbc, 0x47, 0xcc, 0x5f, 0x4c, 0xc4, 0xcd, 0x20 },
        new byte[] { 0xde, 0xd9, 0xdb, 0xa3, 0xbe, 0xe4, 0x0c, 0x59, 0xb5, 0x60, 0x9b, 0x40 },
        new byte[] { 0xd9, 0xa7, 0x01, 0x6a, 0xc6, 0x53, 0xe6, 0xde, 0xcd, 0xc9, 0x03, 0x60 },
        new byte[] { 0x9a, 0xd4, 0x6a, 0xed, 0x5f, 0x70, 0x7f, 0x28, 0x0a, 0xb5, 0xfc, 0x40 },
        new byte[] { 0xe5, 0x92, 0x1c, 0x77, 0x82, 0x25, 0x87, 0x31, 0x6d, 0x7d, 0x3c, 0x20 },
        new byte[] { 0x4f, 0x14, 0xda, 0x82, 0x42, 0xa8, 0xb8, 0x6d, 0xca, 0x73, 0x35, 0x20 },
        new byte[] { 0x8b, 0x8b, 0x50, 0x7a, 0xd4, 0x67, 0xd4, 0x44, 0x1d, 0xf7, 0x70, 0xe0 },
        new byte[] { 0x22, 0x83, 0x1c, 0x9c, 0xf1, 0x16, 0x94, 0x67, 0xad, 0x04, 0xb6, 0x80 },
        new byte[] { 0x21, 0x3b, 0x83, 0x8f, 0xe2, 0xae, 0x54, 0xc3, 0x8e, 0xe7, 0x18, 0x00 },
        new byte[] { 0x5d, 0x92, 0x6b, 0x6d, 0xd7, 0x1f, 0x08, 0x51, 0x81, 0xa4, 0xe1, 0x20 },
        new byte[] { 0x66, 0xab, 0x79, 0xd4, 0xb2, 0x9e, 0xe6, 0xe6, 0x95, 0x09, 0xe5, 0x60 },
        new byte[] { 0x95, 0x81, 0x48, 0x68, 0x2d, 0x74, 0x8a, 0x38, 0xdd, 0x68, 0xba, 0xa0 },
        new byte[] { 0xb8, 0xce, 0x02, 0x0c, 0xf0, 0x69, 0xc3, 0x2a, 0x72, 0x3a, 0xb1, 0x40 },
        new byte[] { 0xf4, 0x33, 0x1d, 0x6d, 0x46, 0x16, 0x07, 0xe9, 0x57, 0x52, 0x74, 0x60 },
        new byte[] { 0x6d, 0xa2, 0x3b, 0xa4, 0x24, 0xb9, 0x59, 0x61, 0x33, 0xcf, 0x9c, 0x80 },
        new byte[] { 0xa6, 0x36, 0xbc, 0xbc, 0x7b, 0x30, 0xc5, 0xfb, 0xea, 0xe6, 0x7f, 0xe0 },
        new byte[] { 0x5c, 0xb0, 0xd8, 0x6a, 0x07, 0xdf, 0x65, 0x4a, 0x90, 0x89, 0xa2, 0x00 },
        new byte[] { 0xf1, 0x1f, 0x10, 0x68, 0x48, 0x78, 0x0f, 0xc9, 0xec, 0xdd, 0x80, 0xa0 },
        new byte[] { 0x1f, 0xbb, 0x53, 0x64, 0xfb, 0x8d, 0x2c, 0x9d, 0x73, 0x0d, 0x5b, 0xa0 },
        new byte[] { 0xfc, 0xb8, 0x6b, 0xc7, 0x0a, 0x50, 0xc9, 0xd0, 0x2a, 0x5d, 0x03, 0x40 },
        new byte[] { 0xa5, 0x34, 0x43, 0x30, 0x29, 0xea, 0xc1, 0x5f, 0x32, 0x2e, 0x34, 0xc0 },
        new byte[] { 0xc9, 0x89, 0xd9, 0xc7, 0xc3, 0xd3, 0xb8, 0xc5, 0x5d, 0x75, 0x13, 0x00 },
        new byte[] { 0x7b, 0xb3, 0x8b, 0x2f, 0x01, 0x86, 0xd4, 0x66, 0x43, 0xae, 0x96, 0x20 },
        new byte[] { 0x26, 0x44, 0xeb, 0xad, 0xeb, 0x44, 0xb9, 0x46, 0x7d, 0x1f, 0x42, 0xc0 },
        new byte[] { 0x60, 0x8c, 0xc8, 0x57, 0x59, 0x4b, 0xfb, 0xb5, 0x5d, 0x69, 0x60, 0x00 }
    };

    /// <summary>
    /// Byte-wise CRC-14 lookup table (polynomial 0x2757, width 14, MSB first).
    /// Generated from the same division as <see cref="Ft8Crc.Compute"/>:
    /// table[b] = 8 modulo-2 divisions starting with (b &lt;&lt; 6).
    /// </summary>
    public static readonly ushort[] kFTX_CRC14_Table =
    {
        0x0000, 0x2757, 0x29F9, 0x0EAE, 0x34A5, 0x13F2, 0x1D5C, 0x3A0B,
        0x0E1D, 0x294A, 0x27E4, 0x00B3, 0x3AB8, 0x1DEF, 0x1341, 0x3416,
        0x1C3A, 0x3B6D, 0x35C3, 0x1294, 0x289F, 0x0FC8, 0x0166, 0x2631,
        0x1227, 0x3570, 0x3BDE, 0x1C89, 0x2682, 0x01D5, 0x0F7B, 0x282C,
        0x3874, 0x1F23, 0x118D, 0x36DA, 0x0CD1, 0x2B86, 0x2528, 0x027F,
        0x3669, 0x113E, 0x1F90, 0x38C7, 0x02CC, 0x259B, 0x2B35, 0x0C62,
        0x244E, 0x0319, 0x0DB7, 0x2AE0, 0x10EB, 0x37BC, 0x3912, 0x1E45,
        0x2A53, 0x0D04, 0x03AA, 0x24FD, 0x1EF6, 0x39A1, 0x370F, 0x1058,
        0x17BF, 0x30E8, 0x3E46, 0x1911, 0x231A, 0x044D, 0x0AE3, 0x2DB4,
        0x19A2, 0x3EF5, 0x305B, 0x170C, 0x2D07, 0x0A50, 0x04FE, 0x23A9,
        0x0B85, 0x2CD2, 0x227C, 0x052B, 0x3F20, 0x1877, 0x16D9, 0x318E,
        0x0598, 0x22CF, 0x2C61, 0x0B36, 0x313D, 0x166A, 0x18C4, 0x3F93,
        0x2FCB, 0x089C, 0x0632, 0x2165, 0x1B6E, 0x3C39, 0x3297, 0x15C0,
        0x21D6, 0x0681, 0x082F, 0x2F78, 0x1573, 0x3224, 0x3C8A, 0x1BDD,
        0x33F1, 0x14A6, 0x1A08, 0x3D5F, 0x0754, 0x2003, 0x2EAD, 0x09FA,
        0x3DEC, 0x1ABB, 0x1415, 0x3342, 0x0949, 0x2E1E, 0x20B0, 0x07E7,
        0x2F7E, 0x0829, 0x0687, 0x21D0, 0x1BDB, 0x3C8C, 0x3222, 0x1575,
        0x2163, 0x0634, 0x089A, 0x2FCD, 0x15C6, 0x3291, 0x3C3F, 0x1B68,
        0x3344, 0x1413, 0x1ABD, 0x3DEA, 0x07E1, 0x20B6, 0x2E18, 0x094F,
        0x3D59, 0x1A0E, 0x14A0, 0x33F7, 0x09FC, 0x2EAB, 0x2005, 0x0752,
        0x170A, 0x305D, 0x3EF3, 0x19A4, 0x23AF, 0x04F8, 0x0A56, 0x2D01,
        0x1917, 0x3E40, 0x30EE, 0x17B9, 0x2DB2, 0x0AE5, 0x044B, 0x231C,
        0x0B30, 0x2C67, 0x22C9, 0x059E, 0x3F95, 0x18C2, 0x166C, 0x313B,
        0x052D, 0x227A, 0x2CD4, 0x0B83, 0x3188, 0x16DF, 0x1871, 0x3F26,
        0x38C1, 0x1F96, 0x1138, 0x366F, 0x0C64, 0x2B33, 0x259D, 0x02CA,
        0x36DC, 0x118B, 0x1F25, 0x3872, 0x0279, 0x252E, 0x2B80, 0x0CD7,
        0x24FB, 0x03AC, 0x0D02, 0x2A55, 0x105E, 0x3709, 0x39A7, 0x1EF0,
        0x2AE6, 0x0DB1, 0x031F, 0x2448, 0x1E43, 0x3914, 0x37BA, 0x10ED,
        0x00B5, 0x27E2, 0x294C, 0x0E1B, 0x3410, 0x1347, 0x1DE9, 0x3ABE,
        0x0EA8, 0x29FF, 0x2751, 0x0006, 0x3A0D, 0x1D5A, 0x13F4, 0x34A3,
        0x1C8F, 0x3BD8, 0x3576, 0x1221, 0x282A, 0x0F7D, 0x01D3, 0x2684,
        0x1292, 0x35C5, 0x3B6B, 0x1C3C, 0x2637, 0x0160, 0x0FCE, 0x2899,
    };

    /// <summary>Throws if any translated array has the wrong shape.</summary>
    public static void VerifyArrays()
    {
        Check(nameof(kFT8_Costas), kFT8_Costas.Length, 7);
        Check(nameof(kFT4_Costas), kFT4_Costas.Length, 4);
        for (int i = 0; i < kFT4_Costas.Length; i++)
            Check($"{nameof(kFT4_Costas)}[{i}]", kFT4_Costas[i].Length, 4);
        Check(nameof(kFT4_CostasFirst), kFT4_CostasFirst.Length, 4);
        Check(nameof(kFT8_CodeMap), kFT8_CodeMap.Length, 8);
        Check(nameof(kFT4_CodeMap), kFT4_CodeMap.Length, 4);
        Check(nameof(kFT4_XOR_sequence), kFT4_XOR_sequence.Length, 10);

        Check(nameof(kFTX_LDPC_Nm), kFTX_LDPC_Nm.Length, FTX_LDPC_M);
        for (int i = 0; i < kFTX_LDPC_Nm.Length; i++)
            Check($"{nameof(kFTX_LDPC_Nm)}[{i}]", kFTX_LDPC_Nm[i].Length, 7);

        Check(nameof(kFTX_LDPC_NumRows), kFTX_LDPC_NumRows.Length, FTX_LDPC_M);
        for (int i = 0; i < kFTX_LDPC_NumRows.Length; i++)
        {
            int n = kFTX_LDPC_NumRows[i];
            if (n < 6 || n > 7)
                throw new InvalidOperationException($"{nameof(kFTX_LDPC_NumRows)}[{i}] = {n}; expected 6 or 7.");
        }

        Check(nameof(kFTX_LDPC_Mn), kFTX_LDPC_Mn.Length, FTX_LDPC_N);
        for (int i = 0; i < kFTX_LDPC_Mn.Length; i++)
            Check($"{nameof(kFTX_LDPC_Mn)}[{i}]", kFTX_LDPC_Mn[i].Length, 3);

        Check(nameof(kFTX_LDPC_generator), kFTX_LDPC_generator.Length, FTX_LDPC_M);
        for (int i = 0; i < kFTX_LDPC_generator.Length; i++)
            Check($"{nameof(kFTX_LDPC_generator)}[{i}]", kFTX_LDPC_generator[i].Length, FTX_LDPC_K_BYTES);

        Check(nameof(kFTX_CRC14_Table), kFTX_CRC14_Table.Length, 256);
    }

    private static void Check(string name, int actual, int expected)
    {
        if (actual != expected)
            throw new InvalidOperationException($"{name} has length {actual}; expected {expected}.");
    }
}

/// <summary>14-bit CRC used by FT8 and FT4 (kgoba/ft8_lib, ft8/crc.c).</summary>
internal static class Ft8Crc
{
    private const int Polynomial = Ft8Constants.FT8_CRC_POLYNOMIAL;
    private const int TopBit = 1 << (Ft8Constants.FT8_CRC_WIDTH - 1);
    private const int Mask = (TopBit << 1) - 1;

    /// <summary>
    /// Compute the 14-bit CRC of <paramref name="nbits"/> bits of
    /// <paramref name="data"/> (MSB first). Same as ftx_compute_crc().
    /// </summary>
    public static ushort Compute(byte[] data, int nbits)
    {
        int remainder = 0;
        int idxByte = 0;

        for (int idxBit = 0; idxBit < nbits; ++idxBit)
        {
            if (idxBit % 8 == 0)
            {
                // Bring the next byte into the remainder (C shifts by 14 - 8).
                remainder ^= data[idxByte] << (Ft8Constants.FT8_CRC_WIDTH - 8);
                ++idxByte;
            }

            if ((remainder & TopBit) != 0)
                remainder = (remainder << 1) ^ Polynomial;
            else
                remainder <<= 1;
        }

        return (ushort)(remainder & Mask);
    }

    /// <summary>Extract the 14-bit CRC from a packed 91-bit message.</summary>
    public static ushort Extract(byte[] a91)
    {
        return (ushort)(((a91[9] & 0x07) << 11) | (a91[10] << 3) | (a91[11] >> 5));
    }
}
