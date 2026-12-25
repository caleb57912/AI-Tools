using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;

// Writes made-up DICOM files. This writer is separate from the app's own code, so the two check each other.
class Writer
{
    public readonly MemoryStream S = new MemoryStream(); public bool Explicit = true, Big;
    void U16(int v) { var b = BitConverter.GetBytes((ushort)v); if (Big) Array.Reverse(b); S.Write(b, 0, 2); }
    void U32(uint v) { var b = BitConverter.GetBytes(v); if (Big) Array.Reverse(b); S.Write(b, 0, 4); }
    public Writer Raw(uint tag, string vr, byte[] data)
    {
        if (data.Length % 2 == 1) data = data.Concat(new byte[] { (byte)(vr == "UI" || vr == "OB" ? 0 : 32) }).ToArray();
        U16((int)(tag >> 16)); U16((int)(tag & 0xFFFF));
        if (!Explicit) U32((uint)data.Length);
        else { S.WriteByte((byte)vr[0]); S.WriteByte((byte)vr[1]); if ("OB OW UN SQ UT".Contains(vr)) { U16(0); U32((uint)data.Length); } else U16(data.Length); }
        S.Write(data, 0, data.Length); return this;
    }
    public Writer T(uint tag, string vr, string v) { return Raw(tag, vr, Encoding.GetEncoding(28591).GetBytes(v)); }
    public Writer US(uint tag, params int[] v) { return Raw(tag, "US", v.SelectMany(x => { var b = BitConverter.GetBytes((ushort)x); if (Big) Array.Reverse(b); return b; }).ToArray()); }
    public Writer UL(uint tag, uint v) { var b = BitConverter.GetBytes(v); if (Big) Array.Reverse(b); return Raw(tag, "UL", b); }
    public Writer FD(uint tag, double v) { var b = BitConverter.GetBytes(v); if (Big) Array.Reverse(b); return Raw(tag, "FD", b); }
    public Writer SQ(uint tag, bool open, params Writer[] items)
    {
        U16((int)(tag >> 16)); U16((int)(tag & 0xFFFF)); if (Explicit) { S.WriteByte((byte)'S'); S.WriteByte((byte)'Q'); U16(0); }
        U32(open ? 0xFFFFFFFF : (uint)items.Sum(i => i.S.Length + 8));
        foreach (var i in items) { U16(0xFFFE); U16(0xE000); U32(open ? 0xFFFFFFFF : (uint)i.S.Length); i.S.WriteTo(S); if (open) { U16(0xFFFE); U16(0xE00D); U32(0); } }
        if (open) { U16(0xFFFE); U16(0xE0DD); U32(0); }
        return this;
    }
    public Writer Pieces(params byte[][] pieces)
    {
        U16(0x7FE0); U16(0x0010); S.WriteByte((byte)'O'); S.WriteByte((byte)'B'); U16(0); U32(0xFFFFFFFF); U16(0xFFFE); U16(0xE000); U32(0);
        foreach (var p in pieces) { U16(0xFFFE); U16(0xE000); U32((uint)(p.Length + (p.Length & 1))); S.Write(p, 0, p.Length); if (p.Length % 2 == 1) S.WriteByte(0); }
        U16(0xFFFE); U16(0xE0DD); U32(0); return this;
    }
    public byte[] File(string syntax)
    {
        var head = new Writer(); head.Raw(0x00020001, "OB", new byte[] { 0, 1 }).T(0x00020010, "UI", syntax);
        var all = new MemoryStream(); all.Write(new byte[128], 0, 128); all.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4);
        var len = new Writer(); len.UL(0x00020000, (uint)head.S.Length); len.S.WriteTo(all); head.S.WriteTo(all); S.WriteTo(all); return all.ToArray();
    }
}

static class Samples
{
    public const string Name = "TESTPATIENT^ALEX", Id = "MRN-778899", Study = "1.2.826.0.1.3680043.10.999.1", FrameOfRef = "1.2.826.0.1.3680043.10.999.77";
    public const int N = 256, Slices = 60; public const double Px = 1.5, Dz = 5;
    // A dense ball at a known place, off center in every direction: patient x=+45 (left), y=-30 (front), z=-120
    public static readonly Vec Ball = new Vec(45, -30, -120); public const double BallR = 18;
    public static readonly Vec First = new Vec(-191.25, -191.25, -300);

    public static int Hu(Vec p)
    {
        double b = (p - Ball).Length; if (b < BallR) return 700;
        double body = p.X * p.X / (170 * 170) + p.Y * p.Y / (120 * 120); if (body > 1) return -1000;
        if (body > 0.93) return -100;                                             // fat
        if (p.X * p.X + (p.Y - 75) * (p.Y - 75) < 400) return 450;               // spine
        foreach (int s in new[] { -1, 1 }) if (Math.Pow((p.X - s * 80) / 55, 2) + Math.Pow((p.Y + 5) / 80, 2) + Math.Pow((p.Z + 60) / 85, 2) < 1) return -850;   // lungs
        return 40;
    }

    public static ushort[] Slice(int k)
    {
        var px = new ushort[N * N]; double z = First.Z + k * Dz; var rnd = new Random(k);
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { int hu = Hu(new Vec(First.X + x * Px, First.Y + y * Px, z)); px[y * N + x] = (ushort)(hu + 1024 + (hu == 40 || hu == -850 ? rnd.Next(-9, 10) : 0)); }
        return px;
    }

    public static Writer Head(Writer w, string sop, string series, int seriesNo, string seriesText, string modality, int instance, string study = Study, string date = "20260214", string studyText = "CHEST CT")
    {
        return w.T(0x00080005, "CS", "ISO_IR 100").T(0x00080016, "UI", "1.2.840.10008.5.1.4.1.1.2").T(0x00080018, "UI", sop).T(0x00080020, "DA", date).T(0x00080030, "TM", "093000").T(0x00080050, "SH", "ACC-5544").T(0x00080060, "CS", modality)
            .T(0x00080080, "LO", "SECRET HOSPITAL").T(0x00080090, "PN", "REFERRER^SAM").T(0x00081030, "LO", studyText).T(0x0008103E, "LO", seriesText).T(0x00100010, "PN", Name).T(0x00100020, "LO", Id).T(0x00100030, "DA", "19700102").T(0x00100040, "CS", "O");
    }
    public static Writer Ids(Writer w, string series, int seriesNo, int instance, string study = Study) { return w.T(0x0020000D, "UI", study).T(0x0020000E, "UI", series).T(0x00200011, "IS", seriesNo.ToString()).T(0x00200013, "IS", instance.ToString()); }
    static byte[] Bytes(ushort[] p, bool big) { var b = new byte[p.Length * 2]; for (int i = 0; i < p.Length; i++) { b[i * 2 + (big ? 1 : 0)] = (byte)p[i]; b[i * 2 + (big ? 0 : 1)] = (byte)(p[i] >> 8); } return b; }

    public const string Implicit = "1.2.840.10008.1.2", Explicit = "1.2.840.10008.1.2.1", Big = "1.2.840.10008.1.2.2", Deflate = "1.2.840.10008.1.2.1.99", RleUid = "1.2.840.10008.1.2.5", Lossless = "1.2.840.10008.1.2.4.70", Ls = "1.2.840.10008.1.2.4.80", Baseline = "1.2.840.10008.1.2.4.50";

    public static byte[] Ct(int k, string syntax, string series = "1.2.826.0.1.3680043.10.999.2", string study = Study, string date = "20260214", int seriesNo = 2, string studyText = "CHEST CT")
    {
        var w = new Writer { Explicit = syntax != Implicit, Big = syntax == Big }; var px = Slice(k); string sop = series + "." + (k + 1);
        Head(w, sop, series, seriesNo, "Axial soft tissue", "CT", k + 1, study, date, studyText);
        w.T(0x00180050, "DS", "5").T(0x00180060, "DS", "120").T(0x00181151, "IS", "210"); Ids(w, series, seriesNo, k + 1, study);
        w.T(0x00200032, "DS", First.X.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\\" + First.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\\" + (First.Z + k * Dz)).T(0x00200037, "DS", "1\\0\\0\\0\\1\\0").T(0x00200052, "UI", FrameOfRef);
        w.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, N).US(0x00280011, N).T(0x00280030, "DS", "1.5\\1.5").US(0x00280100, 16).US(0x00280101, 12).US(0x00280102, 11).US(0x00280103, 0).T(0x00281050, "DS", "40").T(0x00281051, "DS", "400").T(0x00281052, "DS", "-1024").T(0x00281053, "DS", "1").T(0x00281054, "LO", "HU");
        if (syntax == RleUid) w.Pieces(Encoders.Rle(px)); else if (syntax == Lossless) w.Pieces(Encoders.Lossless(px, N, N, 12, 1)); else if (syntax == Ls) w.Pieces(Encoders.JpegLs(px, N, N, 12)); else w.Raw(0x7FE00010, "OW", Bytes(px, syntax == Big));
        if (syntax != Deflate) return w.File(syntax);
        var all = new MemoryStream(); var top = new Writer().File(syntax); all.Write(top, 0, top.Length); using (var d = new System.IO.Compression.DeflateStream(all, System.IO.Compression.CompressionMode.Compress, true)) w.S.WriteTo(d); return all.ToArray();
    }

    // Simple grayscale or color image with chosen extras
    public static byte[] Simple(string sop, string modality, int w, int h, int samples, string photo, int alloc, int stored, byte[] pixels, Action<Writer> extra, string syntax = Explicit, bool packed = false, int frames = 1, byte[][] pieces = null)
    {
        var f = new Writer { Explicit = syntax != Implicit }; string series = sop + ".9"; Head(f, sop, series, 5, modality + " test", modality, 1); Ids(f, series, 5, 1);
        f.US(0x00280002, samples).T(0x00280004, "CS", photo); if (samples == 3) f.US(0x00280006, 0); if (frames > 1) f.T(0x00280008, "IS", frames.ToString()); f.US(0x00280010, h).US(0x00280011, w).US(0x00280100, alloc).US(0x00280101, stored).US(0x00280102, stored - 1).US(0x00280103, 0);
        if (extra != null) extra(f); if (packed) f.Pieces(pieces ?? new[] { pixels }); else f.Raw(0x7FE00010, "OW", pixels); return f.File(syntax);
    }

    public static byte[] Report()
    {
        var w = new Writer(); Head(w, Study + ".50", Study + ".51", 90, "Radiology report", "SR", 1); Ids(w, Study + ".51", 90, 1);
        Func<string, Writer> name = t => new Writer().T(0x00080100, "SH", "1").T(0x00080102, "SH", "99TEST").T(0x00080104, "LO", t);
        w.T(0x0040A040, "CS", "CONTAINER").SQ(0x0040A043, true, name("Chest CT report"));
        w.SQ(0x0040A730, false, new Writer().T(0x0040A040, "CS", "TEXT").SQ(0x0040A043, false, name("Findings")).T(0x0040A160, "UT", "Made-up test finding."), new Writer().T(0x0040A040, "CS", "NUM").SQ(0x0040A043, false, name("Diameter")).SQ(0x0040A300, false, new Writer().SQ(0x004008EA, false, name("mm")).T(0x0040A30A, "DS", "36")));
        return w.File(Explicit);
    }

    // One-page PDF drawn by hand
    public static byte[] Pdf()
    {
        var parts = new[] { "<</Type/Catalog/Pages 2 0 R>>", "<</Type/Pages/Kids[3 0 R]/Count 1>>", "<</Type/Page/Parent 2 0 R/MediaBox[0 0 400 300]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>", null, "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>" };
        string draw = "BT /F1 26 Tf 40 220 Td (Made-up referral letter) Tj ET 0.2 0.4 0.8 rg 40 60 320 90 re f"; parts[3] = "<</Length " + draw.Length + ">>stream\n" + draw + "\nendstream";
        var s = new StringBuilder("%PDF-1.4\n"); var at = new List<int>(); for (int i = 0; i < 5; i++) { at.Add(s.Length); s.Append(i + 1).Append(" 0 obj").Append(parts[i]).Append("endobj\n"); }
        int x = s.Length; s.Append("xref\n0 6\n0000000000 65535 f \n"); foreach (var a in at) s.Append(a.ToString("0000000000")).Append(" 00000 n \n"); s.Append("trailer<</Size 6/Root 1 0 R>>\nstartxref\n").Append(x).Append("\n%%EOF"); return Encoding.ASCII.GetBytes(s.ToString());
    }
}

// Test encoders, written from the standards
static class Encoders
{
    public static byte[] Rle(ushort[] p)
    {
        var parts = new List<byte[]>();
        for (int b = 1; b >= 0; b--)
        {
            var o = new List<byte>(); int i = 0; Func<int, byte> v = n => (byte)(p[n] >> (b * 8));
            while (i < p.Length) { int run = 1; while (i + run < p.Length && run < 128 && v(i + run) == v(i)) run++; if (run > 1) { o.Add((byte)(257 - run)); o.Add(v(i)); i += run; } else { int s = i; while (i < p.Length && i - s < 128 && (i + 1 >= p.Length || v(i) != v(i + 1))) i++; o.Add((byte)(i - s - 1)); for (int n = s; n < i; n++) o.Add(v(n)); } }
            if (o.Count % 2 == 1) o.Add(0); parts.Add(o.ToArray());
        }
        var head = new byte[64]; head[0] = 2; BitConverter.GetBytes(64).CopyTo(head, 4); BitConverter.GetBytes(64 + parts[0].Length).CopyTo(head, 8); return head.Concat(parts[0]).Concat(parts[1]).ToArray();
    }

    class Bits
    {
        public readonly List<byte> O = new List<byte>(); int cur, n; readonly bool ls; bool ff;
        public Bits(bool ls) { this.ls = ls; }
        public void Put(int v, int count) { for (int i = count - 1; i >= 0; i--) { cur = cur << 1 | (v >> i & 1); n++; if (n == (ls && ff ? 7 : 8)) Out(); } }
        void Out() { O.Add((byte)cur); ff = cur == 0xFF; if (ff && !ls) O.Add(0); cur = 0; n = 0; }
        public void End() { while (n > 0) Put(ls ? 0 : 1, 1); if (ls && ff) O.Add(0); }
    }

    static void Marker(List<byte> o, int m, params int[] body) { o.Add(0xFF); o.Add((byte)m); int len = body.Length + 2; o.Add((byte)(len >> 8)); o.Add((byte)len); o.AddRange(body.Select(b => (byte)b)); }

    // Lossless JPEG (T.81 annex H). All 17 difference sizes get 5-bit codes, except the last ones, to keep the table legal.
    public static byte[] Lossless(ushort[] p, int w, int h, int precision, int predictor, int restart = 0)
    {
        var o = new List<byte> { 0xFF, 0xD8 }; Marker(o, 0xC3, precision, h >> 8, h & 255, w >> 8, w & 255, 1, 1, 0x11, 0);
        var counts = new int[16]; counts[4] = 17; Marker(o, 0xC4, new[] { 0 }.Concat(counts).Concat(Enumerable.Range(0, 17)).ToArray());
        if (restart > 0) Marker(o, 0xDD, restart >> 8, restart & 255); Marker(o, 0xDA, 1, 1, 0, predictor, 0, 0);
        var bits = new Bits(false); int first = 0, rst = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int i = y * w + x; if (restart > 0 && i > 0 && i % restart == 0) { bits.End(); o.AddRange(bits.O); o.Add(0xFF); o.Add((byte)(0xD0 + rst++ % 8)); bits = new Bits(false); first = y; }
            int guess; if (y == first) guess = x == 0 ? 1 << (precision - 1) : p[i - 1]; else if (x == 0) guess = p[i - w]; else { int a = p[i - 1], b = p[i - w], c = p[i - w - 1]; guess = new[] { 0, a, b, c, a + b - c, a + ((b - c) >> 1), b + ((a - c) >> 1), (a + b) >> 1 }[predictor]; }
            int d = (short)(p[i] - guess), size = 0; if (d == -32768) { bits.Put(16, 5); continue; } while (Math.Abs(d) >> size > 0) size++; bits.Put(size, 5); if (size > 0) bits.Put(d < 0 ? d + (1 << size) - 1 : d, size);
        }
        bits.End(); o.AddRange(bits.O); o.Add(0xFF); o.Add(0xD9); return o.ToArray();
    }

    // JPEG-LS (T.87), lossless, one component
    public static byte[] JpegLs(ushort[] p, int w, int h, int precision)
    {
        var o = new List<byte> { 0xFF, 0xD8 }; Marker(o, 0xF7, precision, h >> 8, h & 255, w >> 8, w & 255, 1, 1, 0x11, 0); Marker(o, 0xDA, 1, 1, 0, 0, 0, 0);
        int max = (1 << precision) - 1, range = max + 1, qbpp = precision, limit = 2 * (precision + Math.Max(8, precision)), f = (Math.Min(max, 4095) + 128) >> 8, t1 = f + 2, t2 = f * 4 + 3, t3 = f * 17 + 4, a0 = Math.Max(2, (range + 32) / 64);
        var A = Enumerable.Repeat(a0, 367).ToArray(); var B = new int[367]; var C = new int[367]; var N = Enumerable.Repeat(1, 367).ToArray(); var Nn = new int[367]; int run = 0; int[] J = { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        var bits = new Bits(true);
        Action<int, int, int> golomb = (v, k, lim) => { if (v >> k < lim - qbpp - 1) { for (int i = v >> k; i > 0; i--) bits.Put(0, 1); bits.Put(1, 1); bits.Put(v & ((1 << k) - 1), k); } else { for (int i = lim - qbpp - 1; i > 0; i--) bits.Put(0, 1); bits.Put(1, 1); bits.Put(v - 1, qbpp); } };
        Func<int, int> quant = g => g <= -t3 ? -4 : g <= -t2 ? -3 : g <= -t1 ? -2 : g < 0 ? -1 : g == 0 ? 0 : g < t1 ? 1 : g < t2 ? 2 : g < t3 ? 3 : 4;
        Func<int, int> mod = e => { if (e < 0) e += range; if (e >= (range + 1) / 2) e -= range; return e; };
        Func<int, int, int> at = (x, y) => y < 0 ? 0 : x < 0 ? (y == 0 ? 0 : p[(y - 1) * w]) : x >= w ? p[y * w + w - 1] : p[y * w + x];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; )
        {
            int ra = at(x - 1, y), rb = at(x, y - 1), rd = at(x + 1, y - 1), rc = x == 0 ? (y < 2 ? 0 : p[(y - 2) * w]) : at(x - 1, y - 1), v = p[y * w + x];
            int q1 = quant(rd - rb), q2 = quant(rb - rc), q3 = quant(rc - ra);
            if (q1 == 0 && q2 == 0 && q3 == 0)
            {
                int n = 0; while (x + n < w && p[y * w + x + n] == ra) n++; bool eol = x + n == w; x += n;
                while (n >= 1 << J[run]) { bits.Put(1, 1); n -= 1 << J[run]; if (run < 31) run++; }
                if (eol) { if (n > 0) bits.Put(1, 1); continue; }
                bits.Put(0, 1); bits.Put(n, J[run]); ra = at(x - 1, y); rb = at(x, y - 1); v = p[y * w + x];
                int type = ra == rb ? 1 : 0, e = v - (type == 1 ? ra : rb); if (type == 0 && ra > rb) e = -e; e = mod(e);
                int q = 365 + type, temp = type == 0 ? A[365] : A[366] + (N[366] >> 1), k = 0; while (N[q] << k < temp) k++;
                int map = k == 0 && e > 0 && 2 * Nn[q] < N[q] ? 1 : e < 0 && 2 * Nn[q] >= N[q] ? 1 : e < 0 && k != 0 ? 1 : 0, m = 2 * Math.Abs(e) - type - map; golomb(m, k, limit - J[run] - 1);
                if (e < 0) Nn[q]++; A[q] += (m + 1 - type) >> 1; if (N[q] == 64) { A[q] >>= 1; N[q] >>= 1; Nn[q] >>= 1; } N[q]++; if (run > 0) run--; x++; continue;
            }
            int s = 1, c = q1 * 81 + q2 * 9 + q3; if (c < 0) { c = -c; s = -1; }
            int px = rc >= Math.Max(ra, rb) ? Math.Min(ra, rb) : rc <= Math.Min(ra, rb) ? Math.Max(ra, rb) : ra + rb - rc; px = Math.Max(0, Math.Min(max, px + s * C[c]));
            int err = mod(s * (v - px)), kk = 0; while (N[c] << kk < A[c]) kk++;
            golomb(kk == 0 && 2 * B[c] <= -N[c] ? (err >= 0 ? 2 * err + 1 : -2 * (err + 1)) : err >= 0 ? 2 * err : -2 * err - 1, kk, limit);
            B[c] += err; A[c] += Math.Abs(err); if (N[c] == 64) { A[c] >>= 1; B[c] >>= 1; N[c] >>= 1; } N[c]++;
            if (B[c] <= -N[c]) { B[c] += N[c]; if (C[c] > -128) C[c]--; if (B[c] <= -N[c]) B[c] = -N[c] + 1; } else if (B[c] > 0) { B[c] -= N[c]; if (C[c] < 127) C[c]++; if (B[c] > 0) B[c] = 0; }
            x++;
        }
        bits.End(); o.AddRange(bits.O); o.Add(0xFF); o.Add(0xD9); return o.ToArray();
    }

    // Lossy JPEG made by Windows, so the decoder is checked against someone else's encoder
    public static byte[] Windows(Bitmap b, long quality) { using (var m = new MemoryStream()) { var p = new EncoderParameters(1); p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality); b.Save(m, ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg"), p); return m.ToArray(); } }
}
