using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Usage: Tests.exe <new work folder> [opening | images | damaged | windows] [visible]
// Windows are tested on a separate invisible desktop, so nothing appears on the screen, unless "visible" is given.
static partial class Tests
{
    static int passed, failed; static string work;
    static void Ok(string name, bool good, string more = "") { lock (work) { if (good) passed++; else failed++; } Console.WriteLine((good ? "PASS  " : "FAIL  ") + name + (good || more == "" ? "" : "   -> " + more)); }
    static void Near(string name, double got, double want, double off) { Ok(name + " (" + got.ToString("0.###") + ", expected " + want.ToString("0.###") + ")", Math.Abs(got - want) <= off); }
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } catch (Exception e) { Console.WriteLine("      threw " + e.GetType().Name + ": " + e.Message); return false; } }
    static void Part(string name, Action a) { Console.WriteLine("\n== " + name); try { a(); } catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + " stopped: " + e); } }
    static byte[] Hex(string s) { return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray(); }

    static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "practice") { PracticeScans.Make(args[1], args[2]); return 0; }
        work = Path.GetFullPath(args.Length > 0 ? args[0] : "test-output"); if (Directory.Exists(work)) { Console.WriteLine("Choose a folder that doesn't exist yet: " + work); return 2; }
        if (args.Contains("ui")) { Directory.CreateDirectory(work); var t = new Thread(() => Part("Windows", Ui)); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); Console.WriteLine(passed + " passed, " + failed + " failed"); Console.Out.Flush(); Environment.Exit(failed); }
        Directory.CreateDirectory(work); Console.WriteLine(Environment.MachineName + "  " + Environment.OSVersion + "  " + Theme.AppName + " " + Theme.Version);
        // Groups don't depend on each other, so they can run at the same time in different folders
        string only = args.Length > 1 && args[1] != "visible" ? args[1] : "all"; Func<string, bool> run = g => only == "all" || only == g;
        if (run("opening")) { Part("Opening", Opening); Part("Saved measurements", Saving); }
        if (run("images")) { Part("DICOM reading", Reading); Part("Compressed images", Codecs); Part("JPEG 2000", Wavelets); Part("JPEG and JPEG-LS from other software", EdgeCodecs); Part("Picture and measurements", Pictures); Part("PET, colors, scale and cine", Extras); Part("MPR", MprTests); Part("Less common text", EdgeText); Part("Less common endings", EdgeEndings); Part("Less common pixels", EdgePixels); Part("Less common values", EdgeValues); Part("Drawing by clicking", EdgeMouse); }
        if (run("damaged")) Part("Damaged files", Fuzz);
        if (run("windows")) { Console.Out.Flush(); int bad = RunWindows(args.Contains("visible")); if (bad != 0) failed += Math.Max(1, bad); }
        Console.WriteLine("\n" + passed + " passed in this part, " + failed + " failed in total"); return failed == 0 ? 0 : 1;
    }

    static string Save(string name, byte[] data) { string p = Path.Combine(work, name); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, data); return p; }

    static Frame One(byte[] file) { return FrameReader.Read(DicomFile.Read(file), null)[0]; }

    static void Reading()
    {
        var want = Samples.Slice(20);
        foreach (var s in new[] { Samples.Implicit, Samples.Explicit, Samples.Big, Samples.Deflate }) { var f = One(Samples.Ct(20, s)); Ok("Reads " + s + " exactly", f.Raw.SequenceEqual(want) && f.HasPlane && f.SpX == 1.5 && f.Slope == 1 && f.Intercept == -1024 && f.Unit == "HU"); }
        var bare = Samples.Ct(20, Samples.Implicit); var noHead = bare.Skip(132 + 12 + 14 + 8 + 18).ToArray(); int at = 132; while (!(bare[at] == 8 && bare[at + 1] == 0 && bare[at + 2] == 5 && bare[at + 3] == 0)) at++; noHead = bare.Skip(at).ToArray(); Ok("Reads old files without a header", One(noHead).Raw.SequenceEqual(want));
        var item = new Item(); DicomFile.Read(Samples.Ct(20, Samples.Explicit)).Describe(item); Ok("Finds patient and study details", item.Patient == "TESTPATIENT, ALEX" && item.PatientId == Samples.Id && item.StudyDate == "2026-02-14" && item.Birth == "1970-01-02" && item.InstanceNumber == 21 && item.Frames == 1, item.Patient + item.StudyDate);
        Ok("Report text", Report.FromDicom(DicomFile.Read(Samples.Report())).Contains("Findings: Made-up test finding.") && Report.FromDicom(DicomFile.Read(Samples.Report())).Contains("Diameter: 36 mm"), Report.FromDicom(DicomFile.Read(Samples.Report())));
        Ok("Not fooled by other files", Throws<DicomException>(() => DicomFile.Read(Encoding.ASCII.GetBytes(new string('x', 500)))) && !DicomFile.LooksLikeDicom(Encoding.ASCII.GetBytes("%PDF-1.4 something longer"), 24));
        var d = new Dataset(); d.Charset = DicomText.Charsets("ISO_IR 192"); d.Elements[0x00100010] = new Element { Tag = 0x00100010, VR = "PN", Data = Encoding.UTF8.GetBytes("Müller^Zoë") }; Ok("Accents in names (UTF-8)", DicomText.Name(d.Text(0x00100010)) == "Müller, Zoë"); d.Charset = DicomText.Charsets("ISO_IR 144"); d.Elements[0x00100010].Data = Encoding.GetEncoding("iso-8859-5").GetBytes("Люкceмбypг"); Ok("Cyrillic names", d.Text(0x00100010) == "Люкceмбypг");
        d.Charset = DicomText.Charsets("\\ISO 2022 IR 87"); d.Elements[0x00100010].Data = Encoding.GetEncoding("iso-2022-jp").GetBytes("山田"); Ok("Japanese names", d.Text(0x00100010) == "山田", d.Text(0x00100010));
        Ok("High-throughput JPEG 2000 gives a clear message", Throws<DicomException>(() => One(Samples.Simple("1.2.3", "CT", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[20], null, "1.2.840.10008.1.2.4.201", true))));
    }

    static void Codecs()
    {
        var want = Samples.Slice(20); foreach (var s in new[] { Samples.RleUid, Samples.Lossless, Samples.Ls }) Ok("Reads " + FrameReader.SyntaxName(s) + " exactly", One(Samples.Ct(20, s)).Raw.SequenceEqual(want));
        var rnd = new Random(3); var noise = Enumerable.Range(0, 61 * 47).Select(i => (ushort)rnd.Next(65536)).ToArray(); var ramp = Enumerable.Range(0, 61 * 47).Select(i => (ushort)(i * 9 + rnd.Next(5))).ToArray();
        for (int p = 1; p <= 7; p++) Ok("Lossless JPEG predictor " + p + ", 16 bit", Jpeg.Decode(Encoders.Lossless(noise, 61, 47, 16, p), 61, 47).Data[0].SequenceEqual(noise.Select(x => (int)x)) && Jpeg.Decode(Encoders.Lossless(ramp, 61, 47, 16, p), 61, 47).Data[0].SequenceEqual(ramp.Select(x => (int)x)));
        Ok("Lossless JPEG with restart markers", Jpeg.Decode(Encoders.Lossless(ramp, 61, 47, 16, 4, 61 * 5), 61, 47).Data[0].SequenceEqual(ramp.Select(x => (int)x)));
        // Example from annex H.3 of the JPEG-LS standard
        var sample = Hex("FFD8FFF7000B0800040004010111" + "00" + "FFDA0008010100000000" + "C000006C80208E01C00000574000006EE600000 1BC18000005D800009160FFD9".Replace(" ", "")); var expect = new[] { 0, 0, 90, 74, 68, 50, 43, 205, 64, 145, 145, 145, 100, 145, 145, 145 }; int[] got = null; try { got = JpegLs.Decode(sample, 4, 4).Data[0]; } catch (DicomException e) { Console.WriteLine("      " + e.Message); } Ok("JPEG-LS matches the example in the standard", got != null && got.SequenceEqual(expect), got == null ? "" : string.Join(" ", got.Select(x => x.ToString()).ToArray()));
        foreach (int bits in new[] { 8, 12, 16 }) { var n = noise.Select(x => (ushort)(x >> (16 - bits))).ToArray(); var r = ramp.Select(x => (ushort)(x >> (16 - bits))).ToArray(); Ok("JPEG-LS " + bits + " bit, noise and smooth", JpegLs.Decode(Encoders.JpegLs(n, 61, 47, bits), 61, 47).Data[0].SequenceEqual(n.Select(x => (int)x)) && JpegLs.Decode(Encoders.JpegLs(r, 61, 47, bits), 61, 47).Data[0].SequenceEqual(r.Select(x => (int)x))); }
        using (var b = new Bitmap(93, 71)) using (var g = Graphics.FromImage(b)) using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 93, 71), Color.DarkRed, Color.LightBlue, 30f))
        {
            g.FillRectangle(brush, 0, 0, 93, 71); g.FillEllipse(Brushes.SeaGreen, 20, 15, 40, 40); var jpg = Encoders.Windows(b, 95); var f = One(Samples.Simple("1.2.4", "US", 93, 71, 3, "YBR_FULL_422", 8, 8, jpg, null, Samples.Baseline, true));
            using (var mine = f.Render(0, 1, false, false, false)) using (var s = new MemoryStream(jpg)) using (var theirs = new Bitmap(s)) { double sum = 0; int worst = 0; for (int y = 0; y < 71; y++) for (int x = 0; x < 93; x++) { Color p = mine.GetPixel(x, y), q = theirs.GetPixel(x, y); int e = Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B))); sum += e; worst = Math.Max(worst, e); } Ok("Lossy color JPEG looks the same as in Windows (average difference " + (sum / 93 / 71).ToString("0.00") + " of 255)", sum / 93 / 71 < 2.5, "worst " + worst); }
        }
    }

    // Files made with OpenJPEG 2.5.4 from computer-made pictures, with the pixels that OpenJPEG reads back from them
    static Dictionary<string, byte[]> Set(string name = "jpeg2000.zip")
    {
        using (var s = typeof(Tests).Assembly.GetManifestResourceStream(name)) using (var z = new System.IO.Compression.ZipArchive(s)) return z.Entries.ToDictionary(e => e.FullName, e => { using (var o = e.Open()) using (var m = new MemoryStream()) { o.CopyTo(m); return m.ToArray(); } });
    }

    static void Wavelets()
    {
        const string Uid = "1.2.840.10008.1.2.4.90"; var set = Set(); Ok("The test set is complete", set.Count == 32);
        foreach (var file in set.Where(x => x.Key.EndsWith(".j2k")))
        {
            var p = file.Key.Substring(0, file.Key.Length - 4).Split(' '); int w = int.Parse(p[1]), h = int.Parse(p[2]), comps = int.Parse(p[3]), bits = int.Parse(p[4]), n = w * h, worst = 0; var want = set[file.Key.Replace(".j2k", ".raw")];
            var got = Jpeg2000.Decode(file.Value, w, h).Data; for (int c = 0; c < comps; c++) for (int i = 0; i < n; i++) { int at = c * n + i, v = bits == 8 ? want[at] : p[5] == "s" ? BitConverter.ToInt16(want, at * 2) : (int)BitConverter.ToUInt16(want, at * 2); worst = Math.Max(worst, Math.Abs(v - got[c][i])); }
            Ok("Matches OpenJPEG: " + p[0] + (p[6] == "exact" ? ", exactly" : ", within 1"), worst <= (p[6] == "exact" ? 0 : 1), "off by " + worst);
        }
        Func<string, KeyValuePair<string, byte[]>> pick = name => set.First(x => x.Key.StartsWith(name + " ") && x.Key.EndsWith(".j2k")); Func<string, byte[]> raw = name => set[pick(name).Key.Replace(".j2k", ".raw")];
        var signed = One(Samples.Simple("1.2.70", "CT", 61, 47, 1, "MONOCHROME2", 16, 12, pick("lossless-signed").Value, null, Uid, true)); Ok("Negative values stay negative", Enumerable.Range(0, 61 * 47).All(i => signed.Stored(i) == BitConverter.ToInt16(raw("lossless-signed"), i * 2)) && Enumerable.Range(0, 61 * 47).Any(i => signed.Stored(i) < 0));
        foreach (var kind in new[] { "lossless-color|YBR_RCT", "lossless-color-unmixed|RGB" }) { var k = kind.Split('|'); var f = One(Samples.Simple("1.2.71", "US", 61, 47, 3, k[1], 8, 8, pick(k[0]).Value, null, Uid, true)); var r = raw(k[0]); int n = 61 * 47; Ok("Colors are right: " + k[1], Enumerable.Range(0, n).All(i => (f.Rgb[i] & 0xFFFFFF) == (r[i] << 16 | r[n + i] << 8 | r[2 * n + i]))); }
        byte[] a = pick("lossless-16").Value, b = pick("bypass").Value; var two = FrameReader.Read(DicomFile.Read(Samples.Simple("1.2.72", "MR", 61, 47, 1, "MONOCHROME2", 16, 16, null, null, Uid, true, 2, new[] { a.Take(1000).ToArray(), a.Skip(1000).ToArray(), b })), null); Ok("Frames split over several pieces, without a table", two.Count == 2 && two[0].Raw.SequenceEqual(raw("lossless-16").Where((x, i) => i % 2 == 0).Select((x, i) => BitConverter.ToUInt16(raw("lossless-16"), i * 2))) && two[1].Raw.Length == 61 * 47);
        Ok("A shortened file is refused, not shown with parts missing", Throws<DicomException>(() => Jpeg2000.Decode(a.Take(a.Length * 2 / 3).ToArray(), 61, 47))); Ok("A size that doesn't match is refused", Throws<DicomException>(() => Jpeg2000.Decode(a, 60, 47)));
    }

    static byte[] Le(params int[] v) { return v.SelectMany(x => BitConverter.GetBytes((ushort)x)).ToArray(); }

    static void Pictures()
    {
        var f = One(Samples.Ct(20, Samples.Explicit)); var lut = f.BuildLut(40, 400, false, false); Ok("Window W400 L40: black at -160, white at 240, middle gray at 40", lut[1024 - 160] == 0 && lut[1024 + 239] == 255 && Math.Abs(lut[1024 + 40] - 128) <= 1, lut[1024 - 160] + " " + lut[1024 + 239] + " " + lut[1024 + 40]); var inv = f.BuildLut(40, 400, true, false); Ok("Invert", inv[864] == 255 && inv[1263] == 0);
        Near("Air reads -1000 HU", f.Value(f.Stored(0)), -1000, 0);
        var pt = f.Point(10, 20); Near("Position X", pt.X, -191.25 + 15, 1e-9); Near("Position Y", pt.Y, -191.25 + 30, 1e-9);
        var len = new Mark { Shape = Shape.Length, P = { new PointF(10, 10), new PointF(70, 90) } }; bool mm; Near("Length: 60 x 80 pixels at 1.5 mm", Measure.Distance(f, len.P[0], len.P[1], out mm), 150, 1e-4);
        var wide = One(Samples.Simple("1.2.5", "MR", 40, 40, 1, "MONOCHROME2", 16, 16, new byte[3200], w => w.T(0x00280030, "DS", "2\\0.5"))); Near("Length with uneven pixels (rows 2 mm, columns 0.5 mm)", Measure.Distance(wide, new PointF(0, 0), new PointF(6, 2), out mm), 5, 1e-6);
        Near("Angle with uneven pixels", Measure.Degrees(wide, new Mark { Shape = Shape.Angle, P = { new PointF(8, 0), new PointF(0, 0), new PointF(8, 2) } }), 45, 1e-4); Near("Right angle", Measure.Degrees(f, new Mark { Shape = Shape.Angle, P = { new PointF(9, 0), new PointF(0, 0), new PointF(0, 5) } }), 90, 1e-4); Near("Cobb angle", Measure.Degrees(f, new Mark { Shape = Shape.Cobb, P = { new PointF(0, 0), new PointF(10, 0), new PointF(10, 30), new PointF(0, 40) } }), 45, 1e-4);
        // Ball center is slice 36, where the ball is a circle of radius 18 mm
        var ball = One(Samples.Ct(36, Samples.Explicit)); float cx = (float)((Samples.Ball.X - Samples.First.X) / 1.5 + 0.5), cy = (float)((Samples.Ball.Y - Samples.First.Y) / 1.5 + 0.5); var roi = Measure.Roi(ball, new Mark { Shape = Shape.Ellipse, P = { new PointF(cx - 10, cy - 10), new PointF(cx + 10, cy + 10) } }); Near("Region mean inside the ball", roi.Mean, 700, 0); Near("Region SD inside the ball", roi.Deviation, 0, 0); Near("Region area, 30 mm circle", roi.Area, Math.PI * 225, 0.01); Near("Pixels counted", roi.Count, Math.PI * 100, 12);
        var small = One(Samples.Simple("1.2.6", "CT", 2, 2, 1, "MONOCHROME2", 16, 16, Le(2, 4, 4, 6), null)); var all = Measure.Roi(small, new Mark { Shape = Shape.Box, P = { new PointF(0, 0), new PointF(2, 2) } }); Ok("Region statistics by hand: mean 4, SD 1.414, min 2, max 6", all.Mean == 4 && Math.Abs(all.Deviation - Math.Sqrt(2)) < 1e-9 && all.Min == 2 && all.Max == 6 && all.Count == 4); Ok("No scale is reported as pixels", Measure.Describe(small, len).Contains("px (no scale)"));
        var det = One(Samples.Simple("1.2.7", "DX", 40, 40, 1, "MONOCHROME1", 16, 12, new byte[3200], w => w.T(0x00181164, "DS", "0.2\\0.2"))); Ok("X-ray detector scale is labeled", Measure.Describe(det, len).Contains("at detector"), Measure.Describe(det, len)); var m1 = det.BuildLut(2048, 4096, false, false); Ok("MONOCHROME1 shows low values as white", m1[0] == 255 && m1[4095] == 0);
        var mag = One(Samples.Simple("1.2.8", "MG", 40, 40, 1, "MONOCHROME2", 16, 12, new byte[3200], w => w.T(0x00181114, "DS", "2").T(0x00181164, "DS", "0.2\\0.2"))); Near("Known magnification is corrected", mag.SpX, 0.1, 1e-9);
        var us = One(Samples.Simple("1.2.9", "US", 40, 40, 1, "MONOCHROME2", 8, 8, new byte[1600], w => w.SQ(0x00186011, false, new Writer().UL(0x00186018, 5).UL(0x0018601A, 5).UL(0x0018601C, 35).UL(0x0018601E, 35).US(0x00186024, 3).US(0x00186026, 3).FD(0x0018602C, 0.05).FD(0x0018602E, 0.05)))); Near("Ultrasound region scale (0.05 cm)", Measure.Distance(us, new PointF(10, 10), new PointF(30, 10), out mm), 10, 1e-6); Measure.Distance(us, new PointF(0, 0), new PointF(30, 10), out mm); Ok("Ultrasound: no size across the region edge", !mm);
        var pal = One(Samples.Simple("1.2.10", "US", 2, 1, 1, "PALETTE COLOR", 8, 8, new byte[] { 0, 1 }, w => { foreach (uint c in new uint[] { 1, 2, 3 }) w.US(0x00281100 + c, 2, 0, 16); w.Raw(0x00281201, "OW", Le(0xFFFF, 0)).Raw(0x00281202, "OW", Le(0, 0x8000)).Raw(0x00281203, "OW", Le(0, 0xFFFF)); })); Ok("Palette color", (pal.Rgb[0] & 0xFFFFFF) == 0xFF0000 && (pal.Rgb[1] & 0xFFFFFF) == 0x0080FF);
        var ybr = One(Samples.Simple("1.2.11", "US", 2, 1, 3, "YBR_FULL", 8, 8, new byte[] { 76, 85, 255, 255, 128, 128 }, null)); Ok("YBR color", Math.Abs((ybr.Rgb[0] >> 16 & 255) - 254) <= 2 && (ybr.Rgb[0] & 255) <= 2 && (ybr.Rgb[1] & 0xFFFFFF) == 0xFFFFFF);
        var signed = new Writer(); Samples.Head(signed, "1.2.12", "1", 1, "s", "CT", 1); signed.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, 1).US(0x00280011, 3).US(0x00280100, 16).US(0x00280101, 12).US(0x00280102, 11).US(0x00280103, 1).US(0x00280120, 0xF800).T(0x00281052, "DS", "0").T(0x00281053, "DS", "2").Raw(0x7FE00010, "OW", Le(0x0FFF, 0x07FF, 0x0800)); var sf = One(signed.File(Samples.Explicit)); Ok("Signed 12-bit values and slope", sf.Value(sf.Stored(0)) == -2 && sf.Value(sf.Stored(1)) == 4094 && sf.IsPad(sf.Stored(2)), sf.Stored(0) + " " + sf.Stored(1) + " " + sf.Stored(2));
        var ov = One(Samples.Simple("1.2.13", "CR", 8, 2, 1, "MONOCHROME2", 8, 8, new byte[16], null)); Ok("No overlay unless the file has one", ov.Overlay == null);
        // Multi-frame file with positions and scaling per frame
        Func<int, Writer> per = n => new Writer().SQ(0x00209113, false, new Writer().T(0x00200032, "DS", "0\\0\\" + n * 3)).SQ(0x00289145, false, new Writer().T(0x00281052, "DS", (n * 100).ToString()).T(0x00281053, "DS", "1")); var multi = FrameReader.Read(DicomFile.Read(Samples.Simple("1.2.14", "MR", 2, 2, 1, "MONOCHROME2", 16, 16, Enumerable.Range(0, 12).SelectMany(x => Le(x)).ToArray(), w => w.SQ(0x52009229, true, new Writer().SQ(0x00209116, false, new Writer().T(0x00200037, "DS", "1\\0\\0\\0\\1\\0")).SQ(0x00289110, false, new Writer().T(0x00280030, "DS", "2\\2"))).SQ(0x52009230, true, per(0), per(1), per(2)), Samples.Explicit, false, 3)), null); Ok("Multi-frame file: position and scaling per frame", multi.Count == 3 && multi[2].Origin.Z == 6 && multi[2].Value(multi[2].Stored(0)) == 208 && multi[1].SpX == 2 && multi[2].Key.EndsWith("#3"));
        using (var v = new Viewport { Size = new Size(500, 400) })
        {
            v.Show(new SeriesStack(new List<Frame> { ball }), 0); double worst = 0; foreach (int turn in new[] { 0, 1, 2, 3 }) foreach (bool h in new[] { false, true }) foreach (bool w in new[] { false, true }) { v.Turn = turn; v.FlipH = h; v.FlipV = w; v.Zoom = 1.7f; v.Pan = new PointF(13, -20); var q = v.ToImage(v.ToScreen(new PointF(33, 77))); worst = Math.Max(worst, Math.Abs(q.X - 33) + Math.Abs(q.Y - 77)); } Near("Screen and image positions agree in all 16 orientations", worst, 0, 0.01);
            v.Fit(); Ok("Axial letters: L right, R left, P bottom, A top", string.Join("", v.Sides(ball)) == "LRPA", string.Join("", v.Sides(ball))); v.FlipH = true; Ok("Flipping swaps the letters", string.Join("", v.Sides(ball)) == "RLPA"); v.FlipH = false; v.Rotate(1); Ok("Turning right moves the letters", string.Join("", v.Sides(ball)) == "ARLP" || string.Join("", v.Sides(ball)) == "APLR", string.Join("", v.Sides(ball)));
            // The letters must agree with where the pixels really go
            foreach (int turn in new[] { 0, 1, 2, 3 }) foreach (bool h in new[] { false, true }) { v.Turn = turn; v.FlipH = h; PointF mid = v.ToScreen(new PointF(128, 128)), left = v.ToScreen(new PointF(200, 128)); string side = Math.Abs(left.X - mid.X) > 1 ? (left.X > mid.X ? v.Sides(ball)[0] : v.Sides(ball)[1]) : left.Y > mid.Y ? v.Sides(ball)[2] : v.Sides(ball)[3]; Ok("Patient's left is labeled L when turned " + turn * 90 + (h ? " and flipped" : ""), side == "L", side); }
        }
    }

    static SeriesStack Volume() { return new SeriesStack(Enumerable.Range(0, Samples.Slices).Reverse().SelectMany(k => FrameReader.Read(DicomFile.Read(Samples.Ct(k, Samples.Explicit)), null)).ToList()) { SeriesUid = "v" }; }

    // Center of everything denser than 600 HU
    static Vec Middle(Frame f, out int count) { double x = 0, y = 0; count = 0; for (int i = 0; i < f.Raw.Length; i++) if (f.Value(f.Stored(i)) > 600) { x += i % f.W; y += i / f.W; count++; } return f.Point(x / count, y / count); }

    static void MprTests()
    {
        var s = Volume(); Ok("Slices are put in order", s.IsVolume && s[0].Origin.Z == -300 && s[59].Origin.Z == -5 && s.VolumeProblem() == "", s.VolumeProblem());
        foreach (var plane in MprStack.Planes)
        {
            var m = new MprStack(s, plane, 0, "Average"); int n = MprStack.Nearest(m, Samples.Ball), count; var f = m[n]; var c = Middle(f, out count);
            Near(plane + " view shows the ball at the right place in the patient, in mm off", (c - Samples.Ball).Length, 0, 1.6); Near(plane + " view keeps its true size (radius)", Math.Sqrt(count * f.SpX * f.SpY / Math.PI), 18, 1.3);
            using (var v = new Viewport { Size = new Size(400, 400) }) { v.Show(m, n); string sides = string.Join("", v.Sides(f)); Ok(plane + " view is turned the usual way: " + sides, sides == (plane == "Axial" ? "LRPA" : plane == "Coronal" ? "LRFH" : "PAFH")); }
        }
        var ax = new MprStack(s, "Axial", 0, "Average"); Ok("Rebuilt axial equals the original", ax[36].Raw.SequenceEqual(s[36].Raw));
        var mip = new MprStack(s, "Axial", 40, "MIP"); int seen; Middle(mip[33], out seen); Ok("40 mm MIP shows the ball from 3 slices away", seen > 100); var min = new MprStack(s, "Axial", 20, "MinIP"); var avg = new MprStack(s, "Axial", 20, "Average"); bool order = true; var a = min[20]; var b = avg[20]; var hi = new MprStack(s, "Axial", 20, "MIP")[20]; for (int i = 0; i < a.Raw.Length; i++) if (a.Raw[i] > b.Raw[i] || b.Raw[i] > hi.Raw[i]) order = false; Ok("Darkest <= average <= brightest everywhere", order);
        var cor = new MprStack(s, "Coronal", 0, "Average"); var line = Viewport.Crossing(s[36], cor[MprStack.Nearest(cor, Samples.Ball)]); Ok("Scan line is drawn at the ball's height", line != null && Math.Abs(line[0].Y - ((Samples.Ball.Y - Samples.First.Y) / 1.5 + 0.5)) < 0.6 && line[0].X != line[1].X, line == null ? "none" : line[0] + " " + line[1]);
        var gap = new SeriesStack(s.Frames.Where((f, i) => i < 20 || i > 24).ToList()); Ok("Missing slices block MPR with an explanation", gap.VolumeProblem().Contains("missing")); Ok("One image can't be rebuilt", new SeriesStack(s.Frames.Take(1).ToList()).VolumeProblem() != "");
        var tilt = s.Frames.Take(10).Select((f, i) => new Frame { W = f.W, H = f.H, Raw = f.Raw, SpX = f.SpX, SpY = f.SpY, HasPlane = true, Row = f.Row, Col = f.Col, Origin = f.Origin + new Vec(0, i * 2, 0), Instance = i }).ToList(); Ok("Tilted scans block MPR with an explanation", new SeriesStack(tilt).VolumeProblem().Contains("tilt"));
        var twice = new SeriesStack(s.Frames.Take(5).Concat(s.Frames.Take(5)).ToList()); Ok("Two images per position block MPR", twice.VolumeProblem() != "");
        // Series scanned from the side, rebuilt as axial
        var cs = new List<Frame>(); for (int i = 60; i < 200; i += 2) { var f = cor[i]; f.Instance = i; f.FrameOfRef = Samples.FrameOfRef; cs.Add(f); } var back = new MprStack(new SeriesStack(cs), "Axial", 0, "Average"); int bn = MprStack.Nearest(back, Samples.Ball), bc; var mid = Middle(back[bn], out bc); Near("Axial rebuilt from a coronal series: ball position, in mm off", (mid - Samples.Ball).Length, 0, 2.5);
    }

    static OpenResult Open(Studies s, params string[] paths) { return s.Open(paths, t => { }, () => false); }

    static void Opening()
    {
        string dir = Path.Combine(work, "incoming"); for (int k = 0; k < 5; k++) Save("incoming\\sub\\IM" + k, Samples.Ct(k, k == 3 ? Samples.Deflate : k == 4 ? Samples.Lossless : Samples.Explicit)); Save("incoming\\readme.txt", new byte[] { 65 }); string cut = Save("incoming\\cut.dcm", Samples.Ct(9, Samples.Explicit).Take(3000).ToArray()), list = Save("incoming\\DICOMDIR", Samples.Ct(8, Samples.Explicit));
        string zip = Path.Combine(dir, "more.zip"); using (var z = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create)) using (var e = z.CreateEntry("a/b.dcm").Open()) { var b = Samples.Ct(7, Samples.Ls); e.Write(b, 0, b.Length); }
        Func<string> state = () => string.Join("\n", Directory.GetFiles(work, "*", SearchOption.AllDirectories).OrderBy(f => f).Select(f => f + " " + File.GetLastWriteTimeUtc(f).Ticks + " " + Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(File.ReadAllBytes(f)))).ToArray()); string before = state();
        var s = new Studies(); var r = Open(s, dir); Ok("Opens a folder with subfolders and a zip", s.Items.Count == 6 && r.Found.Count == 6, r.Summary()); Ok("Names the damaged file, and counts what isn't DICOM", r.Problems.Count == 1 && r.Problems[0].Contains("cut.dcm") && r.NotDicom == 1, r.Summary());
        Ok("Every opened file reads back exactly, also from the zip", s.Items.First(i => i.Entry >= 0).Read().SequenceEqual(Samples.Ct(7, Samples.Ls)) && s.Items.First(i => i.Name == "IM2").Read().SequenceEqual(Samples.Ct(2, Samples.Explicit)));
        foreach (var i in s.Items) { var full = new Item(); DicomFile.Read(i.Read()).Describe(full); Ok("Quick reading finds the same details as reading everything: " + i.Name, full.Patient == i.Patient && full.SopUid == i.SopUid && full.Frames == i.Frames && full.Rows == i.Rows && full.SeriesUid == i.SeriesUid && i.Frames == 1); }
        r = Open(s, dir); Ok("Opening the same files again doesn't list them twice", s.Items.Count == 6 && r.Found.Count == 6); Ok("Opening the DICOMDIR of a disc opens the disc", Open(new Studies(), list).Found.Count == 6);
        Ok("Nothing is written, changed or copied", state() == before);
        r = Open(s, Save("copy.dcm", Samples.Ct(2, Samples.Explicit))); Ok("A copy under another name counts as the same image", s.Items.Count == 6 && r.Found.Count == 1 && r.Problems.Count == 0); var changed = Samples.Ct(2, Samples.Explicit); changed[changed.Length - 5] ^= 1; r = Open(s, Save("changed.dcm", changed)); Ok("A different version of an open image is reported, not mixed in", s.Items.Count == 6 && r.Problems.Count == 1 && r.Found.Count == 0);
        foreach (var kind in new[] { Samples.Explicit, Samples.Implicit, Samples.Big }) { var b = Samples.Ct(1, kind); r = Open(new Studies(), Save("short" + kind + ".dcm", b.Take(b.Length - 10).ToArray())); Ok("A file that misses its last bytes is reported when it is opened: " + kind, r.Problems.Count == 1 && r.Found.Count == 0, r.Summary()); }
        // Details that lie beyond the part that is read first
        var late = Open(new Studies(), Save("late.dcm", Samples.Simple("1.2.40", "CT", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[128], w => w.Raw(0x00091010, "OB", new byte[400000]).T(0x00200062, "CS", "L")))); Ok("Large private data before the image is no problem", late.Found.Count == 1 && late.Found[0].Frames == 1 && late.Found[0].Rows == 8, late.Summary());
        var none = new Studies(); r = Open(none, Path.Combine(work, "not there.dcm")); Ok("A missing file is explained", r.Problems.Count == 1 && none.Items.Count == 0); r = Open(none, Save("notes.txt", Encoding.ASCII.GetBytes("hello"))); Ok("A file that isn't DICOM is explained", r.Summary().Contains("No DICOM files"));
        r = Open(none, Save("bad.zip", new byte[] { 80, 75, 3, 4, 9, 9, 9 })); Ok("A damaged zip is explained", r.Problems.Count == 1); File.Delete(Path.Combine(dir, "sub\\IM0")); Ok("A file that disappears later gives a clear error", Throws<FileNotFoundException>(() => s.Items.First(i => i.Name == "IM0").Read()));
        int n = 0; r = new Studies().Open(new[] { dir }, t => { }, () => ++n > 4); Ok("Stop keeps what was found so far", r.Stopped && r.Found.Count == 1 && r.Problems.Count == 1, r.Found.Count + " " + r.Problems.Count);
        var older = new Studies(); Open(older, Save("o1.dcm", Samples.Ct(1, Samples.Explicit)), Save("o2.dcm", Samples.Ct(1, Samples.Explicit, "1.5.2", "1.5", "20250310", 3, "PRIOR"))); Ok("Older studies of the same patient come along", older.WithOlder(older.Items[0]).Count == 2); older.Items[1].Birth = "1980-01-01"; Ok("Same ID but another birth date is another patient", older.WithOlder(older.Items[0]).Count == 1); older.Clear(); Ok("Close all empties the list", older.Items.Count == 0 && Open(older, Path.Combine(work, "o1.dcm")).Found.Count == 1);
    }

    static byte[] Pet(Action<Writer> more, string weight = "70", string basis = "START", string series = "100000", string taken = "101500")
    {
        return Samples.Simple("1.2.50", "PT", 2, 1, 1, "MONOCHROME2", 16, 16, Le(10000, 0), w => { w.T(0x00080021, "DA", "20260214").T(0x00080022, "DA", "20260214").T(0x00080031, "TM", series).T(0x00080032, "TM", taken).T(0x00101030, "DS", weight).T(0x00280051, "CS", "DECY\\ATTN\\SCAT").T(0x00281052, "DS", "0").T(0x00281053, "DS", "2").T(0x00281050, "DS", "10000").T(0x00281051, "DS", "20000").T(0x00541001, "CS", "BQML").T(0x00541102, "CS", basis).SQ(0x00540016, false, new Writer().T(0x00181072, "TM", "090000.00").T(0x00181074, "DS", "370000000").T(0x00181075, "DS", "6586.2")); if (more != null) more(w); });
    }

    static void Extras()
    {
        // 20000 Bq/ml, 70 kg, 370 MBq of F-18 given one hour before the scan: 20000 * 70000 / (370000000 * 2^(-3600 / 6586.2)) = 5.5267
        var f = One(Pet(null)); Near("PET value as SUV, worked out by hand", f.Value(f.Stored(0)), 5.5267, 0.0005); Ok("It is labeled SUV", f.Unit == "SUV" && Measure.ValueAt(f, 0, 0).EndsWith("SUV"), Measure.ValueAt(f, 0, 0)); double c, w; f.DefaultWindow(out c, out w); Near("The file's window is converted too", w, 5.5267, 0.0005);
        f = One(Pet(null, basis: "ADMIN")); Near("Dose corrected to the injection time", f.Value(f.Stored(0)), 20000 * 70000 / 370000000.0, 0.0005);
        Action<string, byte[]> not = (why, b) => { var x = One(b); Ok("No SUV when " + why, x.Unit == "BQML" && x.Value(x.Stored(0)) == 20000, x.Unit); }; not("the weight is missing", Pet(null, "0")); not("the series was saved after the scan", Pet(null, series: "143000")); not("the scan is before the injection", Pet(null, series: "083000")); not("decay wasn't corrected", Pet(x => x.T(0x00280051, "CS", "ATTN"))); not("the correction is unknown", Pet(null, basis: "NONE"));
        foreach (var name in new[] { "Hot", "Rainbow" }) { var m = Frame.ColorMap(name); Ok(name + " colors run from black to white", (m[0] & 0xFFFFFF) == 0 && (m[255] & 0xFFFFFF) == 0xFFFFFF && m.Distinct().Count() > 200, m[0].ToString("X") + " " + m[255].ToString("X")); } Ok("Gray is the default", Frame.ColorMap("Gray") == null);
        using (var b = f.Render(1, 2, false, false, false, Frame.ColorMap("Hot"))) Ok("Colors reach the picture", (b.GetPixel(0, 0).ToArgb() & 0xFFFFFF) == 0xFFFFFF && (b.GetPixel(1, 0).ToArgb() & 0xFFFFFF) < 0x080000, b.GetPixel(1, 0).ToString());
        var plain = One(Samples.Simple("1.2.51", "CR", 100, 100, 1, "MONOCHROME2", 8, 8, new byte[10000], null)); var line = new Mark { Shape = Shape.Length, P = { new PointF(10, 10), new PointF(60, 10) } }; Ok("Without a scale, lengths are in pixels", Measure.Describe(plain, line) == "50.0 px (no scale)"); ViewerPanel.SetScale(plain, line, 25); Ok("Setting the scale from a 25 mm marker", Measure.Describe(plain, line) == "25.0 mm (scale set by reader)", Measure.Describe(plain, line)); ViewerPanel.SetScale(plain, line, 30); Ok("It can be corrected", Measure.Describe(plain, line).StartsWith("30.0 mm"));
    }

    static void Fuzz()
    {
        var rnd = new Random(99); var kinds = new[] { Samples.Explicit, Samples.Implicit, Samples.Big, Samples.Deflate, Samples.RleUid, Samples.Lossless, Samples.Ls }; int ran = 0, odd = 0; string first = ""; var clock = System.Diagnostics.Stopwatch.StartNew(); long slowest = 0;
        foreach (var kind in kinds)
        {
            var good = Samples.Ct(20, kind); for (int n = 0; n < 250; n++)
            {
                var b = (byte[])good.Clone(); int hits = 1 + rnd.Next(12); for (int h = 0; h < hits; h++) b[132 + rnd.Next(n % 2 == 0 ? Math.Min(1400, b.Length - 132) : b.Length - 132)] = (byte)rnd.Next(256); if (n % 5 == 0) b = b.Take(140 + rnd.Next(b.Length - 140)).ToArray(); long t = clock.ElapsedMilliseconds; ran++;
                try { FrameReader.Read(DicomFile.Read(b), null); } catch (DicomException) { } catch (InvalidDataException) { } catch (Exception e) { odd++; if (first == "") first = kind + ": " + e; } slowest = Math.Max(slowest, clock.ElapsedMilliseconds - t);
            }
        }
        foreach (var good in Set().Where(x => x.Key.EndsWith(".j2k") && !x.Key.StartsWith("few")))
        {
            var p = good.Key.Split(' '); for (int n = 0; n < 120; n++)
            {
                var b = (byte[])good.Value.Clone(); int hits = 1 + rnd.Next(6); for (int h = 0; h < hits; h++) b[rnd.Next(n % 2 == 0 ? Math.Min(160, b.Length) : b.Length)] = (byte)rnd.Next(256); if (n % 5 == 0) b = b.Take(rnd.Next(b.Length)).ToArray(); long t = clock.ElapsedMilliseconds; ran++;
                int comps = int.Parse(p[3]), bits = int.Parse(p[4]); try { FrameReader.Read(DicomFile.Read(Samples.Simple("1.2.73", "CT", 61, 47, comps, comps == 3 ? "RGB" : "MONOCHROME2", bits > 8 ? 16 : 8, bits, b, null, "1.2.840.10008.1.2.4.90", true)), null); } catch (DicomException) { } catch (Exception e) { odd++; if (first == "") first = good.Key + ": " + e; } slowest = Math.Max(slowest, clock.ElapsedMilliseconds - t);
            }
        }
        Ok(ran + " damaged files: each one opened or was refused cleanly", odd == 0, odd + " other errors, first: " + first); 
        var px = new ushort[512 * 512]; var src = Samples.Slice(36); for (int i = 0; i < px.Length; i++) px[i] = src[(i / 512 / 2) * 256 + i % 512 / 2];
        byte[] j = Encoders.Lossless(px, 512, 512, 12, 1), l = Encoders.JpegLs(px, 512, 512, 12); clock.Restart(); for (int i = 0; i < 10; i++) Jpeg.Decode(j, 512, 512); long tj = clock.ElapsedMilliseconds / 10; clock.Restart(); for (int i = 0; i < 10; i++) JpegLs.Decode(l, 512, 512); long tl = clock.ElapsedMilliseconds / 10;
        Ok("A 512 x 512 slice decodes in under 150 ms (JPEG " + tj + ", JPEG-LS " + tl + ")", tj < 150 && tl < 150);
        Ok("None of them hung (slowest " + slowest + " ms)", slowest < 5000);
        var deep = new Writer(); for (int i = 0; i < 5000; i++) deep.S.Write(new byte[] { 8, 0, 0x10, 0x11, (byte)'S', (byte)'Q', 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE, 0xFF, 0, 0xE0, 0xFF, 0xFF, 0xFF, 0xFF }, 0, 20); Ok("Endless nesting is refused", Throws<DicomException>(() => DicomFile.Read(deep.File(Samples.Explicit)))); Ok("A tiny file claiming a huge image is refused", Throws<DicomException>(() => One(Samples.Simple("1.2.15", "CT", 65535, 65535, 1, "MONOCHROME2", 16, 16, new byte[10], null)))); Ok("A tiny file claiming a million frames is refused", Throws<DicomException>(() => One(Samples.Simple("1.2.16", "CT", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[128], null, Samples.Explicit, false, 1000000))));
    }
}
