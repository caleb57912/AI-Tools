using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

// Correct but less common files: alphabets, tables, layers, color layouts, and odd endings. Also the parts of the mouse tools that don't need a window.
static partial class Tests
{
    static Writer Coded(string text) { return new Writer().T(0x00080100, "SH", "1").T(0x00080102, "SH", "99TEST").Raw(0x00080104, "LO", Encoding.UTF8.GetBytes(text)); }
    static byte[] Gray(Action<Writer> extra, byte[] pixels, int w, int h, int alloc = 8, int stored = 8, string syntax = Samples.Explicit, int frames = 1) { return Samples.Simple("1.2.80", "OT", w, h, 1, "MONOCHROME2", alloc, stored, pixels, extra, syntax, false, frames); }

    static void EdgeText()
    {
        // The alphabet is named once, at the top of the file, and counts for everything inside it
        foreach (bool open in new[] { false, true })
        {
            var w = new Writer().T(0x00080005, "CS", "ISO_IR 192").T(0x0040A040, "CS", "CONTAINER").SQ(0x0040A730, open, new Writer().T(0x0040A040, "CS", "TEXT").SQ(0x0040A043, open, Coded("Größe")).Raw(0x0040A160, "UT", Encoding.UTF8.GetBytes("Zyste, 3 mm Ø")), new Writer().T(0x0040A040, "CS", "TEXT").SQ(0x0040A043, open, Coded("Übersicht")).Raw(0x0040A160, "UT", Encoding.UTF8.GetBytes("unauffällig")));
            string text = Report.FromDicom(DicomFile.Read(w.File(Samples.Explicit))); Ok("Accents inside a report" + (open ? ", open-ended lists" : ""), text.Contains("Größe: Zyste, 3 mm Ø") && text.Contains("Übersicht: unauffällig"), text);
        }
        var own = new Writer().T(0x00080005, "CS", "ISO_IR 192").SQ(0x0040A730, false, new Writer().T(0x00080005, "CS", "ISO_IR 100").T(0x0040A040, "CS", "TEXT").T(0x0040A160, "UT", "caf\u00e9"), new Writer().T(0x0040A040, "CS", "TEXT").Raw(0x0040A160, "UT", Encoding.UTF8.GetBytes("na\u00efve"))); string both = Report.FromDicom(DicomFile.Read(own.File(Samples.Explicit))); Ok("An item with its own alphabet doesn't change the next one", both.Contains("caf\u00e9") && both.Contains("na\u00efve"), both);

        // Files that don't state the type of each tag depend on the app's own list
        foreach (string kind in new[] { Samples.Explicit, Samples.Implicit })
        {
            bool e = kind == Samples.Explicit; Func<Writer> n = () => new Writer { Explicit = e }; Func<string, Writer> name = t => n().T(0x00080100, "SH", "1").T(0x00080104, "LO", t);
            var w = n().T(0x00080005, "CS", "ISO_IR 100").SQ(0x0040A730, false, n().T(0x0040A040, "CS", "NUM").SQ(0x0040A043, false, name("Diameter")).SQ(0x0040A300, false, n().SQ(0x004008EA, false, name("mm")).T(0x0040A30A, "DS", "36")),
                n().T(0x0040A040, "CS", "TIME").SQ(0x0040A043, false, name("Time of scan")).T(0x0040A122, "TM", "093000"), n().T(0x0040A040, "CS", "DATE").SQ(0x0040A043, false, name("Day of scan")).T(0x0040A121, "DA", "20260214"), n().T(0x0040A040, "CS", "PNAME").SQ(0x0040A043, false, name("Reader")).T(0x0040A123, "PN", "TEST^SAM"));
            string text = Report.FromDicom(DicomFile.Read(w.File(kind))), type = e ? " (types in the file)" : " (types from the app's list)"; Ok("Report keeps the unit of a size" + type, text.Contains("Diameter: 36 mm"), text); Ok("Report shows times, dates and names" + type, text.Contains("Time of scan: 09:30") && text.Contains("Day of scan: 2026-02-14") && text.Contains("Reader: TEST, SAM"), text);
        }
        Ok("A name in Japanese characters only", DicomText.Name("=山田^太郎=やまだ^たろう") == "山田, 太郎", DicomText.Name("=山田^太郎=やまだ^たろう")); Ok("The Latin spelling of a name comes first", DicomText.Name("YAMADA^TARO=山田^太郎") == "YAMADA, TARO"); Ok("An empty name stays empty", DicomText.Name("") == "" && DicomText.Name("^^^^") == "" && DicomText.Name("==") == "");
    }

    static void EdgeEndings()
    {
        var want = Samples.Slice(20); byte[] filling = new Writer().Raw(0xFFFCFFFC, "OB", new byte[64]).S.ToArray();
        foreach (string kind in new[] { Samples.Explicit, Samples.Big, Samples.Implicit, Samples.Lossless })
        {
            var good = Samples.Ct(20, kind); foreach (int extra in new[] { 1, 8, 512, 2048 }) { Frame f = null; try { f = One(good.Concat(new byte[extra]).ToArray()); } catch (DicomException) { } Ok(extra + " empty bytes after the image do no harm: " + kind, f != null && f.Raw.SequenceEqual(want)); }
        }
        Ok("Filling that is marked as such does no harm", One(Samples.Ct(20, Samples.Explicit).Concat(filling).ToArray()).Raw.SequenceEqual(want));
        var bad = new Writer().T(0x00080060, "CS", "SR"); bad.S.Write(new byte[16], 0, 16); Ok("Damage in a file without an image is still reported", Throws<DicomException>(() => DicomFile.Read(bad.File(Samples.Explicit))));
    }

    // Files made with CharLS, libjpeg-turbo and liblj92 from computer-made pictures, with the pixels that those read back from them.
    // The name holds the width, height, number of colors and the largest difference that is allowed.
    static void EdgeCodecs()
    {
        var set = Set("codecs.zip"); Ok("The test set is complete", set.Count == 24);
        foreach (var file in set.Where(x => x.Key.EndsWith(".bin")))
        {
            var p = file.Key.Substring(0, file.Key.Length - 4).Split(' '); int w = int.Parse(p[1]), h = int.Parse(p[2]), colors = int.Parse(p[3]), most = int.Parse(p[4]), worst = 0; var want = set[file.Key.Replace(".bin", ".raw")];
            var got = p[0].StartsWith("jpegls") ? JpegLs.Decode(file.Value, w, h) : Jpeg.Decode(file.Value, w, h); for (int i = 0; i < w * h; i++) for (int c = 0; c < colors; c++) worst = Math.Max(worst, Math.Abs(BitConverter.ToUInt16(want, (i * colors + c) * 2) - got.Data[c][i]));
            Ok("Same pixels as other software: " + p[0] + (most == 0 ? ", exactly" : ", within " + most), got.Data.Length == colors && worst <= most, "off by " + worst);
        }
    }

    static void EdgePixels()
    {
        // Graphics layer. Bits run from the lowest one up, row by row, across byte borders
        Func<Frame, string> on = f => f.Overlay == null ? "none" : string.Join(" ", Enumerable.Range(0, f.Overlay.Length).Where(i => f.Overlay[i]).Select(i => i % f.W + "," + i / f.W).ToArray());
        foreach (string kind in new[] { Samples.Explicit, Samples.Implicit }) { var f = One(Gray(w => w.US(0x60000010, 3).US(0x60000011, 3).Raw(0x60000050, "SS", Le(2, 4)).US(0x60000100, 1).US(0x60000102, 0).Raw(0x60003000, "OW", new byte[] { 0x11, 0x01 }), new byte[64], 8, 8, 8, 8, kind)); Ok("Graphics layer lands at its own place: " + kind, on(f) == "3,1 4,2 5,3", on(f)); }
        var edge = One(Gray(w => w.US(0x60020010, 3).US(0x60020011, 3).Raw(0x60020050, "SS", Le(-1, -1)).Raw(0x60023000, "OW", new byte[] { 0xFF, 0x01 }), new byte[64], 8, 8)); Ok("A layer that sticks out is cut off at the edge", on(edge) == "0,0", on(edge));
        Func<Action<Writer>, string> layers = extra => string.Join(" | ", FrameReader.Read(DicomFile.Read(Gray(w => { w.US(0x60000010, 1).US(0x60000011, 8); extra(w); }, new byte[32], 8, 1, 8, 8, Samples.Explicit, 4)), null).Select(on).ToArray());
        string all = layers(w => w.Raw(0x60003000, "OW", new byte[] { 1, 0 })), each = layers(w => w.T(0x60000015, "IS", "4").Raw(0x60003000, "OW", new byte[] { 1, 2, 4, 8 })), late = layers(w => w.T(0x60000015, "IS", "2").US(0x60000051, 3).Raw(0x60003000, "OW", new byte[] { 1, 2 }));
        Ok("One layer counts for every frame", all == "0,0 | 0,0 | 0,0 | 0,0", all); Ok("A layer for each frame", each == "0,0 | 1,0 | 2,0 | 3,0", each); Ok("Layers that start at a later frame", late == "none | none | 0,0 | 1,0", late);

        // Color layouts
        Func<string, int, byte[], string, int> first = (photo, plan, px, syntax) => One(Samples.Simple("1.2.81", "US", 2, 1, 3, photo, 8, 8, px, w => w.US(0x00280006, plan), syntax, syntax == Samples.RleUid)).Rgb[1] & 0xFFFFFF;
        Ok("Color stored pixel by pixel", first("RGB", 0, new byte[] { 1, 2, 3, 4, 5, 6 }, Samples.Explicit) == 0x040506); Ok("Color stored plane by plane", first("RGB", 1, new byte[] { 1, 4, 2, 5, 3, 6 }, Samples.Explicit) == 0x040506);
        var half = One(Samples.Simple("1.2.82", "US", 2, 1, 3, "YBR_FULL_422", 8, 8, new byte[] { 76, 150, 85, 255 }, null)); Ok("Color with shared tints", Math.Abs((half.Rgb[0] >> 16 & 255) - 254) <= 2 && (half.Rgb[0] & 255) <= 2 && (half.Rgb[1] & 255) > 60, half.Rgb[0].ToString("X") + " " + half.Rgb[1].ToString("X"));
        var rle = new byte[64 + 12]; rle[0] = 3; for (int c = 0; c < 3; c++) { rle[4 + c * 4] = (byte)(64 + c * 4); rle[64 + c * 4] = 1; rle[65 + c * 4] = (byte)(1 + c); rle[66 + c * 4] = (byte)(4 + c); rle[67 + c * 4] = 128; } Ok("RLE color", first("RGB", 0, rle, Samples.RleUid) == 0x040506);
        var bits = FrameReader.Read(DicomFile.Read(Gray(null, new byte[] { 0x35, 0x01 }, 3, 1, 1, 1, Samples.Explicit, 3)), null); string dots = string.Join(" ", bits.Select(f => string.Join("", f.Raw.Select(v => v.ToString()).ToArray())).ToArray()); Ok("One bit per pixel, with frames that start in the middle of a byte", dots == "101 011 001", dots);
        var high = new Writer(); Samples.Head(high, "1.2.83", "1", 1, "s", "CT", 1); high.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, 1).US(0x00280011, 2).US(0x00280100, 16).US(0x00280101, 12).US(0x00280102, 15).US(0x00280103, 0).Raw(0x7FE00010, "OW", Le(0x123F, 0xFFF0)); var hf = One(high.File(Samples.Explicit)); Ok("Values stored in the upper bits", hf.Raw[0] == 0x123 && hf.Raw[1] == 0xFFF);
        Ok("A JPEG image counts as lossy, also when the file doesn't say so", Lossy(null)); 
    }

    static bool Lossy(Action<Writer> extra) { using (var b = new Bitmap(16, 16)) return One(Samples.Simple("1.2.84", "US", 16, 16, 3, "YBR_FULL_422", 8, 8, Encoders.Windows(b, 90), extra, Samples.Baseline, true)).Lossy; }

    static void EdgeValues()
    {
        // Tables from stored value to real value, and from real value to brightness
        Func<int, int[], Writer> table = (start, v) => new Writer().US(0x00283002, v.Length, start, 16).Raw(0x00283006, "OW", Le(v));
        var lut = One(Gray(w => w.SQ(0x00283000, false, table(10, new[] { 100, 200, 400 })), new byte[] { 0, 10, 11, 12, 200, 0 }, 6, 1)); string got = string.Join(" ", Enumerable.Range(0, 5).Select(i => lut.Value(lut.Stored(i)).ToString()).ToArray()); Ok("Value table, with its ends used beyond it", got == "100 100 200 400 400", got);
        foreach (string kind in new[] { Samples.Explicit, Samples.Implicit })
        {
            var f = One(Gray(w => { var t = new Writer { Explicit = kind == Samples.Explicit }; t.US(0x00283002, 3, 0x10000 - 1000, 16).Raw(0x00283006, "OW", Le(0, 0x8000, 0xFFFF)); w.T(0x00281052, "DS", "-1000").T(0x00281053, "DS", "1").SQ(0x00283010, false, t); }, Le(0, 1, 2), 3, 1, 16, 16, kind)); var b = f.BuildLut(0, 1, false, true); Ok("Brightness table that starts below zero: " + kind, b[0] == 0 && Math.Abs(b[1] - 128) <= 1 && b[2] == 255, b[0] + " " + b[1] + " " + b[2]);
        }
        var plain = One(Gray(null, new byte[4], 2, 2)); plain.VoiFunction = "LINEAR_EXACT"; var x = plain.BuildLut(100, 100, false, false); Ok("Exact linear window: 50 black, 150 white, 100 in the middle", x[50] == 0 && x[150] == 255 && x[100] == 128 && x[51] == 3, x[50] + " " + x[51] + " " + x[100] + " " + x[150]);
        plain.VoiFunction = "SIGMOID"; x = plain.BuildLut(100, 100, false, false); Ok("S-shaped window", x[100] == 128 && x[150] == 225 && x[50] == 30, x[50] + " " + x[100] + " " + x[150]);
        var pad = One(Gray(w => w.US(0x00280120, 0).US(0x00280121, 5), new byte[] { 3, 5, 6, 8 }, 4, 1)); var roi = Measure.Roi(pad, new Mark { Shape = Shape.Box, P = { new PointF(0, 0), new PointF(4, 1) } }); Ok("Filling around the image isn't measured", roi.Count == 2 && roi.Mean == 7, roi.Count + " " + roi.Mean);

        // Some maps have very small values, such as diffusion in mm²/s
        var small = One(Gray(w => w.T(0x00281052, "DS", "0").T(0x00281053, "DS", "0.000001"), Le(1234, 0, 1234, 0), 2, 2, 16, 16)); string point = Measure.ValueAt(small, 0, 0), zero = Measure.ValueAt(small, 1, 0), area = Measure.Describe(small, new Mark { Shape = Shape.Box, P = { new PointF(0, 0), new PointF(2, 2) } });
        Ok("Very small values aren't rounded to zero", point == (0.00123).ToString() && zero == "0", point + " and " + zero); Ok("Nor in an area", area.Contains("Mean " + (0.000617).ToString()), area); Ok("Larger values look as before", Measure.Describe(One(Gray(null, new byte[] { 0, 1, 1, 1 }, 2, 2)), new Mark { Shape = Shape.Box, P = { new PointF(0, 0), new PointF(2, 2) } }).StartsWith("Mean " + (0.75).ToString() + "   SD " + (0.43).ToString()));

        Ok("A narrow window keeps the digits of its level", Measure.Window(1234, 0.05) == "1234" && Measure.Window(12.34, 0.05) == (12.34).ToString() && Measure.Window(0.00123, 0.002) == (0.00123).ToString() && Measure.Window(40, 400) == "40", Measure.Window(1234, 0.05) + " " + Measure.Window(12.34, 0.05));

        // X-rays: whether a size is true or measured at the detector
        Func<string, string, string, string> note = (spacing, detector, how) => One(Samples.Simple("1.2.85", "DX", 4, 4, 1, "MONOCHROME2", 8, 8, new byte[16], w => { w.T(0x00280030, "DS", spacing).T(0x00181164, "DS", detector); if (how != "") w.T(0x00280A02, "CS", how); })).SpacingNote;
        string same = note("0.2\\0.2", "0.2\\0.2", ""), other = note("0.15\\0.15", "0.2\\0.2", ""), geometry = note("0.15\\0.15", "0.2\\0.2", "GEOMETRY"), marker = note("0.2\\0.2", "0.2\\0.2", "FIDUCIAL");
        Ok("The detector's scale is labeled, also when the file repeats it as the image's scale", same == "at detector" && other == "", same + ", " + other); Ok("Corrected scales are labeled", geometry == "corrected for magnification" && marker == "calibrated", geometry + ", " + marker);
    }

    static void EdgeMouse()
    {
        // Angles can be drawn by dragging the first line, or by clicking every point
        var f = One(Samples.Ct(36, Samples.Explicit));
        using (var v = new Viewport { Size = new Size(500, 500), Tool = Tool.Angle })
        {
            v.Show(new SeriesStack(new List<Frame> { f }), 0); Action<string, MouseButtons, double, double> send = (what, b, x, y) => { var at = v.ToScreen(new PointF((float)x, (float)y)); typeof(Viewport).GetMethod("OnMouse" + what, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(v, new object[] { new MouseEventArgs(b, 1, (int)Math.Round(at.X), (int)Math.Round(at.Y), 0) }); };
            Action<double, double> click = (x, y) => { send("Down", MouseButtons.Left, x, y); send("Up", MouseButtons.Left, x, y); }; Func<int> count = () => v.Marks.ContainsKey(f.Key) ? v.Marks[f.Key].Count : 0; Func<Mark> last = () => v.Marks[f.Key].Last();
            click(50, 100); click(50, 200); click(150, 200); Ok("Angle made with three clicks", count() == 1, count().ToString()); if (count() == 1) Near("Its angle", Measure.Degrees(f, last()), 90, 1.5); v.CancelDrawing(); v.Marks.Clear();
            v.Tool = Tool.Cobb; click(50, 60); click(150, 60); click(50, 200); click(150, 100); Ok("Cobb angle made with four clicks", count() == 1, count().ToString()); if (count() == 1) Near("Its angle", Measure.Degrees(f, last()), 45, 1.5); v.CancelDrawing(); v.Marks.Clear();
            v.Tool = Tool.Angle; send("Down", MouseButtons.Left, 50, 100); send("Move", MouseButtons.Left, 50, 150); send("Move", MouseButtons.Left, 50, 200); send("Up", MouseButtons.Left, 50, 200); send("Down", MouseButtons.Right, 90, 90); send("Up", MouseButtons.Right, 90, 90); click(150, 200); Ok("A right click halfway doesn't disturb the angle", count() == 1, count().ToString()); if (count() == 1) Near("Its angle", Measure.Degrees(f, last()), 90, 1.5); v.CancelDrawing(); v.Marks.Clear();
            v.Tool = Tool.Length; click(50, 50); Ok("A plain click still leaves no length", count() == 0);
        }
    }

    // Runs with the other window tests, on the hidden desktop
    static void EdgeWindows()
    {
        // Images without a number, loaded by several threads at once. The first ones are the largest, so they finish last.
        var paths = Enumerable.Range(0, 12).Select(n => { int side = n < 4 ? 1500 : 8; return Save("unnumbered\\" + n.ToString("00") + ".dcm", Samples.Simple("1.2.90." + n, "OT", side, side, 1, "MONOCHROME2", 8, 8, new byte[side * side], w => w.T(0x0020000E, "UI", "1.2.90").T(0x00200013, "IS", "").T(0x0020000D, "UI", "1.2.9"))); }).ToArray();
        var s = new Studies(); Open(s, paths);
        using (var v = new ViewerPanel(s, s.Items, form)) { bool there = Until(() => v.Views[0].Stack != null, 15000); string got = there ? string.Join(" ", Enumerable.Range(0, v.Views[0].Stack.Count).Select(n => v.Views[0].Stack[n].Source.Name.Substring(0, 2)).ToArray()) : v.Views[0].Message; Ok("Images without a number keep the order of their files", got == "00 01 02 03 04 05 06 07 08 09 10 11", got); }

        // A file with a brightness table instead of a window
        s = new Studies(); Open(s, Save("table.dcm", Gray(w => w.SQ(0x00283010, false, new Writer().US(0x00283002, 3, 0, 16).Raw(0x00283006, "OW", Le(0, 0x8000, 0xFFFF))), new byte[] { 0, 1, 2, 2 }, 2, 2)));
        using (var v = new ViewerPanel(s, s.Items, form))
        {
            bool there = Until(() => v.Views[0].Stack != null, 15000); var a = v.Views[0]; Ok("A file's own brightness table is used at first", there && a.UseVoiLut, a.Message); a.SetWindow(1, 1); Ok("Changing the window leaves the table", !a.UseVoiLut); v.Key(Keys.D0); Ok("0 goes back to the file's own table", a.UseVoiLut);
            a.SetWindow(1, 1); All(v).OfType<ToolStrip>().SelectMany(t => t.Items.OfType<ToolStripDropDownButton>()).SelectMany(m => m.DropDownItems.OfType<ToolStripMenuItem>()).First(i => i.Text == "From the file").PerformClick(); Ok("So does the menu", a.UseVoiLut);
        }
        s = new Studies(); Open(s, Save("both.dcm", Gray(w => w.T(0x00281050, "DS", "2").T(0x00281051, "DS", "3").SQ(0x00283010, false, new Writer().US(0x00283002, 3, 0, 16).Raw(0x00283006, "OW", Le(0, 0x8000, 0xFFFF))), new byte[] { 0, 1, 2, 2 }, 2, 2)));
        using (var v = new ViewerPanel(s, s.Items, form)) { bool there = Until(() => v.Views[0].Stack != null, 15000); var a = v.Views[0]; bool first = a.UseVoiLut; a.SetWindow(9, 9); v.Key(Keys.D0); Ok("With both a window and a table, 0 gives the picture as it opened", there && !first && !a.UseVoiLut && a.Center == 2 && a.WindowWidth == 3, first + " " + a.UseVoiLut + " " + a.Center); }
    }
}
