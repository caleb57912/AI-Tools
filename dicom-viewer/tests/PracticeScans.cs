using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

// Draws the practice scans that come with the app. Every picture is computed from formulas, so there is no real patient in any of them.
// Run with:  Tests.exe practice <new folder> <opj_compress.exe>     OpenJPEG is only needed for the JPEG 2000 ones.
static class PracticeScans
{
    const string Root = "1.2.826.0.1.3680043.10.999.9."; static string folder, opj;

    public static void Make(string to, string openJpeg)
    {
        folder = Path.GetFullPath(to); opj = Path.GetFullPath(openJpeg); if (Directory.Exists(folder)) throw new IOException("Choose a folder that doesn't exist yet."); Directory.CreateDirectory(folder);
        Chest(); Head(); Xray(); Breast(); Ultrasound(); Vessels(); Pet(); Bones(); Skin();
        string zip = Path.Combine(folder, "practice.zip"); using (var z = new ZipArchive(File.Create(zip), ZipArchiveMode.Create)) foreach (var f in Directory.GetFiles(folder, "*.dcm", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        { var e = z.CreateEntry(f.Substring(folder.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal); e.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); using (var s = e.Open()) { var b = File.ReadAllBytes(f); s.Write(b, 0, b.Length); } }
        foreach (var d in Directory.GetDirectories(folder)) Console.WriteLine(Path.GetFileName(d) + ": " + Directory.GetFiles(d).Length + " files, " + Directory.GetFiles(d).Sum(f => new FileInfo(f).Length) / 1024 + " KB"); Console.WriteLine("zip: " + new FileInfo(zip).Length / 1024 + " KB");
    }

    // ---- Writing files ----

    static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    static string N(params double[] v) { return string.Join("\\", v.Select(x => N(x)).ToArray()); }

    // study.series: which made-up study and series the file belongs to
    static Writer Start(int study, int series, int image, string kind, string modality, string name, string date, string studyText, string seriesText)
    {
        return new Writer().T(0x00080005, "CS", "ISO_IR 100").T(0x00080016, "UI", kind).T(0x00080018, "UI", Root + study + "." + series + "." + image).T(0x00080020, "DA", date).T(0x00080021, "DA", date).T(0x00080022, "DA", date).T(0x00080030, "TM", "100000").T(0x00080031, "TM", "100000").T(0x00080032, "TM", "101500").T(0x00080060, "CS", modality)
            .T(0x00080070, "LO", "Computer-made").T(0x00081030, "LO", studyText).T(0x0008103E, "LO", seriesText).T(0x00100010, "PN", "PRACTICE^" + name).T(0x00100020, "LO", "PRACTICE-" + modality).T(0x00100030, "DA", "19700101").T(0x00100040, "CS", "O").T(0x00104000, "LT", "Practice scan made by a computer. Not a real patient.");
    }
    static Writer Ids(Writer w, int study, int series, int image) { return w.T(0x0020000D, "UI", Root + study).T(0x0020000E, "UI", Root + study + "." + series).T(0x00200011, "IS", series.ToString()).T(0x00200013, "IS", image.ToString()); }
    static Writer Plane(Writer w, int study, Vec first, double px) { return w.T(0x00200032, "DS", N(first.X, first.Y, first.Z)).T(0x00200037, "DS", "1\\0\\0\\0\\1\\0").T(0x00200052, "UI", Root + study + ".77"); }
    static Writer Gray(Writer w, int wide, int high, int bits, string photo = "MONOCHROME2") { return w.US(0x00280010, high).US(0x00280011, wide).US(0x00280100, bits > 8 ? 16 : 8).US(0x00280101, bits).US(0x00280102, bits - 1).US(0x00280103, 0); }
    static void Put(string dir, string name, byte[] file) { string d = Path.Combine(folder, dir); Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, name + ".dcm"), file); }
    static byte[] Bytes(ushort[] p) { var b = new byte[p.Length * 2]; Buffer.BlockCopy(p, 0, b, 0, b.Length); return b; }

    // JPEG 2000 made by OpenJPEG
    static byte[] Jpeg2000(byte[] planes, int w, int h, int parts, int bits, string options)
    {
        string t = Path.Combine(folder, Guid.NewGuid().ToString("N")); File.WriteAllBytes(t + ".rawl", planes);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(opj, "-i \"" + t + ".rawl\" -o \"" + t + ".j2k\" -F " + w + "," + h + "," + parts + "," + bits + ",u " + options) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new IOException("OpenJPEG failed"); }
        var r = File.ReadAllBytes(t + ".j2k"); File.Delete(t + ".rawl"); File.Delete(t + ".j2k"); return r;
    }

    // ---- Math ----

    static double Sq(double v) { return v * v; }
    static double Ball(Vec p, double x, double y, double z, double rx, double ry, double rz) { return Sq((p.X - x) / rx) + Sq((p.Y - y) / ry) + Sq((p.Z - z) / rz); }   // below 1: inside
    static double Mix(double a, double b, double t) { t = Math.Max(0, Math.Min(1, t)); return a + (b - a) * t; }
    static double Bell(Random r) { return Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()); }
    static double Hash(int x, int y, int seed) { uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177); h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216.0; }
    static double Smooth(double x, double y, int seed) { int i = (int)Math.Floor(x), j = (int)Math.Floor(y); double u = x - i, v = y - j; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v); return Mix(Mix(Hash(i, j, seed), Hash(i + 1, j, seed), u), Mix(Hash(i, j + 1, seed), Hash(i + 1, j + 1, seed), u), v); }
    static double Cloud(double x, double y, int seed) { double s = 0, a = 0.5; for (int i = 0; i < 5; i++) { s += a * Smooth(x, y, seed + i); x *= 2; y *= 2; a /= 2; } return s; }

    // ---- CT of the chest, also used for the X-ray ----

    struct Tube { public Vec A, B; public double R0, R1; }
    static List<Tube> tubes;
    static List<Tube> Branches()
    {
        var all = new List<Tube>(); var rnd = new Random(11);
        foreach (int side in new[] { -1, 1 }) for (int i = 0; i < 26; i++)
        {
            var hilum = new Vec(side * 34, 8, 5); double a = rnd.NextDouble() * Math.PI * 2, up = rnd.NextDouble() * 2 - 1; var at = hilum; var way = new Vec(side * (0.55 + 0.5 * rnd.NextDouble()), Math.Cos(a) * 0.75, up); double r = 3.6;
            for (int k = 0; k < 4; k++) { double len = 26 - k * 4; way = way * (1 / way.Length); var to = at + way * len; all.Add(new Tube { A = at, B = to, R0 = r, R1 = r * 0.72 }); at = to; r *= 0.72; way = way + new Vec(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5) * 0.9; }
        }
        return all;
    }
    static double Near(Vec p, Tube t) { var d = t.B - t.A; double k = Math.Max(0, Math.Min(1, ((p.X - t.A.X) * d.X + (p.Y - t.A.Y) * d.Y + (p.Z - t.A.Z) * d.Z) / (d.Length * d.Length))); return (p - (t.A + d * k)).Length - (t.R0 + (t.R1 - t.R0) * k); }

    // Density at a point: +X is the patient's left, +Y the back, +Z the head
    static double Chest(Vec p, double nodule)
    {
        double shoulder = p.Z > 90 ? 1 + (p.Z - 90) / 500 : 1, body = Math.Sqrt(Sq(p.X / (172 * shoulder)) + Sq(p.Y / 118)); if (body > 1) return -1000; if (body > 0.985) return 20;
        double fat = 0.93 - 0.02 * Math.Sin(p.X / 22); if (body > fat) return -100;
        // Spine
        double z = ((p.Z % 26) + 26) % 26; bool disc = z < 5; double spine = Sq(p.X / 19) + Sq((p.Y - 58) / 15); if (spine < 1) return disc ? 80 : spine > 0.78 ? 520 : 190;
        if (Sq(p.X / 9) + Sq((p.Y - 80) / 8) < 1) return 15; double arch = Sq(p.X / 14) + Sq((p.Y - 81) / 13); if (arch < 1) return 480; if (Math.Abs(p.X) < 3.5 && p.Y > 90 && p.Y < 106 && !disc) return 420; if (Math.Abs(p.Y - 78) < 4 && Math.Abs(p.X) < 34 && !disc && z < 18) return 400;
        // Ribs slope down toward the front
        double ring = Math.Sqrt(Sq(p.X / 142) + Sq(p.Y / 93)); if (ring > 0.965 && ring < 1.045 && p.Y > -78) { double q = p.Z - (p.Y - 60) * 0.42, part = (((q % 27) + 27) % 27) / 27; if (part < 0.4) return ring > 0.98 && ring < 1.03 && part > 0.07 && part < 0.33 ? 230 : 560; }
        if (Math.Abs(p.X) < 16 && Math.Abs(p.Y + 94) < 5 && p.Z > -60) return Math.Abs(p.X) > 13 || Math.Abs(p.Y + 94) > 3.4 ? 420 : 160;
        // Windpipe and its two branches
        if (p.Z > 12 && Sq(p.X) + Sq(p.Y - 18) < 64) return -990; if (p.Z <= 12 && p.Z > -14) foreach (int s in new[] { -1, 1 }) if (Sq(p.X - s * (12 - p.Z) * 1.15) + Sq(p.Y - 18) < 40) return -990;
        // Large vessels, filled with contrast
        if (p.Z < 62 && Sq(p.X - 22) + Sq(p.Y - 40) < 150) return 210; if (p.Z > -20 && p.Z < 62 && Sq(p.X + 16) + Sq(p.Y + 22) < 210) return 215; if (p.Z >= 50 && p.Z < 74) { double t = (p.Y + 22) / 62; if (t > -0.2 && t < 1.2 && Math.Abs(p.X - Mix(-16, 22, t)) < 12) return 212; } if (Sq(p.X + 32) + Sq(p.Y + 12) < 80 && p.Z > -20) return 260;
        if (Ball(p, 14, 0, 0, 34, 13, 12) < 1) return 235;
        // Heart: muscle around two filled chambers
        double heart = Ball(p, 24, -26, -62, 58, 46, 50); if (heart < 1) return Ball(p, 42, -20, -66, 27, 24, 34) < 1 ? 205 : Ball(p, 2, -36, -62, 25, 25, 32) < 1 ? 235 : heart > 0.93 ? -70 : 95;
        // Liver and stomach under the diaphragm
        double dome = -98 + 34 * Math.Sqrt(Math.Max(0, 1 - Sq((p.X + 62) / 92) - Sq(p.Y / 95))), left = -112 + 30 * Math.Sqrt(Math.Max(0, 1 - Sq((p.X - 72) / 74) - Sq(p.Y / 95)));
        if (p.X < 18 && p.Z < dome && ring < 0.95) return 105; if (p.X >= 18 && p.Z < left && ring < 0.95) return Ball(p, 66, -34, -132, 34, 26, 22) < 1 ? (p.Y < -40 ? -950 : 25) : Ball(p, 92, 36, -134, 28, 34, 24) < 1 ? 120 : -90;
        // Lungs
        foreach (int s in new[] { -1, 1 })
        {
            double lung = Sq((p.X - s * 80) / 57) + Sq((p.Y - 2) / 86) + (p.Z > 0 ? Sq(p.Z / 138) : 0); if (lung >= 1 || Math.Abs(p.X) < 26) continue;
            if (nodule > 0 && (p - new Vec(-88, -28, 25)).Length < nodule * (1 + 0.12 * Math.Sin(Math.Atan2(p.Y + 28, p.X + 88) * 5))) return 45;
            double near = 99; foreach (var t in tubes) if (Math.Abs(p.X - t.A.X) < 34 && Math.Abs(p.Y - t.A.Y) < 34 && Math.Abs(p.Z - t.A.Z) < 34) near = Math.Min(near, Near(p, t));
            if (near < 0) return 60; return -865 + 22 * Math.Sin(p.X / 17) * Math.Sin(p.Y / 21);
        }
        return p.Y < -40 || Math.Abs(p.X) < 40 ? -85 : 55;
    }

    static ushort[] ChestSlice(double z, double nodule, int seed, int n, double px)
    {
        var o = new ushort[n * n]; double first = -(n - 1) * px / 2; var rnd = new Random(seed);
        var v = new double[n * n]; Parallel.For(0, n, y => { for (int x = 0; x < n; x++) { double s = 0; for (int k = 0; k < 4; k++) s += Chest(new Vec(first + (x + (k % 2 - 0.5) / 2) * px, first + (y + (k / 2 - 0.5) / 2) * px, z), nodule); v[y * n + x] = s / 4; } });
        for (int i = 0; i < o.Length; i++) o[i] = (ushort)Math.Max(0, Math.Min(4095, v[i] + 1024 + (v[i] > -995 ? Bell(rnd) * 7 : 0))); return o;
    }

    static void Chest()
    {
        tubes = Branches(); const int n = 256; const double px = 1.45; double first = -(n - 1) * px / 2;
        foreach (bool old in new[] { false, true })
        {
            int count = old ? 30 : 60; double dz = old ? 10 : 5; int study = old ? 2 : 1; string date = old ? "20250210" : "20260214";
            for (int i = 0; i < count; i++)
            {
                double z = -155 + i * dz; var p = ChestSlice(z, old ? 5 : 8, i + study * 1000, n, px);
                var w = Start(study, 1, i + 1, "1.2.840.10008.5.1.4.1.1.2", "CT", "CHEST CT", date, old ? "CHEST CT, ONE YEAR EARLIER" : "CHEST CT", "Axial, contrast").T(0x00180050, "DS", N(dz)).T(0x00180060, "DS", "120").T(0x00181151, "IS", "210");
                Plane(Ids(w, study, 1, i + 1), 1, new Vec(first, first, z), px); w.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, n).US(0x00280011, n).T(0x00280030, "DS", N(px, px)).US(0x00280100, 16).US(0x00280101, 12).US(0x00280102, 11).US(0x00280103, 0).T(0x00281050, "DS", "40\\-600").T(0x00281051, "DS", "400\\1500").T(0x00281052, "DS", "-1024").T(0x00281053, "DS", "1").T(0x00281054, "LO", "HU");
                w.Pieces(old ? Encoders.Lossless(p, n, n, 12, 1) : Encoders.JpegLs(p, n, n, 12)); Put(old ? "ct/older" : "ct/new", (i + 1).ToString("000"), w.File(old ? Samples.Lossless : Samples.Ls));
            }
        }
        // A report and a letter
        Func<string, Writer> name = t => new Writer().T(0x00080100, "SH", "1").T(0x00080102, "SH", "99PRACTICE").T(0x00080104, "LO", t); Func<string, string, Writer> text = (a, b) => new Writer().T(0x0040A040, "CS", "TEXT").SQ(0x0040A043, false, name(a)).T(0x0040A160, "UT", b);
        var r = Ids(Named(1, 90, "SR", "Practice report", "1.2.840.10008.5.1.4.1.1.88.11"), 1, 90, 1);
        r.T(0x0040A040, "CS", "CONTAINER").SQ(0x0040A043, false, name("Practice report: not a real patient")).SQ(0x0040A730, false, text("Findings", "Rounded nodule in the right upper lung. It was smaller one year earlier."), text("Practice", "Find the nodule, measure it in both studies, and compare."), new Writer().T(0x0040A040, "CS", "NUM").SQ(0x0040A043, false, name("Diameter")).SQ(0x0040A300, false, new Writer().SQ(0x004008EA, false, name("mm")).T(0x0040A30A, "DS", "16"))); Put("ct", "report", r.File(Samples.Explicit));
        var d = Ids(Named(1, 91, "DOC", "Practice letter (PDF)", "1.2.840.10008.5.1.4.1.1.104.1"), 1, 91, 1).Raw(0x00420011, "OB", Samples.Pdf()).T(0x00420012, "LO", "application/pdf"); Put("ct", "letter", d.File(Samples.Explicit));
    }
    static Writer Named(int study, int series, string modality, string text, string kind)
    {
        return new Writer().T(0x00080005, "CS", "ISO_IR 100").T(0x00080016, "UI", kind).T(0x00080018, "UI", Root + study + "." + series + ".1").T(0x00080020, "DA", "20260214").T(0x00080030, "TM", "100000").T(0x00080060, "CS", modality).T(0x00081030, "LO", "CHEST CT").T(0x0008103E, "LO", text).T(0x00100010, "PN", "PRACTICE^CHEST CT").T(0x00100020, "LO", "PRACTICE-CT").T(0x00100030, "DA", "19700101").T(0x00100040, "CS", "O");
    }

    // ---- X-ray: the same chest, looked through from back to front ----

    static void Xray()
    {
        const int n = 900; const double px = 0.42; var sum = new double[n * n];
        Parallel.For(0, n, y => { for (int x = 0; x < n; x++) { double s = 0, px_ = (x - n / 2) * px, z = 165 - y * px; for (double d = -120; d <= 120; d += 1.5) { double hu = Chest(new Vec(px_, d, z), 8); s += Math.Max(0, (hu + 1000) / 1000) * (hu > 150 ? 1.5 : 1); } sum[y * n + x] = s * 1.5; } });
        var rnd = new Random(3); var o = new ushort[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double v = sum[y * n + x], ball = Sq(x - 90) + Sq(y - 800); if (ball < Sq(30)) v += 260 * Math.Sqrt(1 - ball / 900); o[y * n + x] = (ushort)Math.Max(0, Math.Min(4095, 4000 * (1 - Math.Exp(-v / 150)) + Bell(rnd) * 9)); }
        var w = Start(3, 1, 1, "1.2.840.10008.5.1.4.1.1.1", "CR", "CHEST X-RAY", "20260214", "CHEST X-RAY, 25 MM BALL AT LOWER LEFT", "Front view").T(0x00180060, "DS", "110"); Ids(w, 3, 1, 1).T(0x00200020, "CS", "L\\F"); w.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2"); Gray(w, n, n, 12).T(0x00281050, "DS", "2300").T(0x00281051, "DS", "3200");
        w.Pieces(Jpeg2000(Bytes(o), n, n, 1, 12, "-I -r 8")); Put("xray", "front", w.File("1.2.840.10008.1.2.4.91"));
    }

    // ---- MRI of the head ----

    static int Tissue(Vec p)   // 0 air, 1 scalp, 2 bone, 3 fluid, 4 gray, 5 white, 6 deep gray, 7 spot
    {
        double head = Math.Sqrt(Ball(p, 0, 0, 0, 78, 98, 92)); if (head > 1) return 0; if (head > 0.945) return 1; if (head > 0.885) return 2;
        double a = Math.Atan2(p.Y, p.X), fold = 0.035 * Math.Sin(17 * a + 3 * Math.Sin(p.Z / 13)) + 0.025 * Math.Sin(29 * a - p.Z / 6 + 2 * Math.Sin(3 * a)); if (head > 0.85 + 0.6 * Math.Min(0, fold)) return 3;
        if (Math.Abs(p.X) < 1.6 && (p.Y < -38 || p.Y > 46 || p.Z > 34)) return 3;
        double t = (p.Y + 6) / 42; foreach (int s in new[] { -1, 1 }) if (Math.Abs(t) < 1 && Math.Abs(p.Z - 12) < 15 * (1 - t * t * 0.6) && Math.Abs(p.X - s * (7 + 9 * t * t + (t > 0 ? 8 * t : 0))) < 5.5 * Math.Sqrt(1 - t * t) + 1) return 3;
        if (Math.Abs(p.X) < 2.2 && Math.Abs(p.Y - 4) < 13 && p.Z < 6 && p.Z > -14) return 3; if (Ball(p, 34, 24, 26, 7, 6, 7) < 1) return 7;
        foreach (int s in new[] { -1, 1 }) { if (Ball(p, s * 14, 12, 4, 9, 14, 10) < 1) return 6; if (Ball(p, s * 27, -4, 4, 6.5, 19, 13) < 1) return 6; }
        return head > 0.72 + 2.1 * fold ? 4 : 5;
    }

    static void Head()
    {
        const int n = 256; const double px = 0.9, dz = 5; double first = -(n - 1) * px / 2; double[][] shades = { new[] { 0, 900, 60, 130, 420, 640, 480, 330.0 }, new[] { 0, 520, 50, 1000, 520, 330, 400, 860.0 } };
        for (int s = 0; s < 2; s++) for (int i = 0; i < 30; i++)
        {
            double z = -62 + i * dz; var v = new double[n * n]; Parallel.For(0, n, y => { for (int x = 0; x < n; x++) { double t = 0; for (int k = 0; k < 9; k++) t += shades[s][Tissue(new Vec(first + (x + (k % 3 - 1) / 3.0) * px, first + (y + (k / 3 - 1) / 3.0) * px, z))]; v[y * n + x] = t / 9; } });
            var rnd = new Random(i + s * 99); var o = new ushort[n * n]; for (int j = 0; j < o.Length; j++) { double shade = 1 + 0.12 * Math.Sin(j % n / 90.0) * Math.Cos(j / n / 110.0), a = v[j] * shade + Bell(rnd) * 10, b = Bell(rnd) * 10; o[j] = (ushort)Math.Min(4095, Math.Sqrt(a * a + b * b)); }
            var w = Start(4, s + 1, i + 1, "1.2.840.10008.5.1.4.1.1.4", "MR", "HEAD MRI", "20260214", "HEAD MRI", s == 0 ? "Axial T1" : "Axial T2").T(0x00180050, "DS", N(dz)); Plane(Ids(w, 4, s + 1, i + 1), 4, new Vec(first, first, z), px); w.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, n).US(0x00280011, n).T(0x00280030, "DS", N(px, px)).US(0x00280100, 16).US(0x00280101, 12).US(0x00280102, 11).US(0x00280103, 0).T(0x00281050, "DS", s == 0 ? "430" : "480").T(0x00281051, "DS", s == 0 ? "860" : "1000");
            w.Pieces(s == 0 ? Jpeg2000(Bytes(o), n, n, 1, 12, "") : Encoders.Rle(o)); Put(s == 0 ? "mri/t1" : "mri/t2", (i + 1).ToString("000"), w.File(s == 0 ? "1.2.840.10008.1.2.4.90" : Samples.RleUid));
        }
    }

    // ---- Mammogram ----

    static void Breast()
    {
        const int wide = 620, high = 820;
        foreach (bool left in new[] { false, true })
        {
            var o = new ushort[wide * high]; var rnd = new Random(left ? 5 : 6); int seed = left ? 40 : 60;
            for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++)
            {
                double e = Sq(x / 500.0) + Sq((y - 410) / 370.0), v = 60; if (e < 1)
                {
                    double depth = Math.Sqrt(1 - e), lump = Math.Max(0, 1 - e * 1.25), c = Cloud(x / 95.0, y / 95.0, seed), strands = Math.Pow(1 - Math.Abs(2 * Cloud(x / 60.0 + 3 * c, y / 130.0, seed + 9) - 0.97), 9); v = 420 + 900 * Math.Min(1, depth * 2.2) + lump * 2100 * Math.Max(0, c - 0.36) + 650 * strands * depth; if (e > 0.985) v += 260;
                    if (left) { double m = Math.Sqrt(Sq(x - 235) + Sq(y - 330)) / (21 + 3 * Math.Sin(7 * Math.Atan2(y - 330, x - 235))); v += 900 * Math.Max(0, 1 - m * m * 0.8); }
                    else foreach (var q in new[] { new Point(250, 480), new Point(262, 473), new Point(271, 489), new Point(256, 495), new Point(281, 477), new Point(266, 503), new Point(243, 491) }) { double m = Sq(x - q.X) + Sq(y - q.Y); if (m < 9) v += 1500 * (1 - m / 9); }
                }
                o[y * wide + (left ? x : wide - 1 - x)] = (ushort)Math.Max(0, Math.Min(4095, v + Bell(rnd) * 14));
            }
            var w = Gray(Mammo(left), wide, high, 12).T(0x00281050, "DS", "1500").T(0x00281051, "DS", "2800");
            w.Pieces(Encoders.JpegLs(o, wide, high, 12)); Put("mammogram", left ? "left" : "right", w.File(Samples.Ls));
        }
    }
    static Writer Mammo(bool left)
    {
        int s = left ? 2 : 1; var w = Start(5, s, 1, "1.2.840.10008.5.1.4.1.1.1.2", "MG", "MAMMOGRAM", "20260214", "MAMMOGRAM", left ? "Left, from above" : "Right, from above").T(0x00181164, "DS", "0.27\\0.27"); Ids(w, 5, s, 1).T(0x00200020, "CS", left ? "A\\R" : "P\\L").T(0x00200062, "CS", left ? "L" : "R").US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2"); return w;
    }

    // ---- Ultrasound clip ----

    static void Ultrasound()
    {
        const int wide = 640, high = 480, frames = 24, na = 260, nr = 420; var speck = new double[na, nr]; var rnd = new Random(8); for (int a = 0; a < na; a++) for (int r = 0; r < nr; r++) speck[a, r] = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) / 1.25;
        var parts = new List<byte[]>();
        for (int f = 0; f < frames; f++) using (var b = new Bitmap(wide, high, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            double beat = Math.Sin(f * 2 * Math.PI / frames), rx = 62 + 6 * beat, ry = 46 + 5 * beat; var line = new byte[wide * 3 * high];
            Parallel.For(0, high, y => { for (int x = 0; x < wide; x++)
            {
                double dx = x - 320, dy = y + 30, r = Math.Sqrt(dx * dx + dy * dy), a = Math.Atan2(dx, dy); double v = 0; if (Math.Abs(a) < 0.62 && r > 70 && r < 488)
                {
                    double u = (a + 0.62) / 1.24 * (na - 2), q = (r - 70) / 418 * (nr - 2); int i = (int)u, j = (int)q; double s = Mix(Mix(speck[i, j], speck[i + 1, j], u - i), Mix(speck[i, j + 1], speck[i + 1, j + 1], u - i), q - j);
                    double e = Math.Sqrt(Sq((x - 300) / rx) + Sq((y - 235) / ry)), tissue = 62 + 40 * Cloud(x / 70.0, y / 55.0, 4) + (y < 95 + 5 * Math.Sin(x / 40.0) ? 26 : 0); foreach (double layer in new[] { 78.0, 96, 128 }) tissue += 85 * Math.Exp(-Sq((y - layer - 5 * Math.Sin(x / 60.0 + layer)) / 2.2));
                    if (e < 1) tissue = 3; else if (e < 1.08) tissue = 165; else if (y > 235 && Math.Abs(x - 300 - (y - 235) * (300 - 320) / 265.0) < rx * 0.85) tissue *= 1.55; double solid = Sq((x - 455) / 30.0) + Sq((y - 290) / 22.0); if (solid < 1) tissue = 38; else if (y > 290 && Math.Abs(x - 455 - (y - 290) * 0.42) < 26) tissue *= 0.6;
                    v = tissue * (0.35 + 0.75 * s) * (1 - (r - 70) / 900);
                }
                byte g = (byte)Math.Max(0, Math.Min(255, v)); int at = (y * wide + x) * 3; line[at] = line[at + 1] = line[at + 2] = g;
            } });
            var d = b.LockBits(new Rectangle(0, 0, wide, high), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat); for (int y = 0; y < high; y++) System.Runtime.InteropServices.Marshal.Copy(line, y * wide * 3, d.Scan0 + y * d.Stride, wide * 3); b.UnlockBits(d);
            using (var g = Graphics.FromImage(b)) using (var font = new Font("Segoe UI", 15, GraphicsUnit.Pixel)) { g.DrawString("PRACTICE", font, Brushes.Goldenrod, 540, 440); using (var bar = new LinearGradientBrush(new Rectangle(604, 60, 14, 160), Color.White, Color.Black, 90f)) g.FillRectangle(bar, 604, 60, 14, 160); } parts.Add(Encoders.Windows(b, 82));
        }
        var w = Start(6, 1, 1, "1.2.840.10008.5.1.4.1.1.3.1", "US", "ULTRASOUND", "20260214", "ULTRASOUND CLIP", "Fluid-filled cyst, moving").T(0x00180040, "IS", "12"); w.SQ(0x00186011, false, new Writer().UL(0x00186018, 0).UL(0x0018601A, 0).UL(0x0018601C, 600).UL(0x0018601E, 479).US(0x00186024, 3).US(0x00186026, 3).FD(0x0018602C, 0.025).FD(0x0018602E, 0.025));
        Ids(w, 6, 1, 1).US(0x00280002, 3).T(0x00280004, "CS", "YBR_FULL_422").US(0x00280006, 0).T(0x00280008, "IS", frames.ToString()); Gray(w, wide, high, 8).Pieces(parts.ToArray()); Put("ultrasound", "clip", w.File(Samples.Baseline));
    }

    // ---- Vessels filling with contrast ----

    class Twig { public PointF A, B; public float Wide; public double Start, End; }
    static void Grow(List<Twig> all, Random r, PointF at, double way, double wide, double start, int level)
    {
        double len = 0; int steps = level == 0 ? 9 : 5 + r.Next(4); for (int i = 0; i < steps; i++) { way += (r.NextDouble() - 0.5) * 0.35; double step = 15 - level; var to = new PointF((float)(at.X + Math.Cos(way) * step), (float)(at.Y + Math.Sin(way) * step)); all.Add(new Twig { A = at, B = to, Wide = (float)wide, Start = start + len, End = start + len + step }); at = to; len += step; wide *= 0.965; if (level < 4 && i > 1 && r.NextDouble() < 0.33) Grow(all, r, at, way + (r.Next(2) * 2 - 1) * (0.5 + r.NextDouble() * 0.5), wide * 0.68, start + len, level + 1); }
        if (level < 4) foreach (int s in new[] { -1, 1 }) Grow(all, r, at, way + s * (0.3 + r.NextDouble() * 0.35), wide * 0.74, start + len, level + 1);
    }

    static void Vessels()
    {
        const int n = 400, frames = 20; var tree = new List<Twig>(); Grow(tree, new Random(21), new PointF(205, -5), 1.5, 13, 0, 0); double longest = tree.Max(t => t.End); foreach (var t in tree.Where(t => t.Wide > 8 && t.Start > 55).OrderBy(t => t.Start).Take(1)) t.Wide *= 0.4f; var parts = new List<byte[]>();
        for (int f = 0; f < frames; f++) using (var b = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            double fill = longest * Math.Min(1, f / 9.0), clear = f > 13 ? (f - 13) / 9.0 : 0; using (var g = Graphics.FromImage(b)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Black); foreach (var t in tree.Where(t => t.Start < fill).OrderBy(t => t.Wide)) using (var pen = new Pen(Color.FromArgb((int)(Math.Min(255, 90 + t.Wide * 15) * (1 - clear)), (int)(Math.Min(255, 90 + t.Wide * 15) * (1 - clear)), (int)(Math.Min(255, 90 + t.Wide * 15) * (1 - clear))), t.Wide) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, t.A, t.B); }
            var rnd = new Random(f); var o = new ushort[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { double back = 690 + 110 * Cloud(x / 120.0, y / 120.0, 2) - 130 * Math.Exp(-Sq((x - 90) / 34.0)) - 45 * (Math.Sin((y + x * 0.3) / 13.0) > 0.45 ? 1 : 0); o[y * n + x] = (ushort)Math.Max(0, Math.Min(1023, back - b.GetPixel(x, y).G * 1.9 + Bell(rnd) * 5)); } parts.Add(Encoders.JpegLs(o, n, n, 10));
        }
        var w = Start(7, 1, 1, "1.2.840.10008.5.1.4.1.1.12.1", "XA", "ANGIOGRAM", "20260214", "ANGIOGRAM", "Contrast run").T(0x00180040, "IS", "8"); Ids(w, 7, 1, 1).US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").T(0x00280008, "IS", frames.ToString()); Gray(w, n, n, 10).T(0x00281050, "DS", "520").T(0x00281051, "DS", "820").Pieces(parts.ToArray()); Put("angiogram", "run", w.File(Samples.Ls));
    }

    // ---- PET ----

    static double Uptake(Vec p)   // in SUV
    {
        double body = Sq(p.X / 170) + Sq(p.Y / 112); if (p.Z > 150) body = Ball(p, 0, 0, 215, 76, 92, 92); if (p.Z > 118 && p.Z <= 150) body = Sq(p.X / 58) + Sq(p.Y / 58); if (body > 1) return 0;
        if (p.Z > 150) return body < 0.72 ? (body > 0.4 ? 9 : 6.5) : 0.8;
        double v = 0.75; foreach (int s in new[] { -1, 1 }) { if (Ball(p, s * 80, 0, 40, 55, 84, 80) < 1) v = 0.35; if (Ball(p, s * 58, 42, -110, 19, 17, 38) < 1) v = Ball(p, s * 52, 42, -110, 8, 8, 20) < 1 ? 9 : 3; }
        if (Ball(p, -62, -8, -70, 82, 78, 46) < 1) v = 2.3; double heart = Ball(p, 36, -26, -2, 40, 34, 36); if (heart < 1) v = heart > 0.42 ? 5.2 : 1.6; if (Ball(p, 0, -20, -235, 32, 26, 26) < 1) v = 14;
        if (Ball(p, -88, -28, 62, 10, 10, 10) < 1) v = 8.5; if (Ball(p, -16, 6, 52, 8, 8, 8) < 1) v = 6; return v;
    }

    static void Pet()
    {
        const int n = 128; const double px = 3.6, dz = 6; const int count = 92; double first = -(n - 1) * px / 2; var vol = new double[count][];
        Parallel.For(0, count, k => { var v = new double[n * n]; for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) v[y * n + x] = Uptake(new Vec(first + x * px, first + y * px, -260 + k * dz)); for (int pass = 0; pass < 2; pass++) { var o = new double[n * n]; for (int y = 1; y < n - 1; y++) for (int x = 1; x < n - 1; x++) { double s = 0; for (int j = -1; j < 2; j++) for (int i = -1; i < 2; i++) s += v[(y + j) * n + x + i] * (2 - Math.Abs(i)) * (2 - Math.Abs(j)); o[y * n + x] = s / 16; } v = o; } vol[k] = v; });
        for (int k = 0; k < count; k++)
        {
            var rnd = new Random(k); var o = new ushort[n * n]; for (int i = 0; i < o.Length; i++) { double v = (vol[Math.Max(0, k - 1)][i] + 2 * vol[k][i] + vol[Math.Min(count - 1, k + 1)][i]) / 4; if (v > 0.02) v = Math.Max(0, v + Bell(rnd) * 0.06 * Math.Sqrt(v + 0.3)); o[i] = (ushort)Math.Min(32767, v / 5.5267 * 10000); }
            var w = Start(8, 1, k + 1, "1.2.840.10008.5.1.4.1.1.128", "PT", "PET", "20260214", "PET, SKULL TO THIGH", "Corrected").T(0x00101030, "DS", "70").T(0x00180050, "DS", N(dz)); Plane(Ids(w, 8, 1, k + 1), 8, new Vec(first, first, -260 + k * dz), px);
            w.US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME2").US(0x00280010, n).US(0x00280011, n).T(0x00280030, "DS", N(px, px)).T(0x00280051, "CS", "DECY\\ATTN\\SCAT").US(0x00280100, 16).US(0x00280101, 16).US(0x00280102, 15).US(0x00280103, 0).T(0x00281050, "DS", "12666").T(0x00281051, "DS", "25332").T(0x00281052, "DS", "0").T(0x00281053, "DS", "2");
            w.SQ(0x00540016, false, new Writer().T(0x00181072, "TM", "090000").T(0x00181074, "DS", "370000000").T(0x00181075, "DS", "6586.2")).T(0x00541001, "CS", "BQML").T(0x00541102, "CS", "START"); w.Pieces(Encoders.Rle(o)); Put("pet", (k + 1).ToString("000"), w.File(Samples.RleUid));
        }
    }

    // ---- Bone scan ----

    static void Bones()
    {
        const int wide = 256, high = 720; var o = new ushort[wide * high]; using (var b = new Bitmap(wide, high, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; Action<int, float, float[]> line = (c, w_, p) => { using (var pen = new Pen(Color.FromArgb(c, 255, 255, 255), w_) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(pen, Enumerable.Range(0, p.Length / 2).Select(i => new PointF(p[i * 2], p[i * 2 + 1])).ToArray()); };
                Action<int, float, float, float, float> blob = (c, x, y, w_, h) => { using (var br = new SolidBrush(Color.FromArgb(c, 255, 255, 255))) g.FillEllipse(br, x - w_ / 2, y - h / 2, w_, h); };
                line(28, 88, new float[] { 128, 130, 128, 330 }); foreach (int s in new[] { -1, 1 }) { line(24, 34, new float[] { 128 + s * 28, 350, 128 + s * 34, 640 }); line(20, 20, new float[] { 128 + s * 62, 130, 128 + s * 84, 340 }); }
                blob(110, 128, 48, 62, 78); blob(60, 128, 82, 34, 26); line(150, 13, new float[] { 128, 92, 128, 320 }); for (int i = 0; i < 17; i++) line(70, 12, new float[] { 128, 98 + i * 13, 128, 104 + i * 13 });
                foreach (int s in new[] { -1, 1 })
                {
                    for (int i = 0; i < 10; i++) line(58, 4, new float[] { 128 + s * 6, 126 + i * 13, 128 + s * (30 + i * 0.8f), 122 + i * 13, 128 + s * (42 + i), 134 + i * 13, 128 + s * 34, 146 + i * 13 }); line(95, 6, new float[] { 128, 120, 128 + s * 58, 112 }); blob(150, 128 + s * 60, 118, 18, 18);
                    line(80, 9, new float[] { 128 + s * 61, 122, 128 + s * 74, 226 }); blob(120, 128 + s * 75, 230, 13, 12); line(70, 8, new float[] { 128 + s * 76, 234, 128 + s * 86, 320 }); blob(70, 128 + s * 88, 338, 14, 24); blob(150, 128 + s * 24, 328, 40, 34); line(130, 12, new float[] { 128 + s * 12, 318, 128 + s * 34, 350 }); blob(140, 128 + s * 40, 362, 16, 16);
                    line(80, 11, new float[] { 128 + s * 40, 366, 128 + s * 30, 500 }); blob(160, 128 + s * 30, 508, 23, 24); line(75, 10, new float[] { 128 + s * 30, 520, 128 + s * 27, 650 }); blob(110, 128 + s * 27, 658, 14, 12); blob(80, 128 + s * 32, 676, 18, 24); blob(95, 128 + s * 21, 266, 16, 28);
                }
                blob(170, 128, 366, 26, 20); blob(235, 128 + 36, 188, 12, 9); blob(215, 128 - 33, 440, 13, 16);
            }
            var v = new double[wide * high]; for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++) v[y * wide + x] = b.GetPixel(x, y).G; for (int pass = 0; pass < 4; pass++) { var q = new double[v.Length]; for (int y = 1; y < high - 1; y++) for (int x = 1; x < wide - 1; x++) { int i = y * wide + x; q[i] = (v[i] * 4 + (v[i - 1] + v[i + 1] + v[i - wide] + v[i + wide]) * 2 + v[i - wide - 1] + v[i - wide + 1] + v[i + wide - 1] + v[i + wide + 1]) / 16; } v = q; }
            var rnd = new Random(9); for (int i = 0; i < v.Length; i++) { double c = v[i] * 0.55 + 0.6; o[i] = (ushort)Math.Max(0, Math.Round(c + Bell(rnd) * Math.Sqrt(c))); }
        }
        var w = Start(9, 1, 1, "1.2.840.10008.5.1.4.1.1.20", "NM", "BONE SCAN", "20260214", "BONE SCAN", "Whole body, front"); Ids(w, 9, 1, 1).T(0x00200020, "CS", "L\\F").US(0x00280002, 1).T(0x00280004, "CS", "MONOCHROME1").US(0x00280010, high).US(0x00280011, wide).T(0x00280030, "DS", "2.5\\2.5").US(0x00280100, 16).US(0x00280101, 16).US(0x00280102, 15).US(0x00280103, 0).T(0x00281050, "DS", "45").T(0x00281051, "DS", "90").Raw(0x7FE00010, "OW", Bytes(o)); Put("bone", "front", w.File(Samples.Explicit));
    }

    // ---- Color photo ----

    static void Skin()
    {
        const int wide = 720, high = 540; var o = new byte[wide * high * 3];
        for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++)
        {
            double c = Cloud(x / 40.0, y / 40.0, 5), fine = Cloud(x / 5.0, y / 5.0, 15) - 0.5, light = 1.06 - Sq((x - 330) / 900.0) - Sq((y - 230) / 760.0); double r = 224 + 22 * (c - 0.5) + 26 * fine, g = 172 + 34 * (c - 0.5) + 28 * fine, b = 148 + 34 * (c - 0.5) + 26 * fine;
            double a = Math.Atan2(y - 265, x - 350), edge = 84 + 9 * Math.Sin(3 * a + 1) + 6 * Math.Sin(7 * a) + 22 * (c - 0.5), d = Math.Sqrt(Sq(x - 350) + Sq((y - 265) * 1.15)) / edge, k = Math.Max(0, Math.Min(1, (1.06 - d) / 0.14)), t = 0.55 + 0.75 * Cloud(x / 22.0, y / 22.0, 33); r = Mix(r, 118 * t, k); g = Mix(g, 70 * t, k); b = Mix(b, 52 * t, k);
            if (y > 455 && y < 510 && x > 80 && x < 640) { r = g = b = 238; int mm = x - 100; if (mm >= 0 && mm % 10 == 0 && mm <= 520 && y < (mm % 100 == 0 ? 488 : mm % 50 == 0 ? 480 : 471)) r = g = b = 30; }   // a ruler: 10 pixels are 1 mm
            int i = y * wide + x, n = wide * high; o[i] = (byte)Math.Max(0, Math.Min(255, r * light)); o[n + i] = (byte)Math.Max(0, Math.Min(255, g * light)); o[2 * n + i] = (byte)Math.Max(0, Math.Min(255, b * light));
        }
        var w = Start(10, 1, 1, "1.2.840.10008.5.1.4.1.1.77.1.4", "XC", "SKIN PHOTO", "20260214", "SKIN PHOTO WITH A RULER", "Photo"); Ids(w, 10, 1, 1).US(0x00280002, 3).T(0x00280004, "CS", "YBR_ICT").US(0x00280006, 0); Gray(w, wide, high, 8).Pieces(Jpeg2000(o, wide, high, 3, 8, "-I -r 14")); Put("photo", "photo", w.File("1.2.840.10008.1.2.4.91"));
    }
}
