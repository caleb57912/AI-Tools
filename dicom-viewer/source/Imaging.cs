using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

struct Vec
{
    public double X, Y, Z;
    public Vec(double x, double y, double z) { X = x; Y = y; Z = z; }
    public static Vec operator +(Vec a, Vec b) { return new Vec(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
    public static Vec operator -(Vec a, Vec b) { return new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
    public static Vec operator *(Vec a, double s) { return new Vec(a.X * s, a.Y * s, a.Z * s); }
    public double Dot(Vec b) { return X * b.X + Y * b.Y + Z * b.Z; }
    public Vec Cross(Vec b) { return new Vec(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X); }
    public double Length { get { return Math.Sqrt(Dot(this)); } }

    // Patient directions: +X left, +Y posterior, +Z head
    public string Letters()
    {
        var parts = new[] { Tuple.Create(Math.Abs(X), X > 0 ? "L" : "R"), Tuple.Create(Math.Abs(Y), Y > 0 ? "P" : "A"), Tuple.Create(Math.Abs(Z), Z > 0 ? "H" : "F") };
        return string.Join("", parts.Where(p => p.Item1 > 0.25).OrderByDescending(p => p.Item1).Take(2).Select(p => p.Item2).ToArray());
    }
}

// Ultrasound images state their scale per region
class UsRegion { public int X0, Y0, X1, Y1; public double Dx, Dy; }

// One 2D image, ready to show and measure
class Frame
{
    public int W, H, Number = 1, Instance;
    public ushort[] Raw; public bool Signed;          // grayscale: stored values
    public int[] Rgb;                                 // color
    public double Slope = 1, Intercept; public double[] ModalityLut; public int ModalityFirst;
    public bool HasPlane; public Vec Origin, Row, Col; public string FrameOfRef = "";
    public double SpX, SpY; public string SpacingNote = "";   // mm per pixel; 0 when unknown
    public List<UsRegion> Regions = new List<UsRegion>();
    public double[] Centers = new double[0], Widths = new double[0]; public string VoiFunction = "";
    public byte[] VoiLut; public int VoiFirst;
    public bool Mono1, Lossy; public int Pad = NoPad, PadTo = NoPad; public const int NoPad = int.MinValue;
    public string Unit = "", Key = "", Modality = "", Details = "", Laterality = ""; public double Thickness;
    public string[] SideLetters;                      // from Patient Orientation, when there is no 3D position
    public bool[] Overlay;
    public Item Source;

    public Vec Normal { get { return Row.Cross(Col); } }
    public int Stored(int i) { return Signed ? (int)(short)Raw[i] : Raw[i]; }
    public double Value(int stored)
    {
        if (ModalityLut != null) return ModalityLut[Math.Max(0, Math.Min(ModalityLut.Length - 1, stored - ModalityFirst))];
        return stored * Slope + Intercept;
    }
    public bool IsPad(int stored) { return Pad != NoPad && (PadTo == NoPad ? stored == Pad : stored >= Math.Min(Pad, PadTo) && stored <= Math.Max(Pad, PadTo)); }
    // Pixel (x, y) with (0, 0) at the center of the first pixel
    public Vec Point(double x, double y) { return Origin + Row * (x * SpX) + Col * (y * SpY); }

    public void AutoWindow(out double center, out double width)
    {
        var values = new List<double>();
        int step = Math.Max(1, Raw.Length / 40000);
        for (int i = 0; i < Raw.Length; i += step) { int s = Stored(i); if (!IsPad(s)) values.Add(Value(s)); }
        if (values.Count == 0) { center = 0; width = 1; return; }
        values.Sort();
        double low = values[(int)(values.Count * 0.005)], high = values[(int)((values.Count - 1) * 0.995)];
        width = Math.Max(1e-6, high - low); center = (high + low) / 2;
        if (width < 1 && Slope >= 1) width = 1;
    }

    public void DefaultWindow(out double center, out double width)
    {
        if (Centers.Length > 0 && Widths.Length > 0 && Widths[0] > 0) { center = Centers[0]; width = Widths[0]; } else AutoWindow(out center, out width);
    }

    // Brightness for every possible stored value (DICOM PS3.3 C.11.2.1)
    public byte[] BuildLut(double center, double width, bool invert, bool useVoiLut)
    {
        var lut = new byte[65536];
        bool flip = invert != Mono1;
        for (int i = 0; i < 65536; i++)
        {
            int stored = Signed ? (short)i : i;
            double v = Value(stored), y;
            if (useVoiLut && VoiLut != null) y = VoiLut[Math.Max(0, Math.Min(VoiLut.Length - 1, (int)Math.Round(v) - VoiFirst))];
            else if (VoiFunction == "SIGMOID") y = 255 / (1 + Math.Exp(-4 * (v - center) / width));
            else if (VoiFunction == "LINEAR_EXACT") y = ((v - center) / width + 0.5) * 255;
            else if (width <= 1) y = v <= center - 0.5 ? 0 : 255;
            else y = ((v - (center - 0.5)) / (width - 1) + 0.5) * 255;
            int b = y <= 0 ? 0 : y >= 255 ? 255 : (int)(y + 0.5);
            lut[i] = IsPad(stored) ? (byte)0 : (byte)(flip ? 255 - b : b);
        }
        return lut;
    }

    public Bitmap Render(double center, double width, bool invert, bool useVoiLut, bool overlay, int[] colors = null)
    {
        var pixels = new int[W * H];
        if (Rgb != null) { if (invert) for (int i = 0; i < pixels.Length; i++) pixels[i] = Rgb[i] ^ 0xFFFFFF; else Array.Copy(Rgb, pixels, pixels.Length); }
        else
        {
            var lut = BuildLut(center, width, invert, useVoiLut);
            var gray = new int[256];
            for (int g = 0; g < 256; g++) gray[g] = colors != null ? colors[g] : unchecked((int)0xFF000000) | g << 16 | g << 8 | g;
            for (int i = 0; i < pixels.Length; i++) pixels[i] = gray[lut[Raw[i]]];
        }
        if (overlay && Overlay != null) for (int i = 0; i < pixels.Length; i++) if (Overlay[i]) pixels[i] = unchecked((int)0xFFFFE070);
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);   // rows are contiguous at 4 bytes per pixel
        bmp.UnlockBits(data);
        return bmp;
    }

    // Colors for the 256 brightness steps. Null means gray.
    public static int[] ColorMap(string name)
    {
        if (name != "Hot" && name != "Rainbow") return null; var map = new int[256];
        for (int i = 0; i < 256; i++)
        {
            double r, g, b;
            if (name == "Hot") { r = i * 3; g = i * 3 - 255; b = i * 3 - 510; }
            else { double t = i / 255.0 * 4; r = (t - 2) * 255; g = (t < 2 ? t : 4 - t) * 255; b = (t < 1 ? t : 2 - t) * 255; if (t > 3.5) g = b = (t - 3.5) * 510; }
            map[i] = unchecked((int)0xFF000000) | Clip(r) << 16 | Clip(g) << 8 | Clip(b);
        }
        return map;
    }
    static int Clip(double v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5); }
}

static class FrameReader
{
    public static string SyntaxName(string uid)
    {
        switch (uid)
        {
            case DicomFile.ImplicitLittle: case DicomFile.ExplicitLittle: case DicomFile.ExplicitBig: return "Uncompressed";
            case DicomFile.Deflated: return "Deflated";
            case "1.2.840.10008.1.2.5": return "RLE";
            case "1.2.840.10008.1.2.4.50": case "1.2.840.10008.1.2.4.51": return "JPEG";
            case "1.2.840.10008.1.2.4.57": case "1.2.840.10008.1.2.4.70": return "JPEG lossless";
            case "1.2.840.10008.1.2.4.80": case "1.2.840.10008.1.2.4.81": return "JPEG-LS";
            case "1.2.840.10008.1.2.4.90": case "1.2.840.10008.1.2.4.91": return "JPEG 2000";
            case "1.2.840.10008.1.2.4.201": case "1.2.840.10008.1.2.4.202": case "1.2.840.10008.1.2.4.203": return "High-throughput JPEG 2000";
        }
        return uid.StartsWith("1.2.840.10008.1.2.4.10") ? "MPEG video" : uid;
    }

    public static bool CanShow(string uid)
    {
        string n = SyntaxName(uid);
        return n == "Uncompressed" || n == "Deflated" || n == "RLE" || n == "JPEG" || n == "JPEG lossless" || n == "JPEG-LS" || n == "JPEG 2000";
    }

    public static List<Frame> Read(DicomFile file, Item source)
    {
        var d = file.Data;
        var pixel = d.Find(0x7FE00010);
        if (pixel == null) throw new DicomException("This file has no image in it.");
        if (!CanShow(file.Syntax)) throw new DicomException("This image is stored as " + SyntaxName(file.Syntax) + ", which this viewer can't show yet.");
        int w = d.Int(0x00280011, 0), h = d.Int(0x00280010, 0), samples = d.Int(0x00280002, 1), allocated = d.Int(0x00280100, 16), stored = d.Int(0x00280101, allocated), high = d.Int(0x00280102, stored - 1);
        int count = Math.Max(1, d.Int(0x00280008, 1));
        bool signed = d.Int(0x00280103, 0) == 1;
        string photo = d.First(0x00280004).ToUpperInvariant();
        if (w < 1 || h < 1 || w > 65535 || h > 65535 || (long)w * h > 200000000) throw new DicomException("The image size in this file is not valid.");
        if ((samples != 1 && samples != 3) || (allocated != 1 && allocated != 8 && allocated != 16) || stored < 1 || stored > allocated || high < stored - 1 || high >= allocated || (samples == 3 && allocated != 8))
            throw new DicomException("This image uses a pixel format this viewer can't show (" + samples + " x " + allocated + " bits).");
        // The data has to be there before memory is set aside for it
        if (pixel.Fragments == null)
        {
            double perPixel = photo == "YBR_FULL_422" ? 2 : samples * allocated / 8.0;
            if (pixel.Data.Length < Math.Floor(perPixel * w * h * count)) throw new DicomException("This image is cut short: some pixels are missing.");
        }
        else if (count > Math.Max(1, pixel.Fragments.Count - 1) && count > 1) throw new DicomException("This image is cut short: some frames are missing.");

        var frames = new Frame[count];
        var pieces = pixel.Fragments == null ? null : SplitFrames(pixel.Fragments, count);
        Exception failed = null;
        Parallel.For(0, count, n =>
        {
            try
            {
                var f = new Frame { W = w, H = h, Number = n + 1, Source = source };
                Pixels(file, f, pixel, pieces == null ? null : pieces[n], n, samples, allocated, stored, high, signed, photo);
                frames[n] = f;
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw failed is DicomException ? failed : new DicomException("The image data is damaged.");
        for (int n = 0; n < count; n++) { Describe(d, frames[n], n, samples == 1 && photo != "PALETTE COLOR"); if (SyntaxName(file.Syntax) == "JPEG") frames[n].Lossy = true; }   // this kind of JPEG always loses detail
        // Names each image for its measurements. The size is part of it, so they never land on a resized copy. Files without an image number are known by their pixels.
        string id = d.First(0x00080018); if (id == "") id = "pixels-" + Hash(pixel); foreach (var f in frames) f.Key = id + "@" + f.W + "x" + f.H + "#" + f.Number;
        Overlays(d, frames, allocated, stored, pixel);
        return frames.ToList();
    }

    static string Hash(Element pixel)
    {
        using (var h = new System.Security.Cryptography.SHA256CryptoServiceProvider())
        {
            foreach (var part in pixel.Fragments ?? new List<byte[]> { pixel.Data }) h.TransformBlock(part, 0, part.Length, null, 0);
            h.TransformFinalBlock(new byte[0], 0, 0); return BitConverter.ToString(h.Hash).Replace("-", "");
        }
    }

    // Compressed frames may be split into several pieces
    static List<byte[]> SplitFrames(List<byte[]> fragments, int count)
    {
        var pieces = fragments.Skip(1).ToList();
        if (count == 1) return new List<byte[]> { Join(pieces) };
        if (pieces.Count == count) return pieces;
        var result = new List<byte[]>();
        var table = fragments[0];
        if (table.Length == count * 4)
        {
            var starts = new HashSet<long>();
            for (int i = 0; i < count; i++) starts.Add(BitConverter.ToUInt32(table, i * 4));
            long offset = 0; var part = new List<byte[]>();
            foreach (var p in pieces)
            {
                if (starts.Contains(offset) && part.Count > 0) { result.Add(Join(part)); part.Clear(); }
                part.Add(p); offset += p.Length + 8;
            }
            result.Add(Join(part));
        }
        else
        {
            // No table: each frame begins with its own start marker
            var part = new List<byte[]>();
            foreach (var p in pieces)
            {
                if (p.Length > 2 && p[0] == 0xFF && (p[1] == 0xD8 || p[1] == 0x4F && p[2] == 0xFF) && part.Count > 0) { result.Add(Join(part)); part.Clear(); }
                part.Add(p);
            }
            result.Add(Join(part));
        }
        if (result.Count != count) throw new DicomException("This image is cut short: some frames are missing.");
        return result;
    }

    static byte[] Join(List<byte[]> parts)
    {
        if (parts.Count == 1) return parts[0];
        var all = new byte[parts.Sum(p => (long)p.Length)]; int at = 0;
        foreach (var p in parts) { Buffer.BlockCopy(p, 0, all, at, p.Length); at += p.Length; }
        return all;
    }

    static void Pixels(DicomFile file, Frame f, Element pixel, byte[] packed, int n, int samples, int allocated, int stored, int high, bool signed, string photo)
    {
        int size = f.W * f.H, shift = high - stored + 1;
        int mask = (1 << stored) - 1, sign = 1 << (stored - 1);
        int[][] planes = null;
        string kind = SyntaxName(file.Syntax);
        bool ybr = photo.StartsWith("YBR_FULL");

        if (kind == "JPEG" || kind == "JPEG lossless" || kind == "JPEG-LS" || kind == "JPEG 2000")
        {
            var image = kind == "JPEG 2000" ? Jpeg2000.Decode(packed, f.W, f.H) : kind == "JPEG-LS" ? JpegLs.Decode(packed, f.W, f.H) : Jpeg.Decode(packed, f.W, f.H);
            planes = image.Data;
            if (planes.Length != samples) throw new DicomException("The image data does not match its description.");
            if (samples == 3 && image.Precision != 8) throw new DicomException("This color format is not supported.");
            if (kind == "JPEG") { if (image.ColorIsRgb) ybr = false; else if (image.ColorIsYbr) ybr = true; }
            if (kind == "JPEG 2000") { if (image.ColorIsRgb) ybr = false; signed |= image.Signed; }   // the image itself knows whether it holds negative values
            shift = 0;
        }
        else
        {
            byte[] data; int from = 0; bool byPlane = file.Data.Int(0x00280006, 0) == 1;
            int bytes = allocated / 8;
            if (kind == "RLE") { if (allocated == 1) throw new DicomException("The image data does not match its description."); data = Rle.Decode(packed, size, samples, bytes); byPlane = true; }
            else data = pixel.Data;
            planes = new int[samples][];
            if (allocated == 1)
            {
                planes[0] = new int[size]; long first = (long)n * size;
                for (int i = 0; i < size; i++) { long bit = first + i; planes[0][i] = data[bit >> 3] >> (int)(bit & 7) & 1; }
            }
            else if (photo == "YBR_FULL_422" && kind != "RLE")
            {
                from = checked(n * size * 2);
                for (int c = 0; c < 3; c++) planes[c] = new int[size];
                for (int i = 0; i + 1 < size; i += 2)
                {
                    int o = from + i * 2;
                    planes[0][i] = data[o]; planes[0][i + 1] = data[o + 1];
                    planes[1][i] = planes[1][i + 1] = data[o + 2]; planes[2][i] = planes[2][i + 1] = data[o + 3];
                }
            }
            else
            {
                long start = kind == "RLE" ? 0 : (long)n * size * samples * bytes;
                for (int c = 0; c < samples; c++)
                {
                    var p = planes[c] = new int[size];
                    long at = start + (byPlane ? (long)c * size * bytes : c * bytes); int step = byPlane ? bytes : samples * bytes;
                    if (bytes == 2) for (int i = 0; i < size; i++, at += step) p[i] = data[at] | data[at + 1] << 8;
                    else for (int i = 0; i < size; i++, at += step) p[i] = data[at];
                }
            }
        }

        if (samples == 3)
        {
            f.Rgb = new int[size];
            for (int i = 0; i < size; i++)
            {
                double r = planes[0][i], g = planes[1][i], b = planes[2][i];
                if (ybr) { double y = r, cb = g - 128, cr = b - 128; r = y + 1.402 * cr; g = y - 0.344136 * cb - 0.714136 * cr; b = y + 1.772 * cb; }
                f.Rgb[i] = unchecked((int)0xFF000000) | Byte(r) << 16 | Byte(g) << 8 | Byte(b);
            }
            return;
        }
        if (photo == "PALETTE COLOR") { Palette(file.Data, f, planes[0], mask, shift, signed, sign); return; }

        f.Signed = signed;
        f.Raw = new ushort[size];
        for (int i = 0; i < size; i++)
        {
            int v = planes[0][i] >> shift & mask;
            if (signed && (v & sign) != 0) v -= mask + 1;
            f.Raw[i] = (ushort)v;
        }
        planes[0] = null;
    }

    static int Byte(double v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5); }

    static void Palette(Dataset d, Frame f, int[] index, int mask, int shift, bool signed, int sign)
    {
        var tables = new byte[3][]; int first = 0;
        for (uint c = 0; c < 3; c++)
        {
            var about = d.Numbers(0x00281101 + c); var e = d.Find(0x00281201 + c);
            if (about.Length < 3 || e == null || e.Data.Length == 0) throw new DicomException("The color table of this image is missing.");
            int entries = Entries(about); first = (int)about[1];
            if (signed && first > 32767) first -= 65536;
            bool wide = about[2] > 8 && e.Data.Length >= entries * 2;
            if (e.Data.Length < entries * (wide ? 2 : 1)) throw new DicomException("The color table of this image is damaged.");
            tables[c] = new byte[entries];
            for (int i = 0; i < entries; i++) tables[c][i] = wide ? e.Data[i * 2 + 1] : e.Data[i];
        }
        f.Rgb = new int[index.Length];
        for (int i = 0; i < index.Length; i++)
        {
            int v = index[i] >> shift & mask;
            if (signed && (v & sign) != 0) v -= mask + 1;
            v = Math.Max(0, v - first);
            f.Rgb[i] = unchecked((int)0xFF000000) | tables[0][Math.Min(v, tables[0].Length - 1)] << 16 | tables[1][Math.Min(v, tables[1].Length - 1)] << 8 | tables[2][Math.Min(v, tables[2].Length - 1)];
        }
    }

    // Newer multi-frame files keep position and scaling per frame; look there first, then in the main data
    static Dataset Group(Dataset d, int n, uint sequence)
    {
        var per = d.Sequence(0x52009230);
        var found = n < per.Count ? per[n].FirstItem(sequence) : null;
        if (found != null) return found;
        var shared = d.FirstItem(0x52009229);
        return shared == null ? null : shared.FirstItem(sequence);
    }

    static double[] From(Dataset group, Dataset d, uint tag) { var v = group == null ? new double[0] : group.Numbers(tag); return v.Length > 0 ? v : d.Numbers(tag); }

    static void Describe(Dataset d, Frame f, int n, bool gray)
    {
        f.Modality = d.First(0x00080060); f.Instance = d.Int(0x00200013, 0); f.FrameOfRef = d.First(0x00200052);
        f.Laterality = d.First(0x00200062); if (f.Laterality == "") f.Laterality = d.First(0x00200060);
        f.Lossy = d.First(0x00282110) == "01" || d.First(0x00282110) == "1";
        Dataset measures = Group(d, n, 0x00289110), position = Group(d, n, 0x00209113), orientation = Group(d, n, 0x00209116), scaling = Group(d, n, 0x00289145), voi = Group(d, n, 0x00289132);

        var spacing = From(measures, d, 0x00280030); bool atDetector = false;
        if (spacing.Length < 2)
        {
            spacing = d.Numbers(0x00181164);
            if (spacing.Length >= 2)
            {
                double magnified = d.Number(0x00181114, 0);
                f.SpacingNote = "at detector";
                if (magnified > 1 && magnified < 10) { spacing = spacing.Select(s => s / magnified).ToArray(); f.SpacingNote = "corrected for magnification"; }
            }
        }
        else
        {
            string how = d.First(0x00280A02); var detector = d.Numbers(0x00181164);
            if (how == "FIDUCIAL") f.SpacingNote = "calibrated"; else if (how == "GEOMETRY") f.SpacingNote = "corrected for magnification";
            else atDetector = detector.Length >= 2 && Math.Abs(detector[0] - spacing[0]) < 1e-6 && Math.Abs(detector[1] - spacing[1]) < 1e-6;   // the same numbers twice mean nothing was corrected (PS3.3 10.7.1.3)
        }
        if (spacing.Length >= 2 && spacing[0] > 0 && spacing[1] > 0) { f.SpY = spacing[0]; f.SpX = spacing[1]; }
        f.Thickness = From(measures, d, 0x00180050).FirstOrDefault();

        double[] at = From(position, d, 0x00200032), dirs = From(orientation, d, 0x00200037);
        if (at.Length >= 3 && dirs.Length >= 6 && f.SpX > 0 && f.SpacingNote != "at detector")
        {
            Vec row = new Vec(dirs[0], dirs[1], dirs[2]), col = new Vec(dirs[3], dirs[4], dirs[5]);
            if (Math.Abs(row.Length - 1) < 0.01 && Math.Abs(col.Length - 1) < 0.01 && Math.Abs(row.Dot(col)) < 0.01)
            {
                f.HasPlane = true; f.Origin = new Vec(at[0], at[1], at[2]);
                f.Row = row * (1 / row.Length); f.Col = col * (1 / col.Length);
            }
        }
        if (atDetector && !f.HasPlane) f.SpacingNote = "at detector";
        if (!f.HasPlane) { var sides = d.Text(0x00200020).Split('\\'); if (sides.Length == 2 && sides[0].Trim() != "" && sides[1].Trim() != "") f.SideLetters = sides.Select(s => s.Trim()).ToArray(); }

        foreach (var r in d.Sequence(0x00186011))
        {
            // Unit 3 is centimeters. Regions with a time or velocity axis are skipped.
            if (r.Int(0x00186024, 0) != 3 || r.Int(0x00186026, 0) != 3) continue;
            var region = new UsRegion { X0 = r.Int(0x00186018, 0), Y0 = r.Int(0x0018601A, 0), X1 = r.Int(0x0018601C, 0), Y1 = r.Int(0x0018601E, 0), Dx = Math.Abs(r.Number(0x0018602C, 0)) * 10, Dy = Math.Abs(r.Number(0x0018602E, 0)) * 10 };
            if (region.Dx > 0 && region.Dy > 0) f.Regions.Add(region);
        }

        var time = d.First(0x00080032); var parts = new List<string>();
        if (d.First(0x00180060) != "") parts.Add(d.First(0x00180060) + " kVp");
        if (d.First(0x00181151) != "") parts.Add(d.First(0x00181151) + " mA");
        if (d.First(0x00180080) != "") parts.Add("TR " + d.First(0x00180080));
        if (d.First(0x00180081) != "") parts.Add("TE " + d.First(0x00180081));
        if (d.First(0x00180010) != "") parts.Add("+C");
        if (d.First(0x00185101) != "") parts.Add(d.First(0x00185101));
        f.Details = string.Join("  ", parts.ToArray());
        if (!gray) return;

        f.Mono1 = d.First(0x00280004) == "MONOCHROME1";
        var slope = From(scaling, d, 0x00281053); var offset = From(scaling, d, 0x00281052);
        if (slope.Length > 0 && slope[0] != 0) f.Slope = slope[0];
        if (offset.Length > 0) f.Intercept = offset[0];
        string type = scaling != null ? scaling.First(0x00281054) : ""; if (type == "") type = d.First(0x00281054);
        f.Unit = type == "HU" || (f.Modality == "CT" && type == "" && !d.Text(0x00080008).Contains("LOCALIZER") && offset.Length > 0) ? "HU" : type == "US" ? "" : type;
        if (f.Unit == "" && f.Modality == "PT") f.Unit = d.First(0x00541001);
        var modality = d.FirstItem(0x00283000);
        if (modality != null)
        {
            int first; var table = Table(modality, f.Signed, out first);
            if (table != null) { f.ModalityLut = table; f.ModalityFirst = first; f.Slope = 1; f.Intercept = 0; }
        }
        f.Centers = From(voi, d, 0x00281050); f.Widths = From(voi, d, 0x00281051);
        double suv = f.Unit == "BQML" && f.Modality == "PT" && f.ModalityLut == null ? SuvFactor(d) : 0;
        if (suv > 0) { f.Slope *= suv; f.Intercept *= suv; f.Unit = "SUV"; f.Centers = f.Centers.Select(v => v * suv).ToArray(); f.Widths = f.Widths.Select(v => v * suv).ToArray(); }
        f.VoiFunction = voi != null && voi.First(0x00281056) != "" ? voi.First(0x00281056) : d.First(0x00281056);
        var lut = d.FirstItem(0x00283010);
        if (lut != null)
        {
            int first; var table = Table(lut, f.Signed || f.Intercept < 0, out first);   // the table works on real values, which can be negative when the stored ones are not
            if (table != null)
            {
                var about = lut.Numbers(0x00283002);
                double top = Math.Pow(2, about[2] >= 8 && about[2] <= 16 ? about[2] : 16) - 1;
                f.VoiLut = table.Select(v => (byte)Math.Min(255, v / top * 255 + 0.5)).ToArray(); f.VoiFirst = first;
            }
        }
        if (d.Has(0x00280120)) { f.Pad = PadValue(d, 0x00280120, f.Signed); if (d.Has(0x00280121)) f.PadTo = PadValue(d, 0x00280121, f.Signed); }
    }

    // Turns PET activity (Bq/ml) into SUV by body weight, or 0 when the file lacks something that is needed.
    // Follows the QIBA method: the dose is decay corrected to the start of the scan, which is what the pixels are corrected to.
    public static double SuvFactor(Dataset d)
    {
        var dose = d.FirstItem(0x00540016); double weight = d.Number(0x00101030, 0); if (dose == null || weight <= 0) return 0;
        string corrected = d.Text(0x00280051), basis = d.First(0x00541102); if (!corrected.Contains("ATTN") || !corrected.Contains("DECY") && !corrected.Contains("DECAY")) return 0;   // the standard spelling is DECY
        double given = dose.Number(0x00181074, 0), half = dose.Number(0x00181075, 0); if (given <= 0) return 0;
        if (basis == "ADMIN") return weight * 1000 / given; if (basis != "START" || half <= 0) return 0;
        DateTime scan = Moment(d.First(0x00080021) + d.First(0x00080031)), taken = Moment(d.First(0x00080022) + d.First(0x00080032)), start = Moment(dose.First(0x00181078)); if (start == DateTime.MinValue) start = Moment(d.First(0x00080021) + dose.First(0x00181072));
        if (scan == DateTime.MinValue || start == DateTime.MinValue || taken == DateTime.MinValue || scan > taken) return 0;   // a series time after the images were taken is from later processing
        double seconds = (scan - start).TotalSeconds; return seconds < 0 || seconds > 86400 ? 0 : weight * 1000 / (given * Math.Pow(2, -seconds / half));
    }

    static DateTime Moment(string t)
    {
        DateTime r; t = t.Replace(":", ""); int zone = t.IndexOfAny(new[] { '+', '-' }); if (zone > 0) t = t.Substring(0, zone); int dot = t.IndexOf('.'); if (dot > 0) t = t.Substring(0, dot);
        return DateTime.TryParseExact(t, new[] { "yyyyMMddHHmmss", "yyyyMMddHHmm" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out r) ? r : DateTime.MinValue;
    }

    static int PadValue(Dataset d, uint tag, bool signed) { int v = d.Int(tag, -1); return signed && v > 32767 ? v - 65536 : v; }

    // A table with 65536 entries says 0. Some files store the count as a signed number, so large ones look negative.
    static int Entries(double[] about) { int n = (int)about[0] & 0xFFFF; return n == 0 ? 65536 : n; }

    static double[] Table(Dataset lut, bool signed, out int first)
    {
        first = 0;
        var about = lut.Numbers(0x00283002); var e = lut.Find(0x00283006);
        if (about.Length < 3 || e == null) return null;
        int entries = Entries(about);
        first = (int)about[1]; if (signed && first > 32767) first -= 65536;
        if (e.Data.Length >= entries * 2) return Enumerable.Range(0, entries).Select(i => (double)BitConverter.ToUInt16(e.Data, i * 2)).ToArray();
        return e.Data.Length >= entries ? Enumerable.Range(0, entries).Select(i => (double)e.Data[i]).ToArray() : null;
    }

    // Graphics drawn on the image by the scanner
    static void Overlays(Dataset d, Frame[] frames, int allocated, int stored, Element pixel)
    {
        for (uint g = 0x6000; g <= 0x601E; g += 2)
        {
            uint t = g << 16; var e = d.Find(t | 0x3000);
            int rows = d.Int(t | 0x10, 0), cols = d.Int(t | 0x11, 0);
            if (e == null || e.Data.Length == 0 || rows < 1 || cols < 1) continue;
            var origin = d.Numbers(t | 0x50); int oy = origin.Length > 1 ? (int)origin[0] - 1 : 0, ox = origin.Length > 1 ? (int)origin[1] - 1 : 0;
            int count = Math.Max(1, d.Int(t | 0x15, 1)), begin = Math.Max(1, d.Int(t | 0x51, 1)) - 1; bool every = count == 1 && !(d.Has(t | 0x15) && d.Has(t | 0x51));   // one layer for all frames, or layers for some of them
            for (int n = 0; n < frames.Length; n++)
            {
                if (!every && (n < begin || n - begin >= count)) continue;
                long start = every ? 0 : (long)(n - begin) * rows * cols;
                if ((start + (long)rows * cols + 7) / 8 > e.Data.Length) break;
                var f = frames[n]; if (f.Overlay == null) f.Overlay = new bool[f.W * f.H];
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < cols; x++)
                    {
                        long bit = start + (long)y * cols + x; int px = x + ox, py = y + oy;
                        if ((e.Data[bit >> 3] >> (int)(bit & 7) & 1) == 1 && px >= 0 && py >= 0 && px < f.W && py < f.H) f.Overlay[py * f.W + px] = true;
                    }
            }
        }
    }
}

// An ordered set of frames that a viewport scrolls through
abstract class Stack
{
    public string Title = "", SeriesUid = "", StudyUid = "", Note = "";
    public Item Info; public double Rate = 10;   // images per second for cine
    public abstract int Count { get; }
    public abstract Frame this[int i] { get; }
}

class SeriesStack : Stack
{
    public readonly List<Frame> Frames; public readonly bool IsVolume;
    public override int Count { get { return Frames.Count; } }
    public override Frame this[int i] { get { return Frames[i]; } }

    public SeriesStack(List<Frame> frames)
    {
        Frames = frames.OrderBy(f => f.Instance).ThenBy(f => f.Number).ToList();
        if (Frames.Count < 2 || !Frames.All(f => f.HasPlane)) return;
        Vec normal = Frames[0].Normal;
        if (!Frames.All(f => f.Normal.Dot(normal) > 0.9999)) return;
        var depth = Frames.Select(f => f.Origin.Dot(normal)).ToList();
        var sorted = depth.OrderBy(z => z).ToList();
        for (int i = 1; i < sorted.Count; i++) if (sorted[i] - sorted[i - 1] < 0.001) return;   // several images at one position, such as a contrast or time series
        // Sort by position, but keep the direction the scanner numbered them in
        bool down = depth[0] > depth[depth.Count - 1];
        Frames = Frames.OrderBy(f => f.Origin.Dot(normal) * (down ? -1 : 1)).ToList();
        var a = Frames[0];
        IsVolume = Frames.Count >= 3 && Frames.All(f => f.Raw != null && f.W == a.W && f.H == a.H && Math.Abs(f.SpX - a.SpX) < 0.001 && Math.Abs(f.SpY - a.SpY) < 0.001);
    }

    // Why this series can't be rebuilt in other planes; empty when it can
    public string VolumeProblem()
    {
        if (!IsVolume) return "This series can't be rebuilt in other planes. That needs at least 3 parallel grayscale slices with one image per position.";
        Vec first = Frames[0].Origin, last = Frames[Count - 1].Origin, path = last - first;
        if (Math.Abs(path.Dot(Frames[0].Normal)) / path.Length < Math.Cos(1 * Math.PI / 180)) return "This series was scanned at a tilt, so rebuilding it in other planes would distort it.";
        if (UnevenGap() > 0.5) return "Slices are missing or unevenly spaced, so rebuilding other planes would be misleading.";
        return "";
    }

    // Largest difference from the usual slice gap, as a fraction of it
    public double UnevenGap()
    {
        var n = Frames[0].Normal; var gaps = new List<double>();
        for (int i = 1; i < Count; i++) gaps.Add(Math.Abs((Frames[i].Origin - Frames[i - 1].Origin).Dot(n)));
        double usual = gaps.OrderBy(g => g).ElementAt(gaps.Count / 2);
        return gaps.Max(g => Math.Abs(g - usual)) / usual;
    }
}

// A series rebuilt in another plane, with optional thick slabs (average, maximum or minimum)
class MprStack : Stack
{
    class Axis { public int Which, Count; public double Step; public Vec Dir; public bool Reverse; }

    readonly List<Frame> f; readonly int nx, ny; readonly double[] depth; readonly Vec normal; readonly double outSlope, outIntercept; readonly bool sameScale;
    readonly Axis fixedAxis, across, down; readonly double slab; readonly string mode; readonly double slabStep;
    readonly Dictionary<int, Frame> made = new Dictionary<int, Frame>(); readonly Queue<int> order = new Queue<int>();
    public readonly SeriesStack Source; public readonly string Plane;

    public static readonly string[] Planes = { "Axial", "Coronal", "Sagittal" };
    static readonly Vec[] Normals = { new Vec(0, 0, 1), new Vec(0, 1, 0), new Vec(1, 0, 0) }, Rows = { new Vec(1, 0, 0), new Vec(1, 0, 0), new Vec(0, 1, 0) }, Cols = { new Vec(0, 1, 0), new Vec(0, 0, -1), new Vec(0, 0, -1) };

    public MprStack(SeriesStack s, string plane, double slabMm, string slabMode)
    {
        Source = s; Plane = plane; slab = slabMm; mode = slabMode; f = s.Frames;
        var a = f[0]; nx = a.W; ny = a.H; normal = a.Normal;
        bool ascending = (f[f.Count - 1].Origin - a.Origin).Dot(normal) > 0;
        if (!ascending) f = Enumerable.Reverse(f).ToList();
        a = f[0];
        depth = f.Select(x => (x.Origin - a.Origin).Dot(normal)).ToArray();
        sameScale = f.All(x => x.Slope == a.Slope && x.Intercept == a.Intercept && x.ModalityLut == null && x.Signed == a.Signed);
        if (sameScale) { outSlope = a.Slope; outIntercept = a.Intercept; }
        else
        {
            double most = 1e-9;
            foreach (var x in f) for (int i = 0; i < x.Raw.Length; i++) most = Math.Max(most, Math.Abs(x.Value(x.Stored(i))));
            outSlope = most / 32767;
        }
        double thin = Math.Min(a.SpX, a.SpY), length = depth[depth.Length - 1];
        var axes = new[]
        {
            new Axis { Which = 0, Count = nx, Step = a.SpX, Dir = a.Row }, new Axis { Which = 1, Count = ny, Step = a.SpY, Dir = a.Col },
            new Axis { Which = 2, Count = Math.Max(2, Math.Min(8192, (int)Math.Round(length / thin) + 1)), Step = thin, Dir = normal }
        };
        int p = Array.IndexOf(Planes, plane);
        fixedAxis = axes.OrderByDescending(x => Math.Abs(x.Dir.Dot(Normals[p]))).First();
        var rest = axes.Where(x => x != fixedAxis).ToArray();
        across = Math.Abs(rest[0].Dir.Dot(Rows[p])) >= Math.Abs(rest[1].Dir.Dot(Rows[p])) ? rest[0] : rest[1];
        down = across == rest[0] ? rest[1] : rest[0];
        across.Reverse = across.Dir.Dot(Rows[p]) < 0; down.Reverse = down.Dir.Dot(Cols[p]) < 0;
        slabStep = fixedAxis.Which == 2 ? Math.Max(thin, length / (depth.Length - 1)) : fixedAxis.Step;
        SeriesUid = s.SeriesUid; StudyUid = s.StudyUid; Info = s.Info;
        Title = plane + " MPR" + (slab > 0 ? "  " + slab + " mm " + mode : "");
        Note = "Reconstructed" + (s.UnevenGap() > 0.05 ? " (uneven slice spacing)" : "");
    }

    public override int Count { get { return fixedAxis.Which == 2 ? depth.Length : fixedAxis.Count; } }

    public override Frame this[int i]
    {
        get
        {
            Frame x;
            lock (made) if (made.TryGetValue(i, out x)) return x;
            x = Make(i);
            lock (made)
            {
                made[i] = x; order.Enqueue(i);
                if (order.Count > 24) { int old = order.Dequeue(); if (old != i) made.Remove(old); }
            }
            return x;
        }
    }

    double RealAt(int slice, int o) { var s = f[slice]; return sameScale ? s.Stored(o) : s.Value(s.Stored(o)); }

    Frame Make(int index)
    {
        int w = across.Count, h = down.Count;
        var a = f[0];
        var result = new Frame { W = w, H = h, Raw = new ushort[w * h], Signed = !sameScale || a.Signed, Slope = outSlope, Intercept = outIntercept, SpX = across.Step, SpY = down.Step, HasPlane = true, FrameOfRef = a.FrameOfRef,
            Modality = a.Modality, Unit = a.Unit, Mono1 = a.Mono1, Centers = a.Centers, Widths = a.Widths, VoiFunction = a.VoiFunction, Lossy = a.Lossy, Source = a.Source, Thickness = slab, Instance = index + 1,
            Key = "mpr:" + a.Key + "|" + f[f.Count - 1].Key + "|" + f.Count + "|" + Plane + index, Row = across.Dir * (across.Reverse ? -1 : 1), Col = down.Dir * (down.Reverse ? -1 : 1) };

        // Which slices of the fixed axis go into this image
        int reach = slab > 0 ? (int)Math.Floor(slab / slabStep / 2) : 0;
        int from = Math.Max(0, index - reach), to = Math.Min(Count - 1, index + reach);
        double fixedMm = fixedAxis.Which == 2 ? depth[index] : index * fixedAxis.Step;
        result.Origin = a.Origin + fixedAxis.Dir * fixedMm + across.Dir * (across.Reverse ? (w - 1) * across.Step : 0) + down.Dir * (down.Reverse ? (h - 1) * down.Step : 0);

        // For rows or columns that run between slices: the slice below and how far to the next one
        int[] below = null; double[] part = null;
        var depthAxis = across.Which == 2 ? across : down.Which == 2 ? down : null;
        if (depthAxis != null)
        {
            below = new int[depthAxis.Count]; part = new double[depthAxis.Count];
            for (int i = 0, k = 0; i < depthAxis.Count; i++)
            {
                double mm = Math.Min(i * depthAxis.Step, depth[depth.Length - 1]);
                while (k < depth.Length - 2 && depth[k + 1] < mm) k++;
                below[i] = k; part[i] = Math.Max(0, Math.Min(1, (mm - depth[k]) / (depth[k + 1] - depth[k])));
            }
        }
        Parallel.For(0, h, y =>
        {
            var at = new int[3];
            at[down.Which] = down.Reverse ? h - 1 - y : y;
            for (int x = 0; x < w; x++)
            {
                at[across.Which] = across.Reverse ? w - 1 - x : x;
                double total = 0, best = mode == "MinIP" ? double.MaxValue : double.MinValue;
                for (int s = from; s <= to; s++)
                {
                    at[fixedAxis.Which] = s;
                    int o = at[1] * nx + at[0]; double v;
                    if (below == null) v = RealAt(at[2], o);
                    else { int k = below[at[2]]; double t = part[at[2]]; v = RealAt(k, o); if (t > 0) v += (RealAt(k + 1, o) - v) * t; }
                    total += v;
                    if (mode == "MinIP" ? v < best : v > best) best = v;
                }
                double value = from == to || mode == "Average" ? total / (to - from + 1) : best;
                result.Raw[y * w + x] = (ushort)(int)Math.Round(sameScale ? value : value / outSlope);
            }
        });
        return result;
    }

    // The image in this plane that passes closest to a point
    public static int Nearest(Stack s, Vec point)
    {
        int best = -1; double least = double.MaxValue;
        var m = s as MprStack;
        if (m != null)
        {
            double mm = (point - m.f[0].Origin).Dot(m.fixedAxis.Dir);
            if (m.fixedAxis.Which != 2) { int i = (int)Math.Round(mm / m.fixedAxis.Step); return i < 0 || i >= m.Count ? -1 : i; }
            for (int i = 0; i < m.depth.Length; i++) if (Math.Abs(m.depth[i] - mm) < least) { least = Math.Abs(m.depth[i] - mm); best = i; }
            return least > m.slabStep * 2 ? -1 : best;
        }
        for (int i = 0; i < s.Count; i++)
        {
            var x = s[i]; if (!x.HasPlane) return -1;
            double away = Math.Abs((point - x.Origin).Dot(x.Normal));
            if (away < least) { least = away; best = i; }
        }
        return best >= 0 && least > Math.Max(5, s[best].Thickness * 2) ? -1 : best;
    }
}
