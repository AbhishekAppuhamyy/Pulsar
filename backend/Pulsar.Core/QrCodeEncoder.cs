using System.Text;

namespace Pulsar.Core;

/// <summary>
/// Minimal, deterministic, zero-dependency ISO/IEC 18004 QR Code encoder (Byte mode, ECC Level L, Versions 1..15).
/// Sufficient for Pulsar V1 PairingQrPayload JSON (~220..340 UTF-8 bytes).
/// </summary>
public static class QrCodeEncoder
{
    // Capacity in bytes for ECC Level L, Byte mode (versions 1..15)
    private static readonly int[] ByteCapacityL =
    [
        0, 17, 32, 53, 78, 106, 134, 154, 192, 230, 271, 321, 367, 425, 458, 520
    ];

    // Total codewords for versions 1..15
    private static readonly int[] TotalCodewords =
    [
        0, 26, 44, 70, 100, 134, 172, 196, 242, 292, 346, 404, 466, 532, 581, 655
    ];

    // ECC codewords per block for Level L (versions 1..15)
    private static readonly int[] EccPerBlockL =
    [
        0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22
    ];

    // Number of EC blocks for Level L (versions 1..15)
    private static readonly int[] NumBlocksL =
    [
        0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6
    ];

    public static bool[,] Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] data = Encoding.UTF8.GetBytes(text);

        int version = 0;
        for (int v = 1; v < ByteCapacityL.Length; v++)
        {
            if (data.Length <= ByteCapacityL[v])
            {
                version = v;
                break;
            }
        }

        if (version == 0)
            throw new ArgumentException($"Payload length ({data.Length} bytes) exceeds supported QR capacity.", nameof(text));

        byte[] codewords = BuildCodewords(data, version);
        int size = version * 4 + 17;
        bool[,] modules = new bool[size, size];
        bool[,] isFunction = new bool[size, size];

        DrawFunctionPatterns(modules, isFunction, version);
        DrawCodewords(modules, isFunction, codewords);

        // Apply mask pattern 0 ((r + c) % 2 == 0) and write format info for ECC L (01) + mask 0 (000).
        ApplyMask0(modules, isFunction);
        DrawFormatBits(modules, isFunction, eccBits: 1, mask: 0);

        if (version >= 7)
            DrawVersionBits(modules, isFunction, version);

        return modules;
    }

    private static byte[] BuildCodewords(byte[] data, int version)
    {
        int totalCw = TotalCodewords[version];
        int eccPerBlock = EccPerBlockL[version];
        int numBlocks = NumBlocksL[version];
        int dataCwCount = totalCw - eccPerBlock * numBlocks;

        var bits = new List<int>(dataCwCount * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode
        AppendBits(bits, data.Length, version <= 9 ? 8 : 16);
        foreach (byte b in data)
            AppendBits(bits, b, 8);

        int maxBits = dataCwCount * 8;
        int terminator = Math.Min(4, maxBits - bits.Count);
        AppendBits(bits, 0, terminator);
        while (bits.Count % 8 != 0)
            bits.Add(0);

        byte[] dataCw = new byte[dataCwCount];
        int idx = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            int val = 0;
            for (int b = 0; b < 8; b++)
                val = (val << 1) | bits[i + b];
            dataCw[idx++] = (byte)val;
        }

        byte[] padBytes = [0xEC, 0x11];
        int padIdx = 0;
        while (idx < dataCwCount)
            dataCw[idx++] = padBytes[padIdx++ & 1];

        // Split into blocks & compute Reed-Solomon ECC
        int shortBlockLen = dataCwCount / numBlocks;
        int numLongBlocks = dataCwCount % numBlocks;
        int numShortBlocks = numBlocks - numLongBlocks;

        byte[][] dataBlocks = new byte[numBlocks][];
        byte[][] eccBlocks = new byte[numBlocks][];
        byte[] generator = ComputeRsGenerator(eccPerBlock);

        int offset = 0;
        for (int i = 0; i < numBlocks; i++)
        {
            int len = shortBlockLen + (i >= numShortBlocks ? 1 : 0);
            byte[] block = new byte[len];
            Array.Copy(dataCw, offset, block, 0, len);
            offset += len;
            dataBlocks[i] = block;
            eccBlocks[i] = ComputeRsRemainder(block, generator);
        }

        var result = new byte[totalCw];
        int outIdx = 0;
        int maxDataLen = shortBlockLen + (numLongBlocks > 0 ? 1 : 0);
        for (int i = 0; i < maxDataLen; i++)
        {
            for (int b = 0; b < numBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                    result[outIdx++] = dataBlocks[b][i];
            }
        }

        for (int i = 0; i < eccPerBlock; i++)
        {
            for (int b = 0; b < numBlocks; b++)
                result[outIdx++] = eccBlocks[b][i];
        }

        return result;
    }

    private static void AppendBits(List<int> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
            bits.Add((value >> i) & 1);
    }

    private static byte[] ComputeRsGenerator(int degree)
    {
        byte[] poly = new byte[degree];
        poly[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                poly[j] = GfMul(poly[j], root);
                if (j + 1 < degree)
                    poly[j] ^= poly[j + 1];
            }
            root = GfMul(root, 0x02);
        }
        return poly;
    }

    private static byte[] ComputeRsRemainder(byte[] data, byte[] generator)
    {
        byte[] rem = new byte[generator.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (int i = 0; i < generator.Length; i++)
                rem[i] ^= GfMul(generator[i], factor);
        }
        return rem;
    }

    private static byte GfMul(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] m, bool[,] f, int version)
    {
        int size = m.GetLength(0);

        // Timing patterns
        for (int i = 0; i < size; i++)
        {
            SetFunc(m, f, 6, i, (i & 1) == 0);
            SetFunc(m, f, i, 6, (i & 1) == 0);
        }

        // Finder patterns + separators
        DrawFinder(m, f, 3, 3);
        DrawFinder(m, f, size - 4, 3);
        DrawFinder(m, f, 3, size - 4);

        // Alignment patterns
        int[] alignPos = GetAlignmentPositions(version);
        for (int i = 0; i < alignPos.Length; i++)
        {
            for (int j = 0; j < alignPos.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == alignPos.Length - 1) || (i == alignPos.Length - 1 && j == 0))
                    continue;
                DrawAlignment(m, f, alignPos[i], alignPos[j]);
            }
        }

        // Reserve format info & dark module
        DrawFormatBits(m, f, 1, 0);
        SetFunc(m, f, size - 8, 8, true);

        if (version >= 7)
            DrawVersionBits(m, f, version);
    }

    private static void DrawFinder(bool[,] m, bool[,] f, int cr, int cc)
    {
        int size = m.GetLength(0);
        for (int dr = -4; dr <= 4; dr++)
        {
            for (int dc = -4; dc <= 4; dc++)
            {
                int r = cr + dr;
                int c = cc + dc;
                if (r < 0 || r >= size || c < 0 || c >= size) continue;
                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                SetFunc(m, f, r, c, dist != 2 && dist != 4);
            }
        }
    }

    private static void DrawAlignment(bool[,] m, bool[,] f, int cr, int cc)
    {
        for (int dr = -2; dr <= 2; dr++)
        {
            for (int dc = -2; dc <= 2; dc++)
            {
                int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                SetFunc(m, f, cr + dr, cc + dc, dist != 1);
            }
        }
    }

    private static int[] GetAlignmentPositions(int version)
    {
        if (version == 1) return Array.Empty<int>();
        int numAlign = version / 7 + 2;
        int step = version == 32 ? 26 : ((version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2)) * 2;
        int[] result = new int[numAlign];
        result[0] = 6;
        int pos = version * 4 + 10;
        for (int i = numAlign - 1; i >= 1; i--)
        {
            result[i] = pos;
            pos -= step;
        }
        return result;
    }

    private static void DrawFormatBits(bool[,] m, bool[,] f, int eccBits, int mask)
    {
        int size = m.GetLength(0);
        int data = (eccBits << 3) | mask;
        int rem = data;
        for (int i = 0; i < 10; i++)
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = ((data << 10) | rem) ^ 0x5412;

        for (int i = 0; i <= 5; i++) SetFunc(m, f, 8, i, ((bits >> i) & 1) != 0);
        SetFunc(m, f, 8, 7, ((bits >> 6) & 1) != 0);
        SetFunc(m, f, 8, 8, ((bits >> 7) & 1) != 0);
        SetFunc(m, f, 7, 8, ((bits >> 8) & 1) != 0);
        for (int i = 9; i < 15; i++) SetFunc(m, f, 14 - i, 8, ((bits >> i) & 1) != 0);

        for (int i = 0; i < 8; i++) SetFunc(m, f, size - 1 - i, 8, ((bits >> i) & 1) != 0);
        for (int i = 8; i < 15; i++) SetFunc(m, f, 8, size - 15 + i, ((bits >> i) & 1) != 0);
    }

    private static void DrawVersionBits(bool[,] m, bool[,] f, int version)
    {
        int size = m.GetLength(0);
        int rem = version;
        for (int i = 0; i < 12; i++)
            rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        int bits = (version << 12) | rem;

        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = size - 11 + (i % 3);
            int b = i / 3;
            SetFunc(m, f, a, b, bit);
            SetFunc(m, f, b, a, bit);
        }
    }

    private static void DrawCodewords(bool[,] m, bool[,] f, byte[] codewords)
    {
        int size = m.GetLength(0);
        int bitIdx = 0;
        int totalBits = codewords.Length * 8;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                bool upward = ((right + 1) & 2) == 0;
                int r = upward ? size - 1 - vert : vert;
                for (int j = 0; j < 2; j++)
                {
                    int c = right - j;
                    if (!f[r, c])
                    {
                        bool dark = false;
                        if (bitIdx < totalBits)
                            dark = ((codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        m[r, c] = dark;
                        bitIdx++;
                    }
                }
            }
        }
    }

    private static void ApplyMask0(bool[,] m, bool[,] f)
    {
        int size = m.GetLength(0);
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (!f[r, c] && ((r + c) & 1) == 0)
                    m[r, c] = !m[r, c];
            }
        }
    }

    private static void SetFunc(bool[,] m, bool[,] f, int r, int c, bool dark)
    {
        m[r, c] = dark;
        f[r, c] = true;
    }
}
