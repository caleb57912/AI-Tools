using System;
using System.Collections.Generic;

// Decoders for compressed DICOM images. Each returns one array of samples per color channel.
class Planes { public int Width, Height, Precision; public int[][] Data; public bool ColorIsYbr, ColorIsRgb, Signed; }

static class Rle
{
    // DICOM RLE (PS3.5 Annex G): one compressed run per byte of each sample
    public static byte[] Decode(byte[] src, int pixels, int samples, int bytesPer)
    {
        if (src.Length < 64) throw new DicomException("The compressed image is cut short.");
        int segments = BitConverter.ToInt32(src, 0);
        if (segments != samples * bytesPer) throw new DicomException("The compressed image is damaged.");
        var output = new byte[pixels * samples * bytesPer];   // color-by-plane, little endian
        for (int s = 0; s < segments; s++)
        {
            uint start = BitConverter.ToUInt32(src, 4 + s * 4), stop = s + 1 < segments ? BitConverter.ToUInt32(src, 8 + s * 4) : (uint)src.Length;
            if (start < 64 || start > src.Length || stop > src.Length || stop < start) throw new DicomException("The compressed image is damaged.");
            int sample = s / bytesPer, shift = bytesPer - 1 - s % bytesPer, at = (int)start, n = 0;
            int to = sample * pixels * bytesPer + shift;
            while (n < pixels && at < stop)
            {
                int c = (sbyte)src[at++];
                if (c >= 0) for (int i = 0; i <= c && n < pixels && at < stop; i++, n++) output[to + n * bytesPer] = src[at++];
                else if (c != -128 && at < stop) { byte v = src[at++]; for (int i = 0; i <= -c && n < pixels; i++, n++) output[to + n * bytesPer] = v; }
            }
            if (n < pixels) throw new DicomException("The compressed image is cut short.");
        }
        return output;
    }
}

// JPEG (ITU T.81): baseline and extended (8 and 12 bit), and lossless with all 7 predictors
class Jpeg
{
    class Huffman
    {
        readonly int[] minCode = new int[17], maxCode = new int[18], first = new int[17];
        readonly byte[] values; readonly ushort[] quick = new ushort[512];
        public Huffman(byte[] counts, byte[] values)
        {
            this.values = values;
            int code = 0, k = 0;
            for (int len = 1; len <= 16; len++)
            {
                first[len] = k; minCode[len] = code;
                for (int i = 0; i < counts[len - 1]; i++, code++, k++)
                    if (len <= 9) for (int f = 0; f < 1 << (9 - len); f++) { int slot = (code << (9 - len)) | f; if (slot < 512) quick[slot] = (ushort)(len << 8 | values[k]); }
                maxCode[len] = counts[len - 1] > 0 ? code - 1 : -1;
                code <<= 1;
            }
        }
        public int Read(Jpeg j)
        {
            j.Need(16);
            int look = quick[(int)(j.bits >> (j.have - 9)) & 511];
            if (look != 0) { j.have -= look >> 8; return look & 255; }
            for (int len = 1; len <= 16; len++)
            {
                int code = (int)(j.bits >> (j.have - len)) & ((1 << len) - 1);
                if (maxCode[len] >= 0 && code <= maxCode[len] && code >= minCode[len]) { j.have -= len; return values[first[len] + code - minCode[len]]; }
            }
            throw Bad();
        }
    }

    class Component { public int Id, H, V, Quant, Dc, Ac, Pred, Stride, Lines; public int[] Samples; }

    static DicomException Bad() { return new DicomException("The compressed image is damaged."); }

    readonly byte[] d; int at;
    long bits; int have; bool marker; int overrun;
    readonly Huffman[] dcTables = new Huffman[4], acTables = new Huffman[4];
    readonly int[][] quant = new int[4][];
    Component[] parts; int width, height, precision, restart, adobe = -1; bool lossless, jfif;

    readonly int wantWidth, wantHeight;
    Jpeg(byte[] data, int w, int h) { d = data; wantWidth = w; wantHeight = h; }

    public static Planes Decode(byte[] data, int width, int height) { return new Jpeg(data, width, height).Run(); }

    int Word(int i) { if (i + 2 > d.Length) throw Bad(); return d[i] << 8 | d[i + 1]; }

    Planes Run()
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) throw Bad();
        at = 2;
        bool scanned = false;
        while (at + 4 <= d.Length)
        {
            if (d[at] != 0xFF) { at++; continue; }
            int m = d[at + 1];
            if (m == 0xFF) { at++; continue; }
            at += 2;
            if (m == 0xD9) break;
            if (m == 0 || m == 1 || (m >= 0xD0 && m <= 0xD8)) continue;
            int size = Word(at), start = at + 2, stop = at + size;
            if (size < 2 || stop > d.Length) throw Bad();
            if (m == 0xC4) ReadHuffman(start, stop);
            else if (m == 0xDB) ReadQuant(start, stop);
            else if (m == 0xDD) restart = Word(start);
            else if (m == 0xE0) jfif = size >= 7 && d[start] == 'J' && d[start + 1] == 'F';
            else if (m == 0xEE && size >= 14 && d[start] == 'A' && d[start + 1] == 'd') adobe = d[start + 11];
            else if (m == 0xC0 || m == 0xC1 || m == 0xC3) ReadFrame(start, stop, m == 0xC3);
            else if (m > 0xC3 && m <= 0xCF || m == 0xC2) throw new DicomException("This type of JPEG compression is not supported.");
            at = stop;
            if (m == 0xDA) { Scan(start, stop); scanned = true; }
        }
        if (!scanned) throw Bad();
        return Finish();
    }

    void ReadHuffman(int i, int stop)
    {
        while (i + 17 <= stop)
        {
            int id = d[i] & 15, kind = d[i] >> 4, total = 0;
            var counts = new byte[16];
            for (int n = 0; n < 16; n++) { counts[n] = d[i + 1 + n]; total += counts[n]; }
            i += 17;
            if (id > 3 || kind > 1 || total > 256 || i + total > stop) throw Bad();
            var values = new byte[total];
            Buffer.BlockCopy(d, i, values, 0, total);
            i += total;
            (kind == 0 ? dcTables : acTables)[id] = new Huffman(counts, values);
        }
    }

    static readonly int[] Zig = { 0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63 };

    void ReadQuant(int i, int stop)
    {
        while (i < stop)
        {
            int id = d[i] & 15, wide = d[i] >> 4; i++;
            if (id > 3 || wide > 1 || i + 64 * (wide + 1) > stop) throw Bad();
            var q = new int[64];
            for (int n = 0; n < 64; n++) { q[Zig[n]] = wide == 1 ? Word(i) : d[i]; i += wide + 1; }
            quant[id] = q;
        }
    }

    void ReadFrame(int i, int stop, bool isLossless)
    {
        if (parts != null || stop - i < 6) throw Bad();
        lossless = isLossless;
        precision = d[i]; height = Word(i + 1); width = Word(i + 3);
        int n = d[i + 5];
        if (width != wantWidth || height != wantHeight || (n != 1 && n != 3) || stop - i < 6 + n * 3) throw Bad();   // sizes must match the DICOM header
        if (precision < 2 || precision > 16 || (!lossless && precision != 8 && precision != 12)) throw Bad();
        parts = new Component[n];
        int maxH = 1, maxV = 1;
        for (int c = 0; c < n; c++)
        {
            var p = parts[c] = new Component { Id = d[i + 6 + c * 3], H = d[i + 7 + c * 3] >> 4, V = d[i + 7 + c * 3] & 15, Quant = d[i + 8 + c * 3] };
            if (p.H < 1 || p.H > 4 || p.V < 1 || p.V > 4 || p.Quant > 3) throw Bad();
            maxH = Math.Max(maxH, p.H); maxV = Math.Max(maxV, p.V);
        }
        foreach (var p in parts)
        {
            if (lossless) { if (p.H != maxH || p.V != maxV) throw new DicomException("This type of JPEG compression is not supported."); p.Stride = width; p.Lines = height; }
            else { p.Stride = (width + 8 * maxH - 1) / (8 * maxH) * p.H * 8; p.Lines = (height + 8 * maxV - 1) / (8 * maxV) * p.V * 8; }
            p.Samples = new int[p.Stride * p.Lines];
        }
    }

    // ---- Bit reader ----

    void Need(int n)
    {
        while (have < n)
        {
            int b = 0;
            if (!marker)
            {
                if (at >= d.Length) marker = true;
                else
                {
                    b = d[at++];
                    if (b == 0xFF)
                    {
                        int next = at < d.Length ? d[at] : 0xD9;
                        if (next == 0) at++;
                        else { marker = true; at--; b = 0; }
                    }
                }
            }
            if (marker && ++overrun > 64) throw new DicomException("The compressed image is cut short.");
            bits = bits << 8 | (uint)b; have += 8;
        }
    }

    int Take(int n)
    {
        if (n == 0) return 0;
        Need(n);
        have -= n;
        return (int)(bits >> have) & ((1 << n) - 1);
    }

    static int Extend(int v, int n) { return n > 0 && v < 1 << (n - 1) ? v - (1 << n) + 1 : v; }

    void Restart()
    {
        have = 0; bits = 0; marker = false; overrun = 0;
        while (at + 1 < d.Length && !(d[at] == 0xFF && d[at + 1] >= 0xD0 && d[at + 1] <= 0xD7)) { if (d[at] == 0xFF && d[at + 1] != 0 && d[at + 1] != 0xFF) throw Bad(); at++; }
        at += 2;
        foreach (var p in parts) p.Pred = 0;
    }

    void Scan(int i, int stop)
    {
        if (parts == null || stop <= i) throw Bad();
        int n = d[i];
        if (n < 1 || n > parts.Length || stop - i < 4 + n * 2) throw Bad();
        var scan = new Component[n];
        for (int c = 0; c < n; c++)
        {
            scan[c] = Array.Find(parts, p => p.Id == d[i + 1 + c * 2]);
            if (scan[c] == null) throw Bad();
            scan[c].Dc = d[i + 2 + c * 2] >> 4; scan[c].Ac = d[i + 2 + c * 2] & 15; scan[c].Pred = 0;
            if (scan[c].Dc > 3 || scan[c].Ac > 3 || dcTables[scan[c].Dc] == null || (!lossless && (acTables[scan[c].Ac] == null || quant[scan[c].Quant] == null))) throw Bad();
        }
        int predictor = d[i + 1 + n * 2], shift = d[i + 3 + n * 2] & 15;
        have = 0; bits = 0; marker = false; overrun = 0;
        if (lossless) ScanLossless(scan, predictor, shift); else ScanBlocks(scan);
    }

    void ScanLossless(Component[] scan, int predictor, int shift)
    {
        if (predictor < 1 || predictor > 7 || shift >= precision) throw Bad();
        int start = 1 << (precision - shift - 1), since = 0;
        int firstLine = 0;   // the line where prediction last started over
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (restart > 0 && since == restart) { Restart(); since = 0; firstLine = y; if (x != 0) throw new DicomException("This type of JPEG compression is not supported."); }
                since++;
                foreach (var p in scan)
                {
                    int len = dcTables[p.Dc].Read(this);
                    if (len > 16) throw Bad();
                    int diff = len == 16 ? 32768 : Extend(Take(len), len);
                    var s = p.Samples; int o = y * width + x, guess;
                    if (y == firstLine) guess = x == 0 ? start : s[o - 1];
                    else if (x == 0) guess = s[o - width];
                    else
                    {
                        int a = s[o - 1], b = s[o - width], c = s[o - width - 1];
                        guess = predictor == 1 ? a : predictor == 2 ? b : predictor == 3 ? c : predictor == 4 ? a + b - c : predictor == 5 ? a + ((b - c) >> 1) : predictor == 6 ? b + ((a - c) >> 1) : (a + b) >> 1;
                    }
                    s[o] = (guess + diff) & 0xFFFF;
                }
            }
        if (shift > 0) foreach (var p in scan) for (int o = 0; o < p.Samples.Length; o++) p.Samples[o] = (p.Samples[o] << shift) & 0xFFFF;
    }

    void ScanBlocks(Component[] scan)
    {
        int maxH = 1, maxV = 1;
        foreach (var p in parts) { maxH = Math.Max(maxH, p.H); maxV = Math.Max(maxV, p.V); }
        bool single = scan.Length == 1;
        int across, down;
        if (single)
        {
            var p = scan[0];
            across = ((width * p.H + maxH - 1) / maxH + 7) / 8; down = ((height * p.V + maxV - 1) / maxV + 7) / 8;
        }
        else { across = (width + 8 * maxH - 1) / (8 * maxH); down = (height + 8 * maxV - 1) / (8 * maxV); }
        var block = new double[64];
        int since = 0;
        for (int my = 0; my < down; my++)
            for (int mx = 0; mx < across; mx++)
            {
                if (restart > 0 && since == restart) { Restart(); since = 0; }
                since++;
                foreach (var p in scan)
                    for (int v = 0; v < (single ? 1 : p.V); v++)
                        for (int h = 0; h < (single ? 1 : p.H); h++)
                            Block(p, block, (single ? mx : mx * p.H + h) * 8, (single ? my : my * p.V + v) * 8);
            }
    }

    static readonly double[] Cos = MakeCos();
    static double[] MakeCos()
    {
        var c = new double[64];
        for (int x = 0; x < 8; x++) for (int u = 0; u < 8; u++) c[x * 8 + u] = Math.Cos((2 * x + 1) * u * Math.PI / 16) * (u == 0 ? Math.Sqrt(0.125) : 0.5);
        return c;
    }

    void Block(Component p, double[] f, int px, int py)
    {
        Array.Clear(f, 0, 64);
        var q = quant[p.Quant];
        int len = dcTables[p.Dc].Read(this);
        if (len > 15) throw Bad();
        p.Pred += Extend(Take(len), len);
        f[0] = p.Pred * (double)q[0];
        for (int k = 1; k < 64; k++)
        {
            int rs = acTables[p.Ac].Read(this), run = rs >> 4, size = rs & 15;
            if (size == 0) { if (run == 15) { k += 15; continue; } break; }
            k += run;
            if (k > 63) throw Bad();
            f[Zig[k]] = Extend(Take(size), size) * (double)q[Zig[k]];
        }
        var t = new double[64];
        for (int v = 0; v < 8; v++)
            for (int x = 0; x < 8; x++) { double sum = 0; for (int u = 0; u < 8; u++) sum += f[v * 8 + u] * Cos[x * 8 + u]; t[v * 8 + x] = sum; }
        int half = 1 << (precision - 1), top = (1 << precision) - 1;
        for (int x = 0; x < 8; x++)
            for (int y = 0; y < 8; y++)
            {
                double sum = 0; for (int v = 0; v < 8; v++) sum += t[v * 8 + x] * Cos[y * 8 + v];
                int value = (int)Math.Floor(sum + half + 0.5);
                p.Samples[(py + y) * p.Stride + px + x] = value < 0 ? 0 : value > top ? top : value;
            }
    }

    Planes Finish()
    {
        var result = new Planes { Width = width, Height = height, Precision = precision, Data = new int[parts.Length][] };
        int maxH = 1, maxV = 1;
        foreach (var p in parts) { maxH = Math.Max(maxH, p.H); maxV = Math.Max(maxV, p.V); }
        for (int c = 0; c < parts.Length; c++)
        {
            var p = parts[c];
            if (p.Stride == width && p.Lines == height && p.H == maxH && p.V == maxV) { result.Data[c] = p.Samples; continue; }
            var full = new int[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) full[y * width + x] = p.Samples[y * p.V / maxV * p.Stride + x * p.H / maxH];
            result.Data[c] = full;
        }
        if (parts.Length == 3)
        {
            result.ColorIsRgb = adobe == 0 || (parts[0].Id == 'R' && parts[1].Id == 'G' && parts[2].Id == 'B');
            result.ColorIsYbr = !result.ColorIsRgb && (adobe == 1 || jfif || maxH > 1 || maxV > 1);
        }
        return result;
    }
}

// JPEG-LS (ITU T.87), lossless and near-lossless
class JpegLs
{
    static DicomException Bad() { return new DicomException("The compressed image is damaged."); }
    static readonly int[] J = { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

    readonly byte[] d; int at, bitBuffer, bitCount; bool lastFF; int overrun;
    int width, height, precision, near, max, reset = 64, t1, t2, t3, range, qbpp, limit, lineInterleave;

    // Adaptive state, one set per scan
    int[] A, B, C, N; int[] RA, RN, RNn; int[] runIndex;

    readonly int wantWidth, wantHeight;
    JpegLs(byte[] data, int w, int h) { d = data; wantWidth = w; wantHeight = h; }
    public static Planes Decode(byte[] data, int width, int height) { return new JpegLs(data, width, height).Run(); }
    int Word(int i) { if (i + 2 > d.Length) throw Bad(); return d[i] << 8 | d[i + 1]; }

    Planes Run()
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) throw Bad();
        int i = 2, done = 0; int[] ids = null; int[][] planes = null; int presetMax = 0, p1 = 0, p2 = 0, p3 = 0;
        while (i + 4 <= d.Length)
        {
            if (d[i] != 0xFF) { i++; continue; }
            int m = d[i + 1]; i += 2;
            if (m == 0xFF) { i--; continue; }
            if (m == 0xD9) break;
            if (m < 0xC0 || (m >= 0xD0 && m <= 0xD8)) continue;
            int size = Word(i), s = i + 2, stop = i + size;
            if (size < 2 || stop > d.Length) throw Bad();
            if (m == 0xF7)
            {
                if (size < 8 || planes != null) throw Bad();
                precision = d[s]; height = Word(s + 1); width = Word(s + 3); int n = d[s + 5];
                if (precision < 2 || precision > 16 || width != wantWidth || height != wantHeight || (n != 1 && n != 3) || size < 8 + n * 3) throw Bad();
                ids = new int[n]; planes = new int[n][];
                for (int c = 0; c < n; c++) { ids[c] = d[s + 6 + c * 3]; if (d[s + 7 + c * 3] != 0x11) throw new DicomException("This type of JPEG-LS compression is not supported."); planes[c] = new int[width * height]; }
            }
            else if (m == 0xF8)
            {
                if (d[s] != 1) throw new DicomException("This type of JPEG-LS compression is not supported.");
                if (size < 13) throw Bad();
                presetMax = Word(s + 1); p1 = Word(s + 3); p2 = Word(s + 5); p3 = Word(s + 7); reset = Word(s + 9); if (reset == 0) reset = 64;
            }
            else if (m == 0xDD && Word(s) != 0) throw new DicomException("This type of JPEG-LS compression is not supported.");
            else if (m == 0xDA)
            {
                if (planes == null) throw Bad();
                int n = d[s];
                if (n < 1 || n > planes.Length || size < 6 + n * 2) throw Bad();
                var scan = new int[n][];
                for (int c = 0; c < n; c++) { int k = Array.IndexOf(ids, (int)d[s + 1 + c * 2]); if (k < 0) throw Bad(); scan[c] = planes[k]; done++; }
                near = d[s + 1 + n * 2]; lineInterleave = d[s + 2 + n * 2];
                if (n > 1 && lineInterleave != 1 && lineInterleave != 2) throw Bad();
                Setup(presetMax, p1, p2, p3, n);
                at = stop; bitCount = 0; bitBuffer = 0; lastFF = false; overrun = 0;
                DecodeScan(scan);
                i = at; continue;
            }
            i = stop;
        }
        if (planes == null || done < planes.Length) throw Bad();
        return new Planes { Width = width, Height = height, Precision = precision, Data = planes };
    }

    static int Clamp(int v, int low, int high) { return v > high || v < low ? low : v; }

    void Setup(int presetMax, int p1, int p2, int p3, int comps)
    {
        max = presetMax != 0 ? presetMax : (1 << precision) - 1;
        if (near > Math.Min(255, max / 2)) throw Bad();
        if (max >= 128)
        {
            int f = (Math.Min(max, 4095) + 128) >> 8;
            t1 = Clamp(f * (3 - 2) + 2 + 3 * near, near + 1, max); t2 = Clamp(f * (7 - 3) + 3 + 5 * near, t1, max); t3 = Clamp(f * (21 - 4) + 4 + 7 * near, t2, max);
        }
        else
        {
            int f = 256 / (max + 1);
            t1 = Clamp(Math.Max(2, 3 / f + 3 * near), near + 1, max); t2 = Clamp(Math.Max(3, 7 / f + 5 * near), t1, max); t3 = Clamp(Math.Max(4, 21 / f + 7 * near), t2, max);
        }
        if (p1 != 0) t1 = p1; if (p2 != 0) t2 = p2; if (p3 != 0) t3 = p3;
        range = (max + 2 * near) / (2 * near + 1) + 1;
        qbpp = Bits(range); int bpp = Math.Max(2, Bits(max + 1));
        limit = 2 * (bpp + Math.Max(8, bpp));
        A = new int[365]; B = new int[365]; C = new int[365]; N = new int[365];
        int a0 = Math.Max(2, (range + 32) / 64);
        for (int q = 0; q < 365; q++) { A[q] = a0; N[q] = 1; }
        RA = new[] { a0, a0 }; RN = new[] { 1, 1 }; RNn = new int[2]; runIndex = new int[comps];
    }

    static int Bits(int v) { int n = 0; while (1 << n < v) n++; return n; }

    int Bit()
    {
        if (bitCount == 0)
        {
            if (at >= d.Length || (lastFF && d[at] >= 0x80)) { if (++overrun > 64) throw new DicomException("The compressed image is cut short."); bitBuffer = 0; bitCount = 8; }
            else { bitBuffer = d[at++]; bitCount = lastFF ? 7 : 8; lastFF = bitBuffer == 0xFF; }
        }
        return bitBuffer >> --bitCount & 1;
    }
    int Take(int n) { int v = 0; while (n-- > 0) v = v << 1 | Bit(); return v; }

    int Golomb(int k, int lim)
    {
        int zeros = 0;
        while (Bit() == 0) if (++zeros > 64) throw Bad();
        return zeros < lim - qbpp - 1 ? (zeros << k) + Take(k) : Take(qbpp) + 1;
    }

    int Quant(int g) { return g <= -t3 ? -4 : g <= -t2 ? -3 : g <= -t1 ? -2 : g < -near ? -1 : g <= near ? 0 : g < t1 ? 1 : g < t2 ? 2 : g < t3 ? 3 : 4; }

    int Fix(int v)
    {
        if (v < -near) v += range * (2 * near + 1); else if (v > max + near) v -= range * (2 * near + 1);
        return v < 0 ? 0 : v > max ? max : v;
    }

    void DecodeScan(int[][] scan)
    {
        int n = scan.Length;
        int[][] prev = new int[n][], cur = new int[n][];
        for (int c = 0; c < n; c++) { prev[c] = new int[width + 2]; cur[c] = new int[width + 2]; }   // one spare sample on each side
        for (int y = 0; y < height; y++)
        {
            for (int c = 0; c < n; c++) { cur[c][0] = prev[c][1]; prev[c][width + 1] = prev[c][width]; }
            if (n > 1 && lineInterleave == 2) LineBySample(prev, cur, n);
            else for (int c = 0; c < n; c++) Line(prev[c], cur[c], c);
            for (int c = 0; c < n; c++)
            {
                Array.Copy(cur[c], 1, scan[c], y * width, width);
                var t = prev[c]; prev[c] = cur[c]; cur[c] = t;
            }
        }
        // Finish the last byte; a stuffed byte after FF belongs to the scan
        if (lastFF && at < d.Length && d[at] < 0x80) at++;
    }

    void Line(int[] prev, int[] cur, int comp)
    {
        int x = 1;
        while (x <= width)
        {
            int ra = cur[x - 1], rb = prev[x], rc = prev[x - 1], rd = prev[x + 1];
            int q1 = Quant(rd - rb), q2 = Quant(rb - rc), q3 = Quant(rc - ra);
            if (q1 != 0 || q2 != 0 || q3 != 0) { cur[x++] = Regular(ra, rb, rc, q1, q2, q3); continue; }
            // Run of equal samples
            int left = width - x + 1; bool ended = false;
            while (left > 0 && !ended)
            {
                if (Bit() == 1)
                {
                    int block = 1 << J[runIndex[comp]], count = Math.Min(block, left);
                    for (int i = 0; i < count; i++) cur[x++] = ra;
                    left -= count;
                    if (count == block && runIndex[comp] < 31) runIndex[comp]++;
                }
                else
                {
                    int count = Take(J[runIndex[comp]]);
                    if (count > left) throw Bad();
                    for (int i = 0; i < count; i++) cur[x++] = ra;
                    left -= count; ended = true;
                }
            }
            if (!ended) return;
            if (left == 0) throw Bad();
            rb = prev[x];
            cur[x++] = RunEnd(ra, rb, J[runIndex[comp]]);
            if (runIndex[comp] > 0) runIndex[comp]--;
        }
    }

    void LineBySample(int[][] prev, int[][] cur, int n)
    {
        int x = 1; var q = new int[n * 3];
        while (x <= width)
        {
            bool flat = true;
            for (int c = 0; c < n; c++)
            {
                int ra = cur[c][x - 1], rb = prev[c][x], rc = prev[c][x - 1], rd = prev[c][x + 1];
                q[c * 3] = Quant(rd - rb); q[c * 3 + 1] = Quant(rb - rc); q[c * 3 + 2] = Quant(rc - ra);
                if (q[c * 3] != 0 || q[c * 3 + 1] != 0 || q[c * 3 + 2] != 0) flat = false;
            }
            if (!flat)
            {
                for (int c = 0; c < n; c++) cur[c][x] = Regular(cur[c][x - 1], prev[c][x], prev[c][x - 1], q[c * 3], q[c * 3 + 1], q[c * 3 + 2]);
                x++; continue;
            }
            int left = width - x + 1; bool ended = false;
            while (left > 0 && !ended)
            {
                int count;
                if (Bit() == 1) { int block = 1 << J[runIndex[0]]; count = Math.Min(block, left); if (count == block && runIndex[0] < 31) runIndex[0]++; }
                else { count = Take(J[runIndex[0]]); if (count > left) throw Bad(); ended = true; }
                for (int i = 0; i < count; i++, x++) for (int c = 0; c < n; c++) cur[c][x] = cur[c][x - 1];
                left -= count;
            }
            if (!ended) return;
            if (left == 0) throw Bad();
            for (int c = 0; c < n; c++)
            {
                int ra = cur[c][x - 1], rb = prev[c][x], sign = rb - ra < 0 ? -1 : 1;
                int e = RunError(0, J[runIndex[0]]);
                cur[c][x] = Fix(rb + sign * e * (2 * near + 1));
            }
            x++;
            if (runIndex[0] > 0) runIndex[0]--;
        }
    }

    int Regular(int ra, int rb, int rc, int q1, int q2, int q3)
    {
        int sign = 1, q = q1 * 81 + q2 * 9 + q3;
        if (q < 0) { q = -q; sign = -1; }
        int px = rc >= Math.Max(ra, rb) ? Math.Min(ra, rb) : rc <= Math.Min(ra, rb) ? Math.Max(ra, rb) : ra + rb - rc;
        px += sign * C[q];
        px = px > max ? max : px < 0 ? 0 : px;
        int k = 0; while (N[q] << k < A[q]) if (++k > 24) throw Bad();
        int m = Golomb(k, limit);
        int e = (m & 1) == 0 ? m >> 1 : -((m + 1) >> 1);
        if (near == 0 && k == 0 && 2 * B[q] <= -N[q]) e = -(e + 1);
        B[q] += e * (2 * near + 1); A[q] += Math.Abs(e);
        if (N[q] == reset) { A[q] >>= 1; B[q] >>= 1; N[q] >>= 1; }
        N[q]++;
        if (B[q] <= -N[q]) { B[q] += N[q]; if (C[q] > -128) C[q]--; if (B[q] <= -N[q]) B[q] = -N[q] + 1; }
        else if (B[q] > 0) { B[q] -= N[q]; if (C[q] < 127) C[q]++; if (B[q] > 0) B[q] = 0; }
        return Fix(px + sign * e * (2 * near + 1));
    }

    int RunEnd(int ra, int rb, int j)
    {
        int type = Math.Abs(ra - rb) <= near ? 1 : 0;
        int e = RunError(type, j);
        if (type == 1) return Fix(ra + e * (2 * near + 1));
        return Fix(rb + (ra > rb ? -1 : 1) * e * (2 * near + 1));
    }

    int RunError(int type, int j)
    {
        int temp = type == 1 ? RA[1] + (RN[1] >> 1) : RA[0], k = 0;
        while (RN[type] << k < temp) if (++k > 24) throw Bad();
        int m = Golomb(k, limit - j - 1);
        int t = m + type, map = t & 1;
        int e = (t + map) / 2;
        // Work out the sign the encoder folded away
        bool low = k != 0 || 2 * RNn[type] >= RN[type];
        if (low == (map == 1)) e = -e;
        if (e < 0) RNn[type]++;
        RA[type] += (m + 1 - type) >> 1;
        if (RN[type] == reset) { RA[type] >>= 1; RN[type] >>= 1; RNn[type] >>= 1; }
        RN[type]++;
        return e;
    }
}
