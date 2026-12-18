// Spec: ISO/IEC 18004:2015 (QR Code bar code symbology specification), Clauses 7-8 and Annexes C-E.

using System.Globalization;
using System.Text;

namespace Rex.Media.Net;

/// <summary>An immutable QR Code matrix where true means a dark module.</summary>
public sealed class QrMatrix
{
    private readonly bool[] _modules;

    internal QrMatrix(int version, int size, bool[] modules)
    {
        Version = version;
        Size = size;
        _modules = modules;
    }

    public int Version { get; }

    public int Size { get; }

    public bool this[int x, int y] => _modules[(y * Size) + x];

    /// <summary>Renders the matrix as a self-contained crisp SVG with <paramref name="quietZone"/> modules of margin.</summary>
    public string ToSvg(int quietZone = 4, string darkColor = "#000000", string lightColor = "#ffffff")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quietZone);

        var total = Size + (quietZone * 2);
        var sb = new StringBuilder(Size * Size * 10);
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" shape-rendering=\"crispEdges\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{total}\" height=\"{total}\" fill=\"{lightColor}\"/>");
        sb.Append("<path fill=\"").Append(darkColor).Append("\" d=\"");
        for (var y = 0; y < Size; y++)
        {
            var runStart = -1;
            for (var x = 0; x <= Size; x++)
            {
                var dark = x < Size && this[x, y];
                if (dark && runStart < 0)
                {
                    runStart = x;
                }
                else if (!dark && runStart >= 0)
                {
                    sb.Append(CultureInfo.InvariantCulture, $"M{runStart + quietZone},{y + quietZone}h{x - runStart}v1h-{x - runStart}z");
                    runStart = -1;
                }
            }
        }

        sb.Append("\"/></svg>");
        return sb.ToString();
    }
}

/// <summary>Clean-room ISO/IEC 18004 QR Code encoder (Byte mode, Error Correction Level M, Versions 1-10).</summary>
public static class QrCode
{
    private readonly record struct VersionSpec(int Version, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data, int[] Alignments)
    {
        public int DataCodewords => (G1Blocks * G1Data) + (G2Blocks * G2Data);
    }

    private static readonly VersionSpec[] Specs =
    [
        new(1, 10, 1, 16, 0, 0, []),
        new(2, 16, 1, 28, 0, 0, [6, 18]),
        new(3, 26, 1, 44, 0, 0, [6, 22]),
        new(4, 18, 2, 32, 0, 0, [6, 26]),
        new(5, 24, 2, 43, 0, 0, [6, 30]),
        new(6, 16, 4, 27, 0, 0, [6, 34]),
        new(7, 18, 4, 31, 0, 0, [6, 22, 38]),
        new(8, 22, 2, 38, 2, 39, [6, 24, 42]),
        new(9, 22, 3, 36, 2, 37, [6, 26, 46]),
        new(10, 26, 4, 43, 1, 44, [6, 28, 50]),
    ];

    public static QrMatrix Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length == 0)
        {
            throw new ArgumentException("QR payload must not be empty.", nameof(text));
        }

        var spec = SelectVersion(bytes.Length);
        var dataCodewords = BuildDataCodewords(bytes, spec);
        var finalBytes = InterleaveWithEc(dataCodewords, spec);

        var size = (spec.Version * 4) + 17;
        var isFunction = new bool[size * size];
        var baseModules = new bool[size * size];
        PlaceFunctionPatterns(spec, size, baseModules, isFunction);
        PlaceDataBits(finalBytes, size, baseModules, isFunction);

        var bestMask = 0;
        var bestScore = int.MaxValue;
        bool[]? bestModules = null;

        for (var mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[])baseModules.Clone();
            ApplyMask(candidate, isFunction, size, mask);
            WriteFormatBits(candidate, size, mask);
            var score = PenaltyScore(candidate, size);
            if (score < bestScore)
            {
                bestScore = score;
                bestMask = mask;
                bestModules = candidate;
            }
        }

        _ = bestMask;
        return new QrMatrix(spec.Version, size, bestModules!);
    }

    private static VersionSpec SelectVersion(int byteCount)
    {
        foreach (var spec in Specs)
        {
            var countBits = spec.Version <= 9 ? 8 : 16;
            var capacityBits = spec.DataCodewords * 8;
            if (4 + countBits + (byteCount * 8) <= capacityBits)
            {
                return spec;
            }
        }

        throw new ArgumentException($"Payload of {byteCount} UTF-8 bytes exceeds Version 10-M capacity (213 bytes).", nameof(byteCount));
    }

    private static byte[] BuildDataCodewords(byte[] payload, VersionSpec spec)
    {
        var bits = new List<bool>(spec.DataCodewords * 8);
        AppendBits(bits, 0b0100, 4);
        AppendBits(bits, payload.Length, spec.Version <= 9 ? 8 : 16);
        foreach (var b in payload)
        {
            AppendBits(bits, b, 8);
        }

        var totalDataBits = spec.DataCodewords * 8;
        var terminator = Math.Min(4, totalDataBits - bits.Count);
        AppendBits(bits, 0, terminator);
        // Byte mode length is always 4 (mod 8) bits, so the 4-bit terminator byte-aligns bits.

        var outBytes = new byte[spec.DataCodewords];
        for (var i = 0; i < bits.Count; i += 8)
        {
            byte val = 0;
            for (var j = 0; j < 8; j++)
            {
                if (bits[i + j])
                {
                    val |= (byte)(1 << (7 - j));
                }
            }

            outBytes[i / 8] = val;
        }

        var padIndex = bits.Count / 8;
        var toggle = true;
        while (padIndex < outBytes.Length)
        {
            outBytes[padIndex++] = toggle ? (byte)0xEC : (byte)0x11;
            toggle = !toggle;
        }

        return outBytes;
    }

    private static byte[] InterleaveWithEc(byte[] data, VersionSpec spec)
    {
        var totalBlocks = spec.G1Blocks + spec.G2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        var poly = ReedSolomonDivisor(spec.EcPerBlock);
        var offset = 0;
        var maxDataLen = Math.Max(spec.G1Data, spec.G2Data);

        for (var i = 0; i < totalBlocks; i++)
        {
            var len = i < spec.G1Blocks ? spec.G1Data : spec.G2Data;
            var block = new byte[len];
            Array.Copy(data, offset, block, 0, len);
            offset += len;
            dataBlocks[i] = block;
            ecBlocks[i] = ReedSolomonRemainder(block, poly);
        }

        var result = new byte[spec.DataCodewords + (totalBlocks * spec.EcPerBlock)];
        var k = 0;
        for (var i = 0; i < maxDataLen; i++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                {
                    result[k++] = dataBlocks[b][i];
                }
            }
        }

        for (var i = 0; i < spec.EcPerBlock; i++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                result[k++] = ecBlocks[b][i];
            }
        }

        return result;
    }

    private static byte[] ReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < result.Length; j++)
            {
                result[j] = GfMultiply(result[j], (byte)root);
                if (j + 1 < result.Length)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = GfMultiply((byte)root, 0x02);
        }

        return result;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ result[0]);
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < divisor.Length; i++)
            {
                result[i] ^= GfMultiply(divisor[i], factor);
            }
        }

        return result;
    }

    private static byte GfMultiply(byte x, byte y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static void PlaceFunctionPatterns(VersionSpec spec, int size, bool[] modules, bool[] isFunction)
    {
        void SetFn(int x, int y, bool dark)
        {
            var idx = (y * size) + x;
            modules[idx] = dark;
            isFunction[idx] = true;
        }

        void DrawFinder(int cx, int cy)
        {
            for (var dy = -4; dy <= 4; dy++)
            {
                for (var dx = -4; dx <= 4; dx++)
                {
                    var x = cx + dx;
                    var y = cy + dy;
                    if ((uint)x < (uint)size && (uint)y < (uint)size)
                    {
                        var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        SetFn(x, y, dist != 2 && dist != 4);
                    }
                }
            }
        }

        DrawFinder(3, 3);
        DrawFinder(size - 4, 3);
        DrawFinder(3, size - 4);

        for (var i = 0; i < size; i++)
        {
            SetFn(6, i, i % 2 == 0);
            SetFn(i, 6, i % 2 == 0);
        }

        var centers = spec.Alignments;
        for (var i = 0; i < centers.Length; i++)
        {
            for (var j = 0; j < centers.Length; j++)
            {
                var corner = (i == 0 && j == 0) || (i == 0 && j == centers.Length - 1) || (i == centers.Length - 1 && j == 0);
                if (corner)
                {
                    continue;
                }

                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        SetFn(centers[i] + dx, centers[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                    }
                }
            }
        }

        // Format info reservation (populated per mask later) and dark module.
        for (var i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                SetFn(8, i, false);
                SetFn(i, 8, false);
            }
        }

        for (var i = 0; i < 8; i++)
        {
            SetFn(size - 1 - i, 8, false);
            if (i < 7)
            {
                SetFn(8, size - 1 - i, false);
            }
        }

        SetFn(8, size - 8, true);

        if (spec.Version >= 7)
        {
            var rem = spec.Version;
            for (var i = 0; i < 12; i++)
            {
                rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            }

            var bits = (spec.Version << 12) | rem;
            for (var i = 0; i < 18; i++)
            {
                var dark = ((bits >> i) & 1) != 0;
                var a = size - 11 + (i % 3);
                var b = i / 3;
                SetFn(a, b, dark);
                SetFn(b, a, dark);
            }
        }
    }

    private static void PlaceDataBits(byte[] data, int size, bool[] modules, bool[] isFunction)
    {
        var bitIndex = 0;
        var totalBits = data.Length * 8;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (var vert = 0; vert < size; vert++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vert : vert;
                    var idx = (y * size) + x;
                    if (!isFunction[idx] && bitIndex < totalBits)
                    {
                        modules[idx] = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        bitIndex++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[] modules, bool[] isFunction, int size, int mask)
    {
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var idx = (y * size) + x;
                if (isFunction[idx])
                {
                    continue;
                }

                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => ((x * y) % 2) + ((x * y) % 3) == 0,
                    6 => (((x * y) % 2) + ((x * y) % 3)) % 2 == 0,
                    _ => (((x + y) % 2) + ((x * y) % 3)) % 2 == 0,
                };
                if (invert)
                {
                    modules[idx] = !modules[idx];
                }
            }
        }
    }

    private static void WriteFormatBits(bool[] modules, int size, int mask)
    {
        // Error correction level M = 0b00.
        var data = mask;
        var rem = data;
        for (var i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        }

        var bits = ((data << 10) | rem) ^ 0x5412;
        for (var i = 0; i <= 5; i++)
        {
            modules[(i * size) + 8] = ((bits >> i) & 1) != 0;
        }

        modules[(7 * size) + 8] = ((bits >> 6) & 1) != 0;
        modules[(8 * size) + 8] = ((bits >> 7) & 1) != 0;
        modules[(8 * size) + 7] = ((bits >> 8) & 1) != 0;
        for (var i = 9; i < 15; i++)
        {
            modules[(8 * size) + (14 - i)] = ((bits >> i) & 1) != 0;
        }

        for (var i = 0; i < 8; i++)
        {
            modules[(8 * size) + (size - 1 - i)] = ((bits >> i) & 1) != 0;
        }

        for (var i = 8; i < 15; i++)
        {
            modules[((size - 15 + i) * size) + 8] = ((bits >> i) & 1) != 0;
        }
    }

    private static int PenaltyScore(bool[] modules, int size)
    {
        var penalty = 0;
        // Rule 1: adjacent modules in row/column with same color.
        for (var y = 0; y < size; y++)
        {
            var runColor = modules[y * size];
            var runLen = 1;
            for (var x = 1; x < size; x++)
            {
                var c = modules[(y * size) + x];
                if (c == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLen > 5)
                    {
                        penalty++;
                    }
                }
                else
                {
                    runColor = c;
                    runLen = 1;
                }
            }
        }

        for (var x = 0; x < size; x++)
        {
            var runColor = modules[x];
            var runLen = 1;
            for (var y = 1; y < size; y++)
            {
                var c = modules[(y * size) + x];
                if (c == runColor)
                {
                    runLen++;
                    if (runLen == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLen > 5)
                    {
                        penalty++;
                    }
                }
                else
                {
                    runColor = c;
                    runLen = 1;
                }
            }
        }

        // Rule 2: 2x2 blocks of same color.
        var darkCount = 0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var c = modules[(y * size) + x];
                if (c)
                {
                    darkCount++;
                }

                if (x + 1 < size && y + 1 < size
                    && c == modules[(y * size) + x + 1]
                    && c == modules[((y + 1) * size) + x]
                    && c == modules[((y + 1) * size) + x + 1])
                {
                    penalty += 3;
                }
            }
        }

        // Rule 4: balance of dark vs light modules.
        var total = size * size;
        var percentDeviation = Math.Abs((darkCount * 20) - (total * 10)) / total;
        penalty += percentDeviation * 10;
        return penalty;
    }

    private static void AppendBits(List<bool> bits, int value, int count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }
}
