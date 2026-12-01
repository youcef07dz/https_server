using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

// Small QR encoder: byte mode, error correction L, versions 1-5, one RS block, mask 0.
// shortcut: fixed mask 0 and a 106-byte limit keep this short; both are valid for a URL.
static class Qr
{
    static readonly int[] DataWords = { 0, 19, 34, 55, 80, 108 };
    static readonly int[] EccWords = { 0, 7, 10, 15, 20, 26 };
    static readonly int[][] AlignPos =
    {
        null,
        null,
        new[] { 6, 18 },
        new[] { 6, 22 },
        new[] { 6, 26 },
        new[] { 6, 30 }
    };

    public static Bitmap Render(string text, int maxPixels)
    {
        if (string.IsNullOrEmpty(text)) throw new ArgumentException("Nothing to encode.");
        if (maxPixels <= 0) maxPixels = 264;
        if (maxPixels > 2048) maxPixels = 2048;
        bool[,] modules = Encode(text);
        int n = modules.GetLength(0);
        const int quiet = 4;
        int scale = Math.Max(1, maxPixels / (n + quiet * 2));
        int side = (n + quiet * 2) * scale;
        Bitmap bmp = new Bitmap(side, side);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            using (SolidBrush brush = new SolidBrush(Color.Black))
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        if (modules[y, x])
                            g.FillRectangle(brush, (x + quiet) * scale, (y + quiet) * scale, scale, scale);
            }
        }
        return bmp;
    }

    public static bool[,] Encode(string text)
    {
        if (string.IsNullOrEmpty(text)) throw new ArgumentException("Nothing to encode.");
        byte[] payload = Encoding.UTF8.GetBytes(text);
        int version = 0;
        for (int v = 1; v <= 5; v++)
            if (payload.Length <= DataWords[v] - 2) { version = v; break; }
        if (version == 0)
            throw new ArgumentException("Text too long for QR (" + payload.Length + " bytes, max " + (DataWords[5] - 2) + ")");

        List<bool> bits = new List<bool>();
        Add(bits, 4, 4);                       // byte mode
        Add(bits, payload.Length, 8);          // character count, 8 bits for versions 1-9
        foreach (byte b in payload) Add(bits, b, 8);
        Add(bits, 0, Math.Min(4, DataWords[version] * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);

        byte[] data = new byte[DataWords[version]];
        for (int i = 0; i < bits.Count / 8; i++)
        {
            int value = 0;
            for (int j = 0; j < 8; j++)
                if (bits[i * 8 + j]) value |= 1 << (7 - j);
            data[i] = (byte)value;
        }
        for (int i = bits.Count / 8, pad = 0xEC; i < data.Length; i++, pad ^= 0xEC ^ 0x11)
            data[i] = (byte)pad;

        byte[] ecc = ReedSolomon(data, EccWords[version]);
        byte[] codewords = new byte[data.Length + ecc.Length];
        Array.Copy(data, codewords, data.Length);
        Array.Copy(ecc, 0, codewords, data.Length, ecc.Length);

        int size = version * 4 + 17;
        bool[,] mod = new bool[size, size];
        bool[,] fn = new bool[size, size];

        for (int i = 0; i < size; i++)
        {
            SetFn(mod, fn, 6, i, i % 2 == 0);
            SetFn(mod, fn, i, 6, i % 2 == 0);
        }
        DrawFinder(mod, fn, 3, 3, size);
        DrawFinder(mod, fn, size - 4, 3, size);
        DrawFinder(mod, fn, 3, size - 4, size);

        if (version >= 2)
        {
            int[] pos = AlignPos[version];
            for (int i = 0; i < pos.Length; i++)
                for (int j = 0; j < pos.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == pos.Length - 1) || (i == pos.Length - 1 && j == 0))
                        continue;
                    DrawAlign(mod, fn, pos[i], pos[j]);
                }
        }

        int format = (1 << 3) | 0;             // EC level L (01), mask 0
        int rem = format;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int fmtBits = ((format << 10) | rem) ^ 0x5412;
        for (int i = 0; i <= 5; i++) SetFn(mod, fn, 8, i, Bit(fmtBits, i));
        SetFn(mod, fn, 8, 7, Bit(fmtBits, 6));
        SetFn(mod, fn, 8, 8, Bit(fmtBits, 7));
        SetFn(mod, fn, 7, 8, Bit(fmtBits, 8));
        for (int i = 9; i < 15; i++) SetFn(mod, fn, 14 - i, 8, Bit(fmtBits, i));
        for (int i = 0; i < 8; i++) SetFn(mod, fn, size - 1 - i, 8, Bit(fmtBits, i));
        for (int i = 8; i < 15; i++) SetFn(mod, fn, 8, size - 15 + i, Bit(fmtBits, i));
        SetFn(mod, fn, 8, size - 8, true);     // always dark

        int totalBits = codewords.Length * 8;
        int index = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (fn[y, x]) continue;
                    bool dark = false;
                    if (index < totalBits)
                    {
                        dark = ((codewords[index >> 3] >> (7 - (index & 7))) & 1) != 0;
                        index++;
                    }
                    if ((x + y) % 2 == 0) dark = !dark;    // mask 0
                    mod[y, x] = dark;
                }
            }
        }
        return mod;
    }

    static void Add(List<bool> bits, int value, int length)
    {
        for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
    }

    static bool Bit(int value, int index)
    {
        return ((value >> index) & 1) != 0;
    }

    static void SetFn(bool[,] mod, bool[,] fn, int x, int y, bool dark)
    {
        mod[y, x] = dark;
        fn[y, x] = true;
    }

    static void DrawFinder(bool[,] mod, bool[,] fn, int cx, int cy, int size)
    {
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx;
                int y = cy + dy;
                if (x < 0 || x >= size || y < 0 || y >= size) continue;
                int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFn(mod, fn, x, y, d != 2 && d != 4);
            }
    }

    static void DrawAlign(bool[,] mod, bool[,] fn, int cx, int cy)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                SetFn(mod, fn, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    static byte[] ReedSolomon(byte[] data, int degree)
    {
        byte[] divisor = new byte[degree];
        divisor[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                divisor[j] = GfMul(divisor[j], root);
                if (j + 1 < degree) divisor[j] ^= divisor[j + 1];
            }
            root = GfMul(root, 0x02);
        }

        byte[] rem = new byte[degree];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, degree - 1);
            rem[degree - 1] = 0;
            for (int i = 0; i < degree; i++) rem[i] ^= GfMul(divisor[i], factor);
        }
        return rem;
    }

    static byte GfMul(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }
}
