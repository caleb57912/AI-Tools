using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Usage: Tests.exe <new work folder> [vault | security | images | damaged | windows] [visible]
// Windows are tested on a separate invisible desktop, so nothing appears on the screen, unless "visible" is given.
static partial class Tests
{
    static int passed, failed; static string work;
    static void Ok(string name, bool good, string more = "") { lock (work) { if (good) passed++; else failed++; } Console.WriteLine((good ? "PASS  " : "FAIL  ") + name + (good || more == "" ? "" : "   -> " + more)); }
    static void Near(string name, double got, double want, double off) { Ok(name + " (" + got.ToString("0.###") + ", expected " + want.ToString("0.###") + ")", Math.Abs(got - want) <= off); }
    static bool Throws<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } catch (Exception e) { Console.WriteLine("      threw " + e.GetType().Name + ": " + e.Message); return false; } }
    static void Part(string name, Action a) { Console.WriteLine("\n== " + name); try { a(); } catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + " stopped: " + e); } }
    static byte[] Hex(string s) { return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray(); }
    const string Pass = "correct horse battery staple 42", Who = "Dr Test One";

    static int Main(string[] args)
    {
        work = Path.GetFullPath(args.Length > 0 ? args[0] : "test-output"); if (Directory.Exists(work)) { Console.WriteLine("Choose a folder that doesn't exist yet: " + work); return 2; }
        Outside.On = false; Outside.Source = "DICOM Vault Tests";   // the event log is only used by its own test
        if (args.Contains("ui")) { Directory.CreateDirectory(work); var t = new Thread(() => Part("Windows", Ui)); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); Console.WriteLine(passed + " passed, " + failed + " failed"); Console.Out.Flush(); Environment.Exit(failed); }
        Directory.CreateDirectory(work); Console.WriteLine(Environment.MachineName + "  " + Environment.OSVersion + "  " + Theme.AppName + " " + Theme.Version);
        // Groups don't depend on each other, so they can run at the same time in different folders
        string only = args.Length > 1 && args[1] != "visible" ? args[1] : "all"; Func<string, bool> run = g => only == "all" || only == g;
        if (run("vault")) { Part("Encryption", Encryption); Part("Vault", VaultTests); Part("Tampering", Tampering); }
        if (run("security")) SecurityTests();
        if (run("images")) { Part("DICOM reading", Reading); Part("Compressed images", Codecs); Part("Picture and measurements", Pictures); Part("MPR", MprTests); Part("Anonymizing", Anonymous); Part("Import", Importing); }
        if (run("damaged")) Part("Damaged files", Fuzz);
        if (run("windows")) { Console.Out.Flush(); int bad = RunWindows(args.Contains("visible")); if (bad != 0) failed += Math.Max(1, bad); }
        Console.WriteLine("\n" + passed + " passed in this part, " + failed + " failed in total"); return failed == 0 ? 0 : 1;
    }

    static void Encryption()
    {
        // AES-256-GCM, test case 14 of the published GCM specification
        var o = new byte[32]; Crypto.Seal(new byte[32], new byte[12], null, new byte[16], 0, 16, o, 0);
        Ok("AES-256-GCM matches the published result", Crypto.Hex(o) == "cea7403d4d606b6e074ec5d3baf39d18" + "d0d1c8a799996bf0265b98b5d48ab919", Crypto.Hex(o));
        var k = Crypto.Stretch("password", Encoding.ASCII.GetBytes("salt"), 1); Ok("PBKDF2-SHA-512 matches the published result", Crypto.Hex(k) == "867f70cf1ade02cff3752599a3a53dc4af34c7a669815ae5d513554e1c8cf252", Crypto.Hex(k));
        var box = Crypto.SealBox(new byte[32], Encoding.ASCII.GetBytes("hello"), new byte[] { 1 }); Ok("Opens what it sealed", Encoding.ASCII.GetString(Crypto.OpenBox(new byte[32], box, new byte[] { 1 })) == "hello");
        Ok("Refuses the wrong context", Throws<TamperedException>(() => Crypto.OpenBox(new byte[32], box, new byte[] { 2 })));
        var r = Crypto.NewRecoveryKey(); Ok("Recovery key is 32 characters in 8 groups: " + r.Length, Crypto.CleanRecoveryKey(r).Length == 32 && r.Split('-').Length == 8); Ok("Recovery key forgives case, spaces and O for 0", Crypto.CleanRecoveryKey(" ab0o-1l ") == "AB0011");
        Ok("Weak passwords refused", Vault.PasswordProblem("short") != "" && Vault.PasswordProblem("aaaaaaaaaaaaaaaa") != "" && Vault.PasswordProblem("Password123456") != "" && Vault.PasswordProblem(Pass) == "");
    }

    static Item AddBytes(Vault v, string name, byte[] data) { var i = new Item { Name = name, StudyUid = "documents", PatientId = "x" }; v.Add(i, new MemoryStream(data)); return i; }

    static void VaultTests()
    {
        string dir = Path.Combine(work, "vault1"), key; var data = Samples.Ct(20, Samples.Explicit); var rnd = new Random(5);
        using (var v = Vault.Create(dir, Who, Pass, out key))
        {
            foreach (int size in new[] { 0, 1, (1 << 20) - 1, 1 << 20, (1 << 20) + 1, 3 << 20, 5000000 }) { var b = new byte[size]; rnd.NextBytes(b); var i = AddBytes(v, "f" + size, b); Ok("Stores and returns " + size + " bytes exactly", v.Read(i).SequenceEqual(b) && i.Size == size); }
            Importer.Dicom(v, new[] { Save("one.dcm", data) }, s => { }, () => false); v.Set("note:x", "FINDING-IN-NOTES"); v.Audit("AUDIT-SECRET");
            Ok("A second copy of the app can't open it at the same time", Throws<IOException>(() => Vault.Open(dir, Who, Pass)));
        }
        var needles = new[] { "TESTPATIENT", "MRN-778899", "SECRET HOSPITAL", "DICM", "one.dcm", "FINDING-IN-NOTES", "AUDIT-SECRET", Pass, "1.2.826.0.1.3680043", Crypto.CleanRecoveryKey(key) }; var found = new List<string>();
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) { var raw = File.ReadAllBytes(f); string a = Encoding.GetEncoding(28591).GetString(raw), u = Encoding.Unicode.GetString(raw); foreach (var n in needles) if (a.Contains(n) || u.Contains(n) || f.Contains(n)) found.Add(n + " in " + Path.GetFileName(f)); }
        Ok("No patient details, notes, names or passwords readable anywhere in the vault folder", found.Count == 0, string.Join(", ", found.ToArray()));
        double worst = Directory.GetFiles(dir, "*.bin", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length > 100000).Min(f => Entropy(File.ReadAllBytes(f))); Ok("Stored files look like random noise (" + worst.ToString("0.000") + " of 8 bits)", worst > 7.99);
        var acl = Directory.GetAccessControl(dir).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().Select(a => a.IdentityReference.Value).Distinct().ToList(); Ok("Folder is open to this account, admins and the system only", acl.Count <= 3 && !acl.Contains("S-1-1-0") && !acl.Contains("S-1-5-32-545"), string.Join(",", acl.ToArray()));
        Ok("Wrong password refused", Throws<TamperedException>(() => Vault.Open(dir, Who, Pass + "x"))); var clock = System.Diagnostics.Stopwatch.StartNew(); using (var v = Vault.Open(dir, Who, Pass)) { Ok("Each password guess costs time (" + clock.ElapsedMilliseconds + " ms)", clock.ElapsedMilliseconds > 80); Ok("Reopens with everything", v.Items.Count == 8 && v.Get("note:x") == "FINDING-IN-NOTES" && v.Warning == ""); Ok("Check finds no problems", v.Verify(null).Count == 0); }
        string key1; using (var v = Vault.Recover(dir, key.ToLowerInvariant(), Who, "a different long phrase 7", out key1)) Ok("Recovery key opens it", v.Items.Count == 8 && key1 != key);
        Ok("Old password stops working", Throws<TamperedException>(() => Vault.Open(dir, Who, Pass)));
        string key2, copy = Path.Combine(work, "backup");
        using (var v = Vault.Open(dir, Who, "a different long phrase 7"))
        {
            key2 = v.ReplaceRecoveryKey(); Ok("Backup copies all files", v.Backup(copy, null) == 8); var gone = v.Items.First(i => i.Name == "f5000000"); string path = Path.Combine(dir, "files", gone.Id + ".bin"); AddBytes(v, "new", new byte[10]); v.Save(); Ok("Second backup copies only the new file", v.Backup(copy, null) == 1);
            v.Delete(new[] { gone }); Ok("Delete removes the file", !File.Exists(path) && v.Items.Count == 8); int seen = 0; Ok("Backup and check can be stopped", Throws<OperationCanceledException>(() => v.Backup(copy, (i, all) => Busy.Check(() => ++seen > 2))) && Throws<OperationCanceledException>(() => v.Verify((i, all) => Busy.Check(() => true)))); Ok("A stopped backup finishes next time", v.Backup(copy, null) >= 0 && v.Verify(null).Count == 0); Ok("What was deleted is gone from the next backup", !File.Exists(Path.Combine(copy, "files", gone.Id + ".bin"))); Ok("Backup can't go inside the vault", Throws<IOException>(() => v.Backup(Path.Combine(dir, "x"), null)));
            Ok("Activity log records what happened", v.AuditEntries().Any(e => e.Contains("Backup finished")) && v.AuditEntries().Any(e => e.Contains("Recovery key replaced")));
        }
        Ok("Old recovery key stops working", Throws<TamperedException>(() => Vault.Recover(dir, key1, Who, Pass, out key))); using (var v = Vault.Recover(copy, key2, Who, Pass, out key)) Ok("Backup opens and is complete", v.Items.Count == 8 && v.Verify(null).Count == 0 && v.Warning == "", v.Warning);
        string other; using (var v = Vault.Create(Path.Combine(work, "vault2"), Who, Pass, out other)) Ok("Won't back up over a different vault", Throws<IOException>(() => v.Backup(copy, null)));
        var locked = Vault.Open(dir, Who, "a different long phrase 7"); var item = locked.Items[0]; locked.Dispose(); Ok("Nothing can be read after locking", Throws<ObjectDisposedException>(() => locked.Read(item)) && locked.Items.Count == 0);
    }

    static double Entropy(byte[] b) { var c = new int[256]; foreach (var x in b) c[x]++; return -c.Where(n => n > 0).Sum(n => (double)n / b.Length * Math.Log((double)n / b.Length, 2)); }
    static string Save(string name, byte[] data) { string p = Path.Combine(work, name); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, data); return p; }

    static void Tampering()
    {
        string dir = Path.Combine(work, "vault3"), key; Item a, b; var big = new byte[(3 << 20) + 500]; new Random(1).NextBytes(big);
        using (var v = Vault.Create(dir, Who, Pass, out key)) { a = AddBytes(v, "a", big); b = AddBytes(v, "b", big); v.Save(); }
        string fa = Path.Combine(dir, "files", a.Id + ".bin"), fb = Path.Combine(dir, "files", b.Id + ".bin"); var good = File.ReadAllBytes(fa); int missed = 0, tries = 0;
        using (var v = Vault.Open(dir, Who, Pass))
        {
            var spots = new[] { 0, 3, 4, 15, 16, 40, 63, 64, 1000, 64 + (1 << 20), 64 + (1 << 20) + 15, 64 + (1 << 20) + 16, good.Length - 17, good.Length - 1 };
            foreach (int s in spots) { var bad = (byte[])good.Clone(); bad[s] ^= 1; File.WriteAllBytes(fa, bad); tries++; try { v.Read(v.Items[0]); missed++; } catch (TamperedException) { } } Ok("Catches a single changed bit at " + tries + " places", missed == 0, missed + " missed");
            int chunk = (1 << 20) + 16; Action<byte[], string> refuse = (bytes, name) => { File.WriteAllBytes(fa, bytes); Ok(name, Throws<TamperedException>(() => v.Read(v.Items[0]))); };
            refuse(good.Take(64 + chunk * 2).ToArray(), "Catches a file cut at a block edge"); refuse(good.Take(100).ToArray(), "Catches a file cut short"); refuse(good.Concat(new byte[16]).ToArray(), "Catches added data"); refuse(new byte[0], "Catches an emptied file");
            refuse(good.Take(64).Concat(good.Skip(64 + chunk).Take(chunk)).Concat(good.Skip(64).Take(chunk)).Concat(good.Skip(64 + chunk * 2)).ToArray(), "Catches swapped blocks"); refuse(File.ReadAllBytes(fb), "Catches one file swapped for another");
            Ok("The check names the damaged file", v.Verify(null).Count == 1); File.WriteAllBytes(fa, good); Ok("The good file still opens", v.Read(v.Items[0]).SequenceEqual(big));
        }
        var index = File.ReadAllBytes(Path.Combine(dir, "index.dat")); var broken = (byte[])index.Clone(); broken[broken.Length / 2] ^= 4; File.WriteAllBytes(Path.Combine(dir, "index.dat"), broken); using (var v = Vault.Open(dir, Who, Pass)) { Ok("A damaged index falls back to the last copy and says so", v.Warning.Contains("index was damaged")); Ok("No stored file is lost when that happens", v.Items.Count == 2 && v.Verify(null).Count == 0, v.Items.Count + " " + v.Warning); }
        Save("one2.dcm", Samples.Ct(3, Samples.Explicit)); using (var v = Vault.Open(dir, Who, Pass)) { Importer.Dicom(v, new[] { Path.Combine(work, "one2.dcm") }, s => { }, () => false); v.Set("note:y", "text"); }
        foreach (var n in new[] { "index.dat", "index.dat.bak" }) File.WriteAllBytes(Path.Combine(dir, n), new byte[500]); using (var v = Vault.Open(dir, Who, Pass)) Ok("With both index copies ruined, the list is rebuilt from the files", v.Items.Count == 3 && v.Items.Any(i => i.Patient == "TESTPATIENT, ALEX" && i.SopUid.EndsWith(".4")) && v.Warning.Contains("Both copies"), v.Items.Count + " " + v.Warning);
        using (var v = Vault.Open(dir, Who, Pass)) { Ok("After that it opens normally", v.Warning == "" && v.Items.Count == 3, v.Warning); var x = v.Items.First(i => i.IsDicom); v.Items.Remove(x); v.Set("deleting", x.Id); } using (var v = Vault.Open(dir, Who, Pass)) Ok("An interrupted delete is finished, not undone", v.Items.Count == 2 && Directory.GetFiles(Path.Combine(dir, "files")).Length == 2 && v.Warning == "", v.Warning);
        string log = Path.Combine(dir, "audit.dat"); using (var v = Vault.Open(dir, Who, Pass)) { v.Audit("extra"); v.Save(); } var full = File.ReadAllBytes(log); File.WriteAllBytes(log, full.Take(full.Length - 30).ToArray());
        using (var v = Vault.Open(dir, Who, Pass)) { Ok("A shortened activity log is noticed", v.Warning.Contains("activity log")); v.Save(); } File.Delete(log); using (var v = Vault.Open(dir, Who, Pass)) Ok("A deleted activity log is noticed", v.Warning.Contains("activity log"));
        var keys = File.ReadAllBytes(Path.Combine(dir, "vault.key")); foreach (var rounds in new[] { 1, int.MaxValue }) { var weak = KeyFile.Load(dir); weak.Slots[0].Iterations = rounds; weak.Write(dir); Ok(rounds == 1 ? "Refuses a weakened key file" : "Refuses a key file that would hang the app", Throws<TamperedException>(() => Vault.Open(dir, Who, Pass))); File.WriteAllBytes(Path.Combine(dir, "vault.key"), keys); }
        using (var v = Vault.Open(dir, Who, Pass)) { v.Items[0].Id = "..\\..\\evil"; Ok("A stored ID can't point outside the vault", Throws<TamperedException>(() => v.Read(v.Items[0]))); }
    }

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
        Ok("JPEG 2000 gives a clear message", Throws<DicomException>(() => One(Samples.Simple("1.2.3", "CT", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[20], null, "1.2.840.10008.1.2.4.90", true))));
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
        var ms = Mark.Load(new Mark { Shape = Shape.Text, P = { new PointF(1.25f, 3) }, Text = "a;b\nc é" }.Save()); Ok("Measurements survive saving", ms.Text == "a;b\nc é" && ms.P[0].X == 1.25f);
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

    static void Anonymous()
    {
        var f = DicomFile.Read(Samples.Ct(20, Samples.Explicit)); f.Data.Elements[0x00091001] = new Element { Tag = 0x00091001, VR = "LO", Data = Encoding.ASCII.GetBytes("PRIVATE TESTPATIENT ") }; f.Data.Elements[0x00081110] = new Element { Tag = 0x00081110, VR = "SQ", Items = new List<Dataset> { new Dataset() } }; f.Data.Elements[0x00081110].Items[0].Set(0x00100010, "PN", Samples.Name); Anonymizer.Clean(f.Data, "ANON-1", "salt"); var bytes = f.Write(); string raw = Encoding.GetEncoding(28591).GetString(bytes);
        foreach (var n in new[] { "TESTPATIENT", "778899", "SECRET", "REFERRER", "20260214", "19700102", "ACC-5544", "1.2.826.0.1.3680043", "CHEST" }) Ok("Removed: " + n, !raw.Contains(n)); var again = One(bytes); Ok("The picture, scale and position are unchanged", again.Raw.SequenceEqual(Samples.Slice(20)) && again.SpX == 1.5 && again.Origin.Z == -200 && again.Intercept == -1024);
        var g = DicomFile.Read(Samples.Ct(21, Samples.Lossless)); Anonymizer.Clean(g.Data, "ANON-1", "salt"); var g2 = DicomFile.Read(g.Write()); Ok("Images of one series still belong together", g2.Data.First(0x0020000E) == DicomFile.Read(bytes).Data.First(0x0020000E) && g2.Data.First(0x00080018) != DicomFile.Read(bytes).Data.First(0x00080018)); Ok("Compressed images stay readable", FrameReader.Read(g2, null)[0].Raw.SequenceEqual(Samples.Slice(21)));
    }

    static void Importing()
    {
        string dir = Path.Combine(work, "incoming"); for (int k = 0; k < 5; k++) Save("incoming\\sub\\IM" + k, Samples.Ct(k, Samples.Explicit)); Save("incoming\\readme.txt", new byte[] { 65 }); Save("incoming\\cut.dcm", Samples.Ct(9, Samples.Explicit).Take(3000).ToArray());
        string zip = Path.Combine(work, "incoming\\more.zip"); using (var z = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create)) using (var s = z.CreateEntry("a/b.dcm").Open()) { var b = Samples.Ct(7, Samples.Ls); s.Write(b, 0, b.Length); }
        string key; using (var v = Vault.Create(Path.Combine(work, "vault4"), Who, Pass, out key))
        {
            var r = Importer.Dicom(v, new[] { dir }, s => { }, () => false); Ok("Imports a folder with subfolders and a zip", r.Added == 6, r.Summary()); Ok("Reports the damaged file and the text file", r.Problems.Count == 1 && r.Problems[0].Contains("cut.dcm") && r.Skipped.Count == 1); r = Importer.Dicom(v, new[] { dir }, s => { }, () => false); Ok("The same files aren't stored twice", r.Added == 0 && r.Already == 6);
            var changed = Samples.Ct(2, Samples.Explicit); changed[changed.Length - 5] ^= 1; r = Importer.Dicom(v, new[] { Save("changed.dcm", changed) }, s => { }, () => false); Ok("A different version of a stored image is reported, not mixed in", r.Added == 0 && r.Problems.Count == 1); Ok("Originals are left alone", File.Exists(Path.Combine(dir, "sub\\IM0")));
            string o = Path.Combine(work, "export"); Directory.CreateDirectory(o); int saved, left; LibraryPanel.ExportTo(v, v.Items.ToList(), o, false, s => { }, () => false, out saved, out left); Ok("Saved copies equal the originals", saved == 6 && File.ReadAllBytes(Path.Combine(o, "IM3.dcm")).SequenceEqual(Samples.Ct(3, Samples.Explicit))); Ok("File names from outside are made safe", Path.GetDirectoryName(Importer.FreeName(o, "..\\..\\x.exe")) == o && Path.GetFileName(Importer.FreeName(o, "CON.txt")) == "_CON.txt");
        }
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
        Ok(ran + " damaged files: each one opened or was refused cleanly", odd == 0, odd + " other errors, first: " + first); 
        var px = new ushort[512 * 512]; var src = Samples.Slice(36); for (int i = 0; i < px.Length; i++) px[i] = src[(i / 512 / 2) * 256 + i % 512 / 2];
        byte[] j = Encoders.Lossless(px, 512, 512, 12, 1), l = Encoders.JpegLs(px, 512, 512, 12); clock.Restart(); for (int i = 0; i < 10; i++) Jpeg.Decode(j, 512, 512); long tj = clock.ElapsedMilliseconds / 10; clock.Restart(); for (int i = 0; i < 10; i++) JpegLs.Decode(l, 512, 512); long tl = clock.ElapsedMilliseconds / 10;
        Ok("A 512 x 512 slice decodes in under 150 ms (JPEG " + tj + ", JPEG-LS " + tl + ")", tj < 150 && tl < 150);
        Ok("None of them hung (slowest " + slowest + " ms)", slowest < 5000);
        var deep = new Writer(); for (int i = 0; i < 5000; i++) deep.S.Write(new byte[] { 8, 0, 0x10, 0x11, (byte)'S', (byte)'Q', 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE, 0xFF, 0, 0xE0, 0xFF, 0xFF, 0xFF, 0xFF }, 0, 20); Ok("Endless nesting is refused", Throws<DicomException>(() => DicomFile.Read(deep.File(Samples.Explicit)))); Ok("A tiny file claiming a huge image is refused", Throws<DicomException>(() => One(Samples.Simple("1.2.15", "CT", 65535, 65535, 1, "MONOCHROME2", 16, 16, new byte[10], null)))); Ok("A tiny file claiming a million frames is refused", Throws<DicomException>(() => One(Samples.Simple("1.2.16", "CT", 8, 8, 1, "MONOCHROME2", 16, 16, new byte[128], null, Samples.Explicit, false, 1000000))));
    }
}
