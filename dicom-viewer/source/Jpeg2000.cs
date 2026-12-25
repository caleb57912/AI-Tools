using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// JPEG 2000 part 1 (ITU T.800), lossless and lossy. Section numbers in the comments are from that standard.
class Jpeg2000
{
    static DicomException Bad() { return new DicomException("The compressed image is damaged."); }
    static DicomException Cut() { return new DicomException("The compressed image is cut short."); }
    static DicomException Rare(string what) { return new DicomException("This JPEG 2000 image uses an option this viewer can't show (" + what + ")."); }

    class Component { public int Precision, Dx, Dy; public bool Signed; }
    class Coding { public int Order, Layers, Levels, BlockW, BlockH, Style; public bool Sop, Eph, Mix, Lossless; public int[] PrecinctW, PrecinctH; }
    class Quant { public int Style, Guard; public int[] Exponent, Mantissa; }
    class Change { public int FromRes, ToRes, FromComp, ToComp, Layers, Order; }
    // Settings from the main header, or from the header of one tile. The closest setting wins.
    class Settings { public Coding Code; public Quant Quant; public Dictionary<int, Coding> Codes = new Dictionary<int, Coding>(); public Dictionary<int, Quant> Quants = new Dictionary<int, Quant>(); public Dictionary<int, int> Shifts = new Dictionary<int, int>(); public List<Change> Changes = new List<Change>(); }
    class Tile { public Settings Own = new Settings(); public MemoryStream Data = new MemoryStream(); }

    class Segment { public int Passes, Most; public List<int> From = new List<int>(), Length = new List<int>(); }
    class Block { public int X, Y, W, H, Planes, Passes, LengthBits = 3; public bool Seen; public List<Segment> Parts = new List<Segment>(); public Band Band; }
    class Band { public int Kind, Planes, Shift, Style; public long X0, Y0, X1, Y1; public int ToX, ToY; public double Step; }
    class Cells { public int W, H; public Block[] Blocks; public TagTree Seen, Empty; }
    class Precinct { public int Comp, Res, Number, Next; public long X, Y; public List<Cells> Bands = new List<Cells>(); }

    readonly byte[] data; int at; readonly int width, height;
    long x1, y1, x0, y0, tileW, tileH, tileX, tileY; int across, down; Component[] comps;
    readonly Settings main = new Settings(); readonly SortedDictionary<int, Tile> tiles = new SortedDictionary<int, Tile>(); int[][] planes; bool mixed;

    Jpeg2000(byte[] data, int width, int height) { this.data = data; this.width = width; this.height = height; }

    public static Planes Decode(byte[] data, int width, int height) { return new Jpeg2000(data, width, height).Run(); }

    int U8() { if (at >= data.Length) throw Cut(); return data[at++]; }
    int U16() { int v = U8() << 8; return v | U8(); }
    long U32() { long v = (long)U16() << 16; return v | (uint)U16(); }
    static long Up(long v, long by) { return (v + by - 1) / by; }          // divide, rounding up
    static long UpShift(long v, int n) { return (v + (1L << n) - 1) >> n; }

    Planes Run()
    {
        SkipBoxes(); if (U16() != 0xFF4F) throw Bad();
        while (true)
        {
            int marker = U16(); if (marker == 0xFF90) { at -= 2; break; }
            int length = U16(), end = at + length - 2; if (length < 2 || end > data.Length) throw Cut();
            if (marker == 0xFF51) Size(); else { if (comps == null) throw Bad(); Header(marker, end, main); } at = end;
        }
        ReadTiles(); if (tiles.Count != across * down) throw Cut();
        planes = comps.Select(c => new int[checked((int)((Up(x1, c.Dx) - Up(x0, c.Dx)) * (Up(y1, c.Dy) - Up(y0, c.Dy))))]).ToArray();
        foreach (var t in tiles) { DecodeTile(t.Key, t.Value); t.Value.Data = null; }
        return new Planes { Width = width, Height = height, Precision = comps[0].Precision, Data = planes, ColorIsRgb = mixed, Signed = comps[0].Signed };
    }

    // Some files wrap the image in the JP2 file format
    void SkipBoxes()
    {
        if (data.Length < 12 || data[0] != 0 || data[4] != 0x6A || data[5] != 0x50) return;
        while (true)
        {
            long start = at, length = U32(), kind = U32(); if (length == 1) { long high = U32(); length = high << 32 | U32(); }
            if (kind == 0x6A703263) return; if (length < 8 || start + length > data.Length) throw Cut(); at = (int)(start + length);
        }
    }

    // ---- Headers (annex A) ----

    void Size()
    {
        U16(); x1 = U32(); y1 = U32(); x0 = U32(); y0 = U32(); tileW = U32(); tileH = U32(); tileX = U32(); tileY = U32(); int count = U16();
        if (x1 - x0 != width || y1 - y0 != height || x1 > int.MaxValue || y1 > int.MaxValue || comps != null) throw new DicomException("The image data does not match its description.");
        if (tileW < 1 || tileH < 1 || tileX > x0 || tileY > y0 || tileX + tileW <= x0 || tileY + tileH <= y0 || count < 1 || count > 4) throw Bad();
        long nx = Up(x1 - tileX, tileW), ny = Up(y1 - tileY, tileH); if (nx * ny > 65535) throw Bad(); across = (int)nx; down = (int)ny;
        comps = new Component[count];
        for (int i = 0; i < count; i++)
        {
            int p = U8(); var c = comps[i] = new Component { Signed = p > 127, Precision = (p & 127) + 1, Dx = U8(), Dy = U8() };
            if (c.Dx < 1 || c.Dy < 1) throw Bad(); if (c.Dx > 1 || c.Dy > 1) throw Rare("reduced color"); if (c.Precision > 16) throw Rare(c.Precision + " bits");
        }
    }

    int CompIndex() { int c = U8(); if (c >= comps.Length) throw Bad(); return c; }   // one byte, because there are never more than 4 here

    void Header(int marker, int end, Settings s)
    {
        if (marker == 0xFF52) { int flags = U8(); var c = new Coding { Sop = (flags & 2) != 0, Eph = (flags & 4) != 0, Order = U8(), Layers = U16(), Mix = U8() == 1 }; if (c.Order > 4 || c.Layers < 1) throw Bad(); Steps(c, (flags & 1) != 0); s.Code = c; }
        else if (marker == 0xFF53) { int i = CompIndex(); bool own = (U8() & 1) != 0; var c = new Coding(); Steps(c, own); s.Codes[i] = c; }
        else if (marker == 0xFF5C) s.Quant = Steps(end);
        else if (marker == 0xFF5D) { int i = CompIndex(); s.Quants[i] = Steps(end); }
        else if (marker == 0xFF5E) { int i = CompIndex(); if (U8() != 0) throw Bad(); int shift = U8(); if (shift > 30) throw Bad(); s.Shifts[i] = shift; }
        else if (marker == 0xFF5F) while (at + 7 <= end) { var c = new Change { FromRes = U8(), FromComp = U8(), Layers = U16(), ToRes = U8(), ToComp = U8(), Order = U8() }; if (c.ToComp == 0) c.ToComp = 256; if (c.Order > 4) throw Bad(); s.Changes.Add(c); }
        else if (marker == 0xFF60 || marker == 0xFF61) throw Rare("packed packet headers");
        else if (marker == 0xFF50) throw Rare("high-throughput coding");
        else if (marker < 0xFF01) throw Bad();
    }

    void Steps(Coding c, bool precincts)
    {
        c.Levels = U8(); c.BlockW = U8() + 2; c.BlockH = U8() + 2; c.Style = U8(); int kind = U8(); c.Lossless = kind == 1;
        if (c.Levels > 32 || c.BlockW > 10 || c.BlockH > 10 || c.BlockW + c.BlockH > 12 || kind > 1) throw Bad(); if (c.Style > 63) throw Rare("high-throughput coding");
        c.PrecinctW = new int[c.Levels + 1]; c.PrecinctH = new int[c.Levels + 1];
        for (int r = 0; r <= c.Levels; r++) { int p = precincts ? U8() : 0xFF; c.PrecinctW[r] = p & 15; c.PrecinctH[r] = p >> 4; if (r > 0 && ((p & 15) == 0 || p >> 4 == 0)) throw Bad(); }
    }

    Quant Steps(int end)
    {
        int s = U8(); var q = new Quant { Style = s & 31, Guard = s >> 5 }; if (q.Style > 2) throw Bad(); var e = new List<int>(); var m = new List<int>();
        while (at + (q.Style == 0 ? 1 : 2) <= end) { if (q.Style == 0) { e.Add(U8() >> 3); m.Add(0); } else { int v = U16(); e.Add(v >> 11); m.Add(v & 2047); } }
        if (e.Count == 0) throw Bad(); q.Exponent = e.ToArray(); q.Mantissa = m.ToArray(); return q;
    }

    void ReadTiles()
    {
        while (at + 2 <= data.Length)
        {
            int start = at, marker = U16(); if (marker == 0xFFD9) return; if (marker != 0xFF90) { if (tiles.Count > 0 && marker == 0) return; throw Bad(); }
            if (U16() != 10) throw Bad(); int number = U16(); long length = U32(); U16(); if (number >= across * down) throw Bad();
            long stop = length == 0 ? data.Length : start + length; if (stop > data.Length) throw Cut(); if (length != 0 && length < 14) throw Bad();
            Tile t; if (!tiles.TryGetValue(number, out t)) tiles[number] = t = new Tile();
            while ((marker = U16()) != 0xFF93) { int size = U16(), end = at + size - 2; if (size < 2 || end > stop) throw Bad(); Header(marker, end, t.Own); at = end; }
            if (at > stop) throw Bad(); t.Data.Write(data, at, (int)stop - at); at = (int)stop;
        }
    }

    // ---- One tile: geometry (annex B) ----

    void DecodeTile(int number, Tile t)
    {
        int p = number % across, q = number / across; var code = t.Own.Code ?? main.Code; if (code == null) throw Bad();
        long tx0 = Math.Max(tileX + p * tileW, x0), ty0 = Math.Max(tileY + q * tileH, y0), tx1 = Math.Min(tileX + (p + 1) * tileW, x1), ty1 = Math.Min(tileY + (q + 1) * tileH, y1);
        var bytes = t.Data.ToArray(); int n = comps.Length; var codes = new Coding[n]; var whole = new int[n][]; var real = new float[n][]; var blocks = new List<Block>[n]; var all = new List<Precinct>(); long packets = 0;
        for (int c = 0; c < n; c++)
        {
            Coding k; if (!t.Own.Codes.TryGetValue(c, out k)) k = t.Own.Code ?? (main.Codes.TryGetValue(c, out k) ? k : main.Code); codes[c] = k;
            Quant s; if (!t.Own.Quants.TryGetValue(c, out s)) s = t.Own.Quant ?? (main.Quants.TryGetValue(c, out s) ? s : main.Quant); if (s == null) throw Bad();
            int shift; if (!t.Own.Shifts.TryGetValue(c, out shift)) main.Shifts.TryGetValue(c, out shift);
            blocks[c] = new List<Block>(); Layout(c, k, s, shift, code.Layers, tx0, ty0, tx1, ty1, all, blocks[c], bytes.Length, ref packets);
        }
        Packets(bytes, code, t.Own.Changes.Count > 0 ? t.Own.Changes : main.Changes, all);

        for (int c = 0; c < n; c++)
        {
            var o = comps[c]; var k = codes[c]; long cx0 = Up(tx0, o.Dx), cy0 = Up(ty0, o.Dy); int w = (int)(Up(tx1, o.Dx) - cx0), h = (int)(Up(ty1, o.Dy) - cy0); if (w < 1 || h < 1) { whole[c] = new int[0]; continue; }
            var ints = k.Lossless ? new int[w * h] : null; var floats = k.Lossless ? null : new float[w * h];
            Exception failed = null; Parallel.ForEach(blocks[c].Where(b => b.Passes > 0), () => new BlockReader(), (b, state, reader) => { try { reader.Read(b, bytes, k.Style, ints, floats, w); } catch (Exception e) { failed = e; } return reader; }, reader => { }); if (failed != null) throw Bad();
            for (int r = 1; r <= k.Levels; r++)
            {
                int left = k.Levels - r; long rx0 = UpShift(cx0, left), ry0 = UpShift(cy0, left); int rw = (int)(UpShift(cx0 + w, left) - rx0), rh = (int)(UpShift(cy0 + h, left) - ry0);
                if (rw > 0 && rh > 0) { if (k.Lossless) Wavelet.Whole(ints, w, rw, rh, (int)(rx0 & 1), (int)(ry0 & 1)); else Wavelet.Real(floats, w, rw, rh, (int)(rx0 & 1), (int)(ry0 & 1)); }
            }
            whole[c] = ints; real[c] = floats;
        }
        if (code.Mix) Unmix(codes, whole, real);

        for (int c = 0; c < n; c++)
        {
            var o = comps[c]; long cx0 = Up(tx0, o.Dx), cy0 = Up(ty0, o.Dy); int w = (int)(Up(tx1, o.Dx) - cx0), h = (int)(Up(ty1, o.Dy) - cy0), stride = (int)(Up(x1, o.Dx) - Up(x0, o.Dx)); if (w < 1 || h < 1) continue;
            int add = o.Signed ? 0 : 1 << (o.Precision - 1), low = o.Signed ? -(1 << (o.Precision - 1)) : 0, high = low + (1 << o.Precision) - 1;
            for (int y = 0; y < h; y++)
            {
                int to = (int)((cy0 - Up(y0, o.Dy) + y) * stride + cx0 - Up(x0, o.Dx)), from = y * w;
                for (int x = 0; x < w; x++) { double v = (whole[c] != null ? whole[c][from + x] : Math.Round(real[c][from + x])) + add; planes[c][to + x] = v < low ? low : v > high ? high : (int)v; }
            }
        }
    }

    void Layout(int c, Coding k, Quant s, int shift, int layers, long tx0, long ty0, long tx1, long ty1, List<Precinct> all, List<Block> blocks, long most, ref long packets)
    {
        var o = comps[c]; long cx0 = Up(tx0, o.Dx), cy0 = Up(ty0, o.Dy), cx1 = Up(tx1, o.Dx), cy1 = Up(ty1, o.Dy);
        for (int r = 0; r <= k.Levels; r++)
        {
            int left = k.Levels - r, pw = k.PrecinctW[r], ph = k.PrecinctH[r]; long rx0 = UpShift(cx0, left), ry0 = UpShift(cy0, left), rx1 = UpShift(cx1, left), ry1 = UpShift(cy1, left);
            if (rx1 <= rx0 || ry1 <= ry0) continue;
            long firstX = rx0 >> pw, firstY = ry0 >> ph, wide = UpShift(rx1, pw) - firstX, tall = UpShift(ry1, ph) - firstY;
            packets += wide * tall * layers; if (packets > most) throw Cut();   // every packet takes at least one byte
            var bands = new List<Band>();
            for (int kind = r == 0 ? 0 : 1; kind <= (r == 0 ? 0 : 3); kind++)   // 0 LL, 1 HL, 2 LH, 3 HH
            {
                int nb = r == 0 ? left : left + 1, index = r == 0 ? 0 : 3 * (r - 1) + kind; long ox = (kind & 1) == 0 ? 0 : 1L << (nb - 1), oy = kind < 2 ? 0 : 1L << (nb - 1);
                if (s.Style != 1 && index >= s.Exponent.Length) throw Bad(); int exponent = s.Style == 1 ? s.Exponent[0] - (r == 0 ? 0 : r - 1) : s.Exponent[index], mantissa = s.Mantissa[s.Style == 1 ? 0 : index], gain = kind == 0 ? 0 : kind == 3 ? 2 : 1;
                bands.Add(new Band { Kind = kind, Style = k.Style, Shift = shift, Planes = s.Guard + exponent - 1 + shift, Step = Math.Pow(2, o.Precision + gain - exponent) * (1 + mantissa / 2048.0), X0 = UpShift(cx0 - ox, nb), Y0 = UpShift(cy0 - oy, nb), X1 = UpShift(cx1 - ox, nb), Y1 = UpShift(cy1 - oy, nb),
                    ToX = (kind & 1) == 0 ? 0 : (int)(UpShift(cx1, nb) - UpShift(cx0, nb)), ToY = kind < 2 ? 0 : (int)(UpShift(cy1, nb) - UpShift(cy0, nb)) });
            }
            int bw = r == 0 ? pw : pw - 1, bh = r == 0 ? ph : ph - 1, cw = Math.Min(k.BlockW, bw), ch = Math.Min(k.BlockH, bh);
            for (long j = 0; j < tall; j++) for (long i = 0; i < wide; i++)
            {
                long px = firstX + i, py = firstY + j;
                // Where this precinct starts in the full image, which decides its turn in the position-based orders (B.12)
                var p = new Precinct { Comp = c, Res = r, Number = (int)(j * wide + i), X = i == 0 && (rx0 & (1L << pw) - 1) != 0 ? tx0 : (px << pw << left) * o.Dx, Y = j == 0 && (ry0 & (1L << ph) - 1) != 0 ? ty0 : (py << ph << left) * o.Dy }; all.Add(p);
                foreach (var b in bands)
                {
                    long ax = Math.Max(b.X0, px << bw), ay = Math.Max(b.Y0, py << bh), bx = Math.Min(b.X1, (px + 1) << bw), by = Math.Min(b.Y1, (py + 1) << bh); if (bx <= ax || by <= ay) continue;
                    long gx = ax >> cw, gy = ay >> ch; var cells = new Cells { W = (int)(UpShift(bx, cw) - gx), H = (int)(UpShift(by, ch) - gy) }; cells.Blocks = new Block[cells.W * cells.H]; cells.Seen = new TagTree(cells.W, cells.H); cells.Empty = new TagTree(cells.W, cells.H);
                    for (int v = 0; v < cells.H; v++) for (int u = 0; u < cells.W; u++)
                    {
                        long x = Math.Max(ax, (gx + u) << cw), y = Math.Max(ay, (gy + v) << ch); var block = new Block { Band = b, X = (int)(x - b.X0) + b.ToX, Y = (int)(y - b.Y0) + b.ToY, W = (int)(Math.Min(bx, (gx + u + 1) << cw) - x), H = (int)(Math.Min(by, (gy + v + 1) << ch) - y) };
                        cells.Blocks[v * cells.W + u] = block; blocks.Add(block);
                    }
                    p.Bands.Add(cells);
                }
            }
        }
    }

    // ---- Packets: which part of which block comes next (annex B) ----

    void Packets(byte[] d, Coding code, List<Change> changes, List<Precinct> all)
    {
        var reader = new PacketReader(d, code);
        if (changes.Count == 0) changes = new List<Change> { new Change { ToRes = 33, ToComp = 256, Layers = code.Layers, Order = code.Order } };
        foreach (var g in changes)
        {
            var some = all.Where(p => p.Res >= g.FromRes && p.Res < g.ToRes && p.Comp >= g.FromComp && p.Comp < g.ToComp); int layers = Math.Min(g.Layers, code.Layers);
            if (g.Order == 0) { var list = some.OrderBy(p => p.Res).ThenBy(p => p.Comp).ThenBy(p => p.Number).ToList(); for (int l = 0; l < layers; l++) foreach (var p in list) reader.Read(p, l); }
            else if (g.Order == 1) foreach (var res in some.GroupBy(p => p.Res).OrderBy(x => x.Key)) { var list = res.OrderBy(p => p.Comp).ThenBy(p => p.Number).ToList(); for (int l = 0; l < layers; l++) foreach (var p in list) reader.Read(p, l); }
            else
            {
                var list = g.Order == 2 ? some.OrderBy(p => p.Res).ThenBy(p => p.Y).ThenBy(p => p.X).ThenBy(p => p.Comp) : g.Order == 3 ? some.OrderBy(p => p.Y).ThenBy(p => p.X).ThenBy(p => p.Comp).ThenBy(p => p.Res) : some.OrderBy(p => p.Comp).ThenBy(p => p.Y).ThenBy(p => p.X).ThenBy(p => p.Res);
                foreach (var p in list.ThenBy(p => p.Number)) for (int l = 0; l < layers; l++) reader.Read(p, l);
            }
        }
        if (all.Any(p => p.Next < code.Layers)) throw Cut();
    }

    class PacketReader
    {
        readonly byte[] d; readonly Coding code; int at, now, left;
        public PacketReader(byte[] d, Coding code) { this.d = d; this.code = code; }

        public int Bit()
        {
            if (left == 0) { if (at >= d.Length) throw Cut(); left = now == 0xFF ? 7 : 8; now = d[at++]; }
            return now >> --left & 1;
        }
        int Bits(int n) { int v = 0; while (n-- > 0) v = v << 1 | Bit(); return v; }

        public void Read(Precinct p, int layer)
        {
            if (layer < p.Next) return; p.Next = layer + 1;   // already read before a change of order
            if (at + 6 <= d.Length && d[at] == 0xFF && d[at + 1] == 0x91) at += 6;
            now = left = 0; var bodies = new List<KeyValuePair<Segment, int>>();
            if (Bit() == 1)
                foreach (var cells in p.Bands) for (int i = 0; i < cells.Blocks.Length; i++)
                {
                    var b = cells.Blocks[i]; int x = i % cells.W, y = i / cells.W;
                    if (b.Seen ? Bit() == 0 : !cells.Seen.Below(this, x, y, layer + 1)) continue;
                    if (!b.Seen) { b.Seen = true; int empty = 0; while (!cells.Empty.Below(this, x, y, empty + 1)) if (++empty > 80) throw Bad(); b.Planes = b.Band.Planes - empty; if (b.Planes < 0 || b.Planes > 30) throw Bad(); }
                    int passes = Passes(); while (Bit() == 1) if (++b.LengthBits > 32) throw Bad();
                    while (passes > 0)
                    {
                        var s = b.Parts.LastOrDefault();
                        if (s == null || s.Passes == s.Most) b.Parts.Add(s = new Segment { Most = (b.Band.Style & 4) != 0 ? 1 : (b.Band.Style & 1) == 0 ? 1000 : b.Parts.Count == 0 ? 10 : b.Parts.Count % 2 == 1 ? 2 : 1 });
                        int some = Math.Min(passes, s.Most - s.Passes), log = 0; while (some >> log + 1 > 0) log++;
                        int bits = b.LengthBits + log; if (bits > 31) throw Bad(); bodies.Add(new KeyValuePair<Segment, int>(s, Bits(bits))); s.Passes += some; b.Passes += some; passes -= some;
                    }
                }
            if (now == 0xFF) at++;   // a byte of filling after FF
            if (at + 2 <= d.Length && code.Eph && d[at] == 0xFF && d[at + 1] == 0x92) at += 2;
            foreach (var s in bodies) { if (s.Value < 0 || s.Value > d.Length - at) throw Cut(); s.Key.From.Add(at); s.Key.Length.Add(s.Value); at += s.Value; }
        }

        int Passes()
        {
            if (Bit() == 0) return 1; if (Bit() == 0) return 2;
            int n = Bits(2); if (n < 3) return 3 + n; n = Bits(5); return n < 31 ? 6 + n : 37 + Bits(7);
        }
    }

    // B.10.2: a small pyramid of numbers that tells where something first appears
    class TagTree
    {
        readonly int[][] value, low; readonly int[] wide;
        public TagTree(int w, int h)
        {
            var v = new List<int[]>(); var ws = new List<int>();
            while (true) { v.Add(Enumerable.Repeat(int.MaxValue, w * h).ToArray()); ws.Add(w); if (w * h <= 1) break; w = (w + 1) / 2; h = (h + 1) / 2; }
            value = v.ToArray(); low = v.Select(a => new int[a.Length]).ToArray(); wide = ws.ToArray();
        }
        public bool Below(PacketReader r, int x, int y, int limit)
        {
            int least = 0, i = 0;
            for (int level = value.Length - 1; level >= 0; level--)
            {
                i = (y >> level) * wide[level] + (x >> level); if (low[level][i] > least) least = low[level][i];
                while (least < limit && least < value[level][i]) if (r.Bit() == 1) value[level][i] = least; else least++;
                low[level][i] = least;
            }
            return value[0][i] < limit;
        }
    }

    // ---- Blocks: arithmetic decoder (annex C) and bit planes (annex D) ----

    class BlockReader
    {
        static readonly int[] Qe = { 0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801, 0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401, 0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201, 0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1, 0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085, 0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601 };
        static readonly byte[] Likely = { 1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46 };
        static readonly byte[] Unlikely = { 1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46 };
        // Which neighbors are already known to be non-zero, the signs of four of them, and the state of the point itself
        const int N = 1, S = 2, W = 4, E = 8, NW = 16, NE = 32, SW = 64, SE = 128, MinusN = 256, MinusS = 512, MinusW = 1024, MinusE = 2048, Found = 4096, Visited = 8192, Refined = 16384, Minus = 32768, Around = 255, Under = S | SW | SE | MinusS;
        static readonly byte[][] Near = Enumerable.Range(0, 4).Select(MakeNear).ToArray();

        static byte[] MakeNear(int kind)
        {
            var t = new byte[256];
            for (int f = 0; f < 256; f++)
            {
                int h = (f & W) / W + (f & E) / E, v = (f & N) / N + (f & S) / S, d = (f & NW) / NW + (f & NE) / NE + (f & SW) / SW + (f & SE) / SE, c;
                if (kind == 1) { int swap = h; h = v; v = swap; }
                if (kind == 3) { int hv = h + v; c = d >= 3 ? 8 : d == 2 ? (hv > 0 ? 7 : 6) : d == 1 ? (hv > 1 ? 5 : hv == 1 ? 4 : 3) : Math.Min(hv, 2); }
                else c = h == 2 ? 8 : h == 1 ? (v > 0 ? 7 : d > 0 ? 6 : 5) : v == 2 ? 4 : v == 1 ? 3 : Math.Min(d, 2);
                t[f] = (byte)c;
            }
            return t;
        }

        byte[] d = new byte[4096]; int size, at, count; uint c, a; readonly byte[] state = new byte[19], likely = new byte[19];
        int[] f = new int[0], m = new int[0]; int w, h, stride; byte[] near; bool causal, raw; int rawByte, rawLeft;

        void ResetStates() { Array.Clear(state, 0, 19); Array.Clear(likely, 0, 19); state[0] = 4; state[17] = 3; state[18] = 46; }

        void Next()
        {
            int now = at < size ? d[at] : 0xFF, next = at + 1 < size ? d[at + 1] : 0xFF;
            if (now == 0xFF) { if (next > 0x8F) { c += 0xFF00; count = 8; } else { at++; c += (uint)next << 9; count = 7; } }
            else { at++; c += (uint)next << 8; count = 8; }
        }

        void Begin() { at = 0; rawByte = rawLeft = 0; if (raw) return; c = (uint)(size > 0 ? d[0] : 0xFF) << 16; Next(); c <<= 7; count -= 7; a = 0x8000; }

        int Decode(int context)
        {
            int s = state[context], bit = likely[context]; uint q = (uint)Qe[s]; a -= q;
            if (c >> 16 < q)
            {
                if (a < q) state[context] = Likely[s]; else { bit ^= 1; Rare(context, s); }
                a = q;
            }
            else
            {
                c -= q << 16; if ((a & 0x8000) != 0) return bit;
                if (a < q) { bit ^= 1; Rare(context, s); } else state[context] = Likely[s];
            }
            do { if (count == 0) Next(); a <<= 1; c <<= 1; count--; } while ((a & 0x8000) == 0);
            return bit;
        }
        void Rare(int context, int s) { if (s == 0 || s == 6 || s == 14) likely[context] ^= 1; state[context] = Unlikely[s]; }

        int RawBit()
        {
            if (rawLeft == 0) { int last = rawByte; rawByte = at < size ? d[at++] : 0xFF; rawLeft = last == 0xFF ? 7 : 8; }
            return rawByte >> --rawLeft & 1;
        }

        public void Read(Block b, byte[] source, int style, int[] ints, float[] floats, int row)
        {
            w = b.W; h = b.H; stride = w + 2; int need = stride * (h + 2); if (f.Length < need) { f = new int[need]; m = new int[need]; } else { Array.Clear(f, 0, need); Array.Clear(m, 0, need); }
            near = Near[b.Band.Kind]; causal = (style & 8) != 0; ResetStates(); int pass = 0;
            foreach (var s in b.Parts)
            {
                size = s.Length.Sum(); if (d.Length < size) d = new byte[size * 2]; int to = 0; for (int i = 0; i < s.From.Count; i++) { Buffer.BlockCopy(source, s.From[i], d, to, s.Length[i]); to += s.Length[i]; }
                raw = (style & 1) != 0 && pass >= 10 && (pass + 2) % 3 != 2; Begin();
                for (int i = 0; i < s.Passes; i++, pass++)
                {
                    int plane = b.Planes - 1 - (pass + 2) / 3, kind = (pass + 2) % 3; if (plane < 0) throw Bad();
                    if (kind == 0) Spread(plane); else if (kind == 1) Refine(plane); else { Clean(plane); if ((style & 32) != 0) for (int n = 0; n < 4; n++) Decode(18); }
                    if ((style & 2) != 0) ResetStates();
                }
            }
            // Values carry one extra bit, so a value whose last bits are missing sits in the middle of its range
            int shift = b.Band.Shift; float step = (float)(b.Band.Step / 2);
            for (int y = 0; y < h; y++)
                for (int x = 0, p = (y + 1) * stride + 1, o = (b.Y + y) * row + b.X; x < w; x++, p++, o++)
                {
                    int v = m[p]; if (v == 0) continue; if (shift > 0 && v >= 1L << shift + 1) v >>= shift; bool minus = (f[p] & Minus) != 0;
                    if (ints != null) ints[o] = minus ? -(v >> 1) : v >> 1; else floats[o] = minus ? -v * step : v * step;
                }
        }

        int Flags(int p, int y) { return causal && (y & 3) == 3 ? f[p] & ~Under : f[p]; }

        void Sign(int p, int flags, int value)
        {
            int minus;
            if (raw) minus = RawBit();
            else
            {
                int x = ((flags & W) == 0 ? 0 : (flags & MinusW) == 0 ? 1 : -1) + ((flags & E) == 0 ? 0 : (flags & MinusE) == 0 ? 1 : -1), y = ((flags & N) == 0 ? 0 : (flags & MinusN) == 0 ? 1 : -1) + ((flags & S) == 0 ? 0 : (flags & MinusS) == 0 ? 1 : -1);
                x = Math.Sign(x); y = Math.Sign(y); int flip = x < 0 || x == 0 && y < 0 ? 1 : 0; if (flip == 1) { x = -x; y = -y; }
                minus = Decode(x == 1 ? 12 + y : 9 + y) ^ flip;
            }
            m[p] = value; f[p] |= minus == 1 ? Found | Minus : Found;
            f[p - 1] |= minus == 1 ? E | MinusE : E; f[p + 1] |= minus == 1 ? W | MinusW : W; f[p - stride] |= minus == 1 ? S | MinusS : S; f[p + stride] |= minus == 1 ? N | MinusN : N;
            f[p - stride - 1] |= SE; f[p - stride + 1] |= SW; f[p + stride - 1] |= NE; f[p + stride + 1] |= NW;
        }

        void Spread(int plane)
        {
            int value = 3 << plane;
            for (int k = 0; k < h; k += 4) for (int x = 0; x < w; x++) for (int y = k, p = (k + 1) * stride + x + 1; y < h && y < k + 4; y++, p += stride)
            {
                int g = Flags(p, y); if ((g & (Found | Visited)) != 0 || (g & Around) == 0) continue;
                if ((raw ? RawBit() : Decode(near[g & Around])) == 1) Sign(p, g, value); f[p] |= Visited;
            }
        }

        void Refine(int plane)
        {
            int half = 1 << plane;
            for (int k = 0; k < h; k += 4) for (int x = 0; x < w; x++) for (int y = k, p = (k + 1) * stride + x + 1; y < h && y < k + 4; y++, p += stride)
            {
                int g = Flags(p, y); if ((g & (Found | Visited)) != Found) continue;
                int bit = raw ? RawBit() : Decode((g & Refined) != 0 ? 16 : (g & Around) != 0 ? 15 : 14); m[p] += bit == 1 ? half : -half; f[p] |= Refined;
            }
        }

        void Clean(int plane)
        {
            int value = 3 << plane;
            for (int k = 0; k < h; k += 4) for (int x = 0; x < w; x++)
            {
                int y = k, p = (k + 1) * stride + x + 1; const int Busy = Found | Visited | Around;
                if (k + 4 <= h && ((f[p] | f[p + stride] | f[p + 2 * stride] | Flags(p + 3 * stride, k + 3)) & Busy) == 0)
                {
                    if (Decode(17) == 0) continue;
                    int skip = Decode(18) << 1; skip |= Decode(18); y += skip; p += skip * stride; Sign(p, Flags(p, y), value); y++; p += stride;
                }
                for (; y < h && y < k + 4; y++, p += stride) { int g = Flags(p, y); if ((g & (Found | Visited)) == 0 && Decode(near[g & Around]) == 1) Sign(p, g, value); }
            }
            for (int i = 0; i < stride * (h + 2); i++) f[i] &= ~Visited;
        }
    }

    // ---- Wavelets (annex F). "odd" is 1 when the first row or column has an odd position ----

    static class Wavelet
    {
        static int Mirror(int i, int n) { if (i < 0) i = -i; return i >= n ? 2 * (n - 1) - i : i; }

        public static void Whole(int[] a, int stride, int w, int h, int oddX, int oddY)
        {
            var t = new int[w * h];
            Parallel.For(0, h, y =>
            {
                int from = Row(y, h, oddY) * stride, to = y * w; for (int x = 0; x < w; x++) t[to + x] = a[from + Row(x, w, oddX)];
                if (w == 1) { if (oddX == 1) t[to] >>= 1; return; }
                for (int x = oddX; x < w; x += 2) t[to + x] -= t[to + Mirror(x - 1, w)] + t[to + Mirror(x + 1, w)] + 2 >> 2;
                for (int x = 1 - oddX; x < w; x += 2) t[to + x] += t[to + Mirror(x - 1, w)] + t[to + Mirror(x + 1, w)] >> 1;
            });
            if (h == 1) { if (oddY == 1) for (int x = 0; x < w; x++) t[x] >>= 1; }
            else Parallel.For(0, (w + 63) / 64, part =>
            {
                int x0 = part * 64, x1 = Math.Min(w, x0 + 64);
                for (int y = oddY; y < h; y += 2) { int o = y * w, p = Mirror(y - 1, h) * w, q = Mirror(y + 1, h) * w; for (int x = x0; x < x1; x++) t[o + x] -= t[p + x] + t[q + x] + 2 >> 2; }
                for (int y = 1 - oddY; y < h; y += 2) { int o = y * w, p = Mirror(y - 1, h) * w, q = Mirror(y + 1, h) * w; for (int x = x0; x < x1; x++) t[o + x] += t[p + x] + t[q + x] >> 1; }
            });
            for (int y = 0; y < h; y++) Array.Copy(t, y * w, a, y * stride, w);
        }

        // Where the point at i is stored: smooth points come first, then the detail points
        static int Row(int i, int n, int odd) { int smooth = (n + 1 - odd) / 2; return ((i + odd) & 1) == 0 ? (i + odd) / 2 - odd : smooth + (i + odd - 1) / 2; }

        const float K = 1.230174105f; static readonly float[] Lift = { 0.443506852f, 0.882911076f, -0.052980119f, -1.586134342f };

        public static void Real(float[] a, int stride, int w, int h, int oddX, int oddY)
        {
            var t = new float[w * h];
            Parallel.For(0, h, y =>
            {
                int from = Row(y, h, oddY) * stride, to = y * w; for (int x = 0; x < w; x++) t[to + x] = a[from + Row(x, w, oddX)];
                if (w == 1) { if (oddX == 1) t[to] /= 2; return; }
                for (int x = 0; x < w; x++) t[to + x] *= ((x + oddX) & 1) == 0 ? K : 1 / K;
                for (int s = 0; s < 4; s++) for (int x = (s & 1) == 0 ? oddX : 1 - oddX; x < w; x += 2) t[to + x] -= Lift[s] * (t[to + Mirror(x - 1, w)] + t[to + Mirror(x + 1, w)]);
            });
            if (h == 1) { if (oddY == 1) for (int x = 0; x < w; x++) t[x] /= 2; }
            else Parallel.For(0, (w + 63) / 64, part =>
            {
                int x0 = part * 64, x1 = Math.Min(w, x0 + 64);
                for (int y = 0; y < h; y++) { float k = ((y + oddY) & 1) == 0 ? K : 1 / K; int o = y * w; for (int x = x0; x < x1; x++) t[o + x] *= k; }
                for (int s = 0; s < 4; s++) for (int y = (s & 1) == 0 ? oddY : 1 - oddY; y < h; y += 2) { float k = Lift[s]; int o = y * w, p = Mirror(y - 1, h) * w, q = Mirror(y + 1, h) * w; for (int x = x0; x < x1; x++) t[o + x] -= k * (t[p + x] + t[q + x]); }
            });
            for (int y = 0; y < h; y++) Array.Copy(t, y * w, a, y * stride, w);
        }
    }

    // ---- Colors (annex G) ----

    void Unmix(Coding[] codes, int[][] whole, float[][] real)
    {
        if (codes.Length < 3 || codes[0].Lossless != codes[1].Lossless || codes[0].Lossless != codes[2].Lossless) throw Bad(); mixed = true;
        if (codes[0].Lossless)
        {
            int[] y = whole[0], u = whole[1], v = whole[2]; if (y.Length != u.Length || y.Length != v.Length) throw Bad();
            for (int i = 0; i < y.Length; i++) { int g = y[i] - (u[i] + v[i] >> 2), r = v[i] + g, b = u[i] + g; y[i] = r; u[i] = g; v[i] = b; }
        }
        else
        {
            float[] y = real[0], u = real[1], v = real[2]; if (y == null || y.Length != u.Length || y.Length != v.Length) throw Bad();
            for (int i = 0; i < y.Length; i++) { float r = y[i] + 1.402f * v[i], g = y[i] - 0.344136f * u[i] - 0.714136f * v[i], b = y[i] + 1.772f * u[i]; y[i] = r; u[i] = g; v[i] = b; }
        }
    }
}
