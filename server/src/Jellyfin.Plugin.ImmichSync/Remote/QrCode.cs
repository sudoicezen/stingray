using System;
using System.Collections.Generic;
using System.Text;

namespace Jellyfin.Plugin.ImmichSync.Remote;

/// <summary>
/// A small QR code encoder (byte mode, error correction level M, versions 1 to 10: up to 213 bytes), so the TV can
/// draw the phone remote's address as a QR code without another library. Follows ISO/IEC 18004 as laid out in
/// Project Nayuki's reference implementation (MIT licence).
/// </summary>
public static class QrCode
{
    // Level M, versions 1-10 (index 0 unused)
    private static readonly int[] EccPerBlock = [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] Blocks = [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];
    private const int FormatBitsM = 0;

    /// <summary>The modules, [row, column]; true is dark. Mask chosen by the standard's penalty rules unless one is given.</summary>
    public static bool[,] Encode(string text, int forceMask = -1)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var version = 1;
        for (; version <= 10; version++)
        {
            var countBits = version <= 9 ? 8 : 16;
            if (4 + countBits + data.Length * 8 <= DataCodewords(version) * 8)
            {
                break;
            }
        }

        if (version > 10)
        {
            throw new ArgumentException("Too long for a QR code here (213 bytes at most).", nameof(text));
        }

        // Mode, length, data, terminator, padding
        var bits = new List<bool>();
        Append(bits, 0b0100, 4);
        Append(bits, data.Length, version <= 9 ? 8 : 16);
        foreach (var b in data)
        {
            Append(bits, b, 8);
        }

        var capacity = DataCodewords(version) * 8;
        Append(bits, 0, Math.Min(4, capacity - bits.Count));
        Append(bits, 0, (8 - bits.Count % 8) % 8);
        for (var pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11)
        {
            Append(bits, pad, 8);
        }

        var codewords = new byte[bits.Count / 8];
        for (var i = 0; i < bits.Count; i++)
        {
            if (bits[i])
            {
                codewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            }
        }

        var qr = new Matrix(version);
        qr.DrawFunctionPatterns();
        qr.DrawCodewords(AddEccAndInterleave(version, codewords));

        var mask = forceMask;
        if (mask < 0)
        {
            var best = int.MaxValue;
            for (var m = 0; m < 8; m++)
            {
                qr.ApplyMask(m);
                qr.DrawFormatBits(m);
                var penalty = qr.Penalty();
                if (penalty < best)
                {
                    best = penalty;
                    mask = m;
                }

                qr.ApplyMask(m);
            }
        }

        qr.ApplyMask(mask);
        qr.DrawFormatBits(mask);
        return qr.Modules;
    }

    /// <summary>Rows as "0"/"1" strings, for the TV to draw.</summary>
    public static string[] Rows(bool[,] modules)
    {
        var size = modules.GetLength(0);
        var rows = new string[size];
        for (var y = 0; y < size; y++)
        {
            var sb = new StringBuilder(size);
            for (var x = 0; x < size; x++)
            {
                sb.Append(modules[y, x] ? '1' : '0');
            }

            rows[y] = sb.ToString();
        }

        return rows;
    }

    private static void Append(List<bool> bits, int value, int count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static int RawDataModules(int version)
    {
        var result = ((16 * version) + 128) * version + 64;
        if (version >= 2)
        {
            var numAlign = (version / 7) + 2;
            result -= ((25 * numAlign) - 10) * numAlign - 55;
            if (version >= 7)
            {
                result -= 36;
            }
        }

        return result;
    }

    private static int DataCodewords(int version) => (RawDataModules(version) / 8) - (EccPerBlock[version] * Blocks[version]);

    private static byte[] AddEccAndInterleave(int version, byte[] data)
    {
        var numBlocks = Blocks[version];
        var eccLen = EccPerBlock[version];
        var raw = RawDataModules(version) / 8;
        var numShort = numBlocks - (raw % numBlocks);
        var shortLen = raw / numBlocks;
        var divisor = Divisor(eccLen);
        var blocks = new List<byte[]>();
        for (int i = 0, k = 0; i < numBlocks; i++)
        {
            var datLen = shortLen - eccLen + (i < numShort ? 0 : 1);
            var dat = data.AsSpan(k, datLen).ToArray();
            k += datLen;
            var ecc = Remainder(dat, divisor);
            var block = new byte[shortLen + 1];
            dat.CopyTo(block, 0);
            // Short blocks get a placeholder byte so every block is the same length; it is skipped below
            ecc.CopyTo(block, shortLen + 1 - eccLen);
            blocks.Add(block);
        }

        var result = new List<byte>(raw);
        for (var i = 0; i < shortLen + 1; i++)
        {
            for (var j = 0; j < blocks.Count; j++)
            {
                if (i != shortLen - eccLen || j >= numShort)
                {
                    result.Add(blocks[j][i]);
                }
            }
        }

        return [.. result];
    }

    private static byte[] Divisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = Multiply(root, 0x02);
        }

        return result;
    }

    private static byte[] Remainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++)
            {
                result[i] ^= Multiply(divisor[i], factor);
            }
        }

        return result;
    }

    private static byte Multiply(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private sealed class Matrix(int version)
    {
        private readonly int _size = (version * 4) + 17;
        private readonly bool[,] _function = new bool[(version * 4) + 17, (version * 4) + 17];

        public bool[,] Modules { get; } = new bool[(version * 4) + 17, (version * 4) + 17];

        public void DrawFunctionPatterns()
        {
            for (var i = 0; i < _size; i++)
            {
                Set(6, i, i % 2 == 0);
                Set(i, 6, i % 2 == 0);
            }

            Finder(3, 3);
            Finder(_size - 4, 3);
            Finder(3, _size - 4);

            var align = AlignmentPositions();
            var n = align.Count;
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    if (!((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)))
                    {
                        Alignment(align[i], align[j]);
                    }
                }
            }

            DrawFormatBits(0);
            if (version >= 7)
            {
                var rem = version;
                for (var i = 0; i < 12; i++)
                {
                    rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                }

                var bits = (version << 12) | rem;
                for (var i = 0; i < 18; i++)
                {
                    var bit = ((bits >> i) & 1) != 0;
                    var a = _size - 11 + (i % 3);
                    var b = i / 3;
                    Set(a, b, bit);
                    Set(b, a, bit);
                }
            }
        }

        public void DrawFormatBits(int mask)
        {
            var data = (FormatBitsM << 3) | mask;
            var rem = data;
            for (var i = 0; i < 10; i++)
            {
                rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            }

            var bits = ((data << 10) | rem) ^ 0x5412;
            bool Bit(int i) => ((bits >> i) & 1) != 0;
            for (var i = 0; i <= 5; i++)
            {
                Set(8, i, Bit(i));
            }

            Set(8, 7, Bit(6));
            Set(8, 8, Bit(7));
            Set(7, 8, Bit(8));
            for (var i = 9; i < 15; i++)
            {
                Set(14 - i, 8, Bit(i));
            }

            for (var i = 0; i < 8; i++)
            {
                Set(_size - 1 - i, 8, Bit(i));
            }

            for (var i = 8; i < 15; i++)
            {
                Set(8, _size - 15 + i, Bit(i));
            }

            Set(8, _size - 8, true);
        }

        public void DrawCodewords(byte[] data)
        {
            var i = 0;
            for (var right = _size - 1; right >= 1; right -= 2)
            {
                if (right == 6)
                {
                    right = 5;
                }

                for (var vert = 0; vert < _size; vert++)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        var x = right - j;
                        var upward = ((right + 1) & 2) == 0;
                        var y = upward ? _size - 1 - vert : vert;
                        if (!_function[y, x] && i < data.Length * 8)
                        {
                            Modules[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
                }
            }
        }

        public void ApplyMask(int mask)
        {
            for (var y = 0; y < _size; y++)
            {
                for (var x = 0; x < _size; x++)
                {
                    var invert = mask switch
                    {
                        0 => (x + y) % 2 == 0,
                        1 => y % 2 == 0,
                        2 => x % 3 == 0,
                        3 => (x + y) % 3 == 0,
                        4 => ((x / 3) + (y / 2)) % 2 == 0,
                        5 => (x * y % 2) + (x * y % 3) == 0,
                        6 => ((x * y % 2) + (x * y % 3)) % 2 == 0,
                        _ => (((x + y) % 2) + (x * y % 3)) % 2 == 0
                    };
                    if (!_function[y, x] && invert)
                    {
                        Modules[y, x] = !Modules[y, x];
                    }
                }
            }
        }

        public int Penalty()
        {
            var result = 0;
            for (var pass = 0; pass < 2; pass++)
            {
                for (var a = 0; a < _size; a++)
                {
                    var runColor = false;
                    var run = 0;
                    var history = new int[7];
                    for (var b = 0; b < _size; b++)
                    {
                        var module = pass == 0 ? Modules[a, b] : Modules[b, a];
                        if (module == runColor)
                        {
                            run++;
                            if (run == 5)
                            {
                                result += 3;
                            }
                            else if (run > 5)
                            {
                                result++;
                            }
                        }
                        else
                        {
                            AddHistory(run, history);
                            if (!runColor)
                            {
                                result += CountPatterns(history) * 40;
                            }

                            runColor = module;
                            run = 1;
                        }
                    }

                    if (runColor)
                    {
                        AddHistory(run, history);
                        run = 0;
                    }

                    run += _size;
                    AddHistory(run, history);
                    result += CountPatterns(history) * 40;
                }
            }

            for (var y = 0; y < _size - 1; y++)
            {
                for (var x = 0; x < _size - 1; x++)
                {
                    var c = Modules[y, x];
                    if (c == Modules[y, x + 1] && c == Modules[y + 1, x] && c == Modules[y + 1, x + 1])
                    {
                        result += 3;
                    }
                }
            }

            var dark = 0;
            foreach (var m in Modules)
            {
                if (m)
                {
                    dark++;
                }
            }

            var total = _size * _size;
            var k = ((Math.Abs((dark * 20) - (total * 10)) + total - 1) / total) - 1;
            return result + (k * 10);
        }

        private void AddHistory(int run, int[] history)
        {
            if (history[0] == 0)
            {
                run += _size;
            }

            Array.Copy(history, 0, history, 1, history.Length - 1);
            history[0] = run;
        }

        private static int CountPatterns(int[] h)
        {
            var n = h[1];
            var core = n > 0 && h[2] == n && h[3] == n * 3 && h[4] == n && h[5] == n;
            return (core && h[0] >= n * 4 && h[6] >= n ? 1 : 0) + (core && h[6] >= n * 4 && h[0] >= n ? 1 : 0);
        }

        private List<int> AlignmentPositions()
        {
            if (version == 1)
            {
                return [];
            }

            var numAlign = (version / 7) + 2;
            var step = ((version * 8) + (numAlign * 3) + 5) / ((numAlign * 4) - 4) * 2;
            var result = new List<int> { 6 };
            for (var pos = _size - 7; result.Count < numAlign; pos -= step)
            {
                result.Insert(1, pos);
            }

            return result;
        }

        private void Finder(int x, int y)
        {
            for (var dy = -4; dy <= 4; dy++)
            {
                for (var dx = -4; dx <= 4; dx++)
                {
                    var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int xx = x + dx, yy = y + dy;
                    if (xx >= 0 && xx < _size && yy >= 0 && yy < _size)
                    {
                        Set(xx, yy, dist != 2 && dist != 4);
                    }
                }
            }
        }

        private void Alignment(int x, int y)
        {
            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    Set(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
            }
        }

        // x is the column, y the row
        private void Set(int x, int y, bool dark)
        {
            Modules[y, x] = dark;
            _function[y, x] = true;
        }
    }
}
