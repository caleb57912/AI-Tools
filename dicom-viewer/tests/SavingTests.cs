using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

// Saved measurements: they come back exactly, on the right image, and nothing that was saved before gets lost
static partial class Tests
{
    static Studies Reopen(params string[] paths) { var s = new Studies(); s.Take(Open(s, paths)); foreach (var i in s.Items.Where(i => i.Frames > 0)) s.Register(FrameReader.Read(DicomFile.Read(i.Read()), i), i); return s; }
    static string KeyOf(Studies s, string name) { var i = s.Items.First(x => x.Name == name); return FrameReader.Read(DicomFile.Read(i.Read()), i)[0].Key; }
    static void Put(Studies s, string key, Shape shape, string text, params float[] xy) { var m = new Mark { Shape = shape, Text = text }; for (int i = 0; i < xy.Length; i += 2) m.P.Add(new PointF(xy[i], xy[i + 1])); if (!s.Marks.ContainsKey(key)) s.Marks[key] = new List<Mark>(); s.Marks[key].Add(m); }
    static string Show(Studies s) { return string.Join("\n", s.Marks.Where(p => p.Value.Count > 0).OrderBy(p => p.Key).SelectMany(p => p.Value.Select(m => p.Key + " " + m.Shape + " " + m.Text + " " + string.Join(" ", m.P.Select(q => q.X.ToString("R") + "," + q.Y.ToString("R")).ToArray()))).Concat(s.Keys.OrderBy(k => k)).ToArray()); }
    static byte[] Xray(string sop, int w, string patient, byte fill) { return Samples.Simple(sop, "CR", w, 8, 1, "MONOCHROME2", 16, 16, Enumerable.Repeat(fill, w * 16).ToArray(), x => x.T(0x00100010, "PN", patient).T(0x00100020, "LO", patient).T(0x0020000D, "UI", "1.2.77." + patient.Length)); }

    static void Saving()
    {
        string dir = Path.Combine(work, "marks"), a = Save("marks\\a.dcm", Samples.Ct(1, Samples.Explicit)), b = Save("marks\\b.dcm", Samples.Ct(2, Samples.Explicit)), file = Path.Combine(dir, "Measurements.dvm"); var scans = new[] { a, b }.ToDictionary(p => p, p => File.ReadAllBytes(p));
        var s = Reopen(dir); string ka = KeyOf(s, "a.dcm"), kb = KeyOf(s, "b.dcm"); Ok("Nothing to save at first", s.Unsaved().Count == 0);
        Put(s, ka, Shape.Length, "", 1.1f, 2.7182817f, 100.3333f, 0); Put(s, ka, Shape.Text, "Tab\there, \u00e9\u4e2d and\r\na new line", 5, 6); Put(s, kb, Shape.Cobb, "", 1, 2, 3, 4, 5, 6, 7, 8); Put(s, kb, Shape.Angle, "", 1, 2, 3, 4, 5, 6); Put(s, "mpr:" + ka + "|" + kb + "|2|Coronal7", Shape.Ellipse, "", 1, 2, 30, 40); s.Keys.Add(kb);
        var who = s.Unsaved(); Ok("New measurements count as unsaved", who.Count == 1 && s.NeedsPath(who[0])); Ok("Suggests the folder of the scans", s.Folder(who[0]) == dir, s.Folder(who[0])); s.Save(who[0], file); string want = Show(s);
        Ok("After saving nothing is unsaved", s.Unsaved().Count == 0 && File.Exists(file)); Ok("Only the measurements file was added, and the scans are unchanged", Directory.GetFiles(dir).Length == 3 && scans.All(p => File.ReadAllBytes(p.Key).SequenceEqual(p.Value)));
        string text = File.ReadAllText(file); Ok("The file holds no patient name or number", !text.Contains("TESTPATIENT") && !text.Contains("MRN"));
        Ok("Opening the folder brings everything back exactly", Show(Reopen(dir)) == want, Show(Reopen(dir))); Ok("Opening one scan finds the file beside it", Show(Reopen(a)) == want); Ok("Measurements can be opened before or after the scans", Show(Reopen(file, a)) == want && Show(Reopen(a, file)) == want); Ok("What was loaded isn't unsaved", Reopen(dir).Unsaved().Count == 0);
        // Changing, deleting and saving again
        s = Reopen(a); s.Marks[ka].RemoveAt(0); Put(s, ka, Shape.Probe, "", 9, 9); who = s.Unsaved(); Ok("Changes are noticed, and go to the same file without asking", who.Count == 1 && !s.NeedsPath(who[0])); s.Save(who[0], null); want = Show(s); var again = Reopen(dir); Ok("Saving with one scan open keeps the measurements of the others", Show(again) == want && again.Marks[kb].Count == 2 && again.Marks[ka].Count == 2);
        s.Take(Open(s, new[] { dir })); Ok("Opening the same file again adds nothing twice", Show(s) == want); s.Marks[ka].Clear(); s.Take(Open(s, new[] { dir })); Ok("Opening it again doesn't bring back what was just deleted", s.Marks[ka].Count == 0 && s.Unsaved().Count == 1); s.Save(s.Unsaved()[0], null); again = Reopen(dir); Ok("Deleted measurements stay deleted", !again.Marks.ContainsKey(ka) && again.Marks[kb].Count == 2);
        // Another window or person changed the file in the meantime
        var one = Reopen(dir); var two = Reopen(dir); Put(one, ka, Shape.Probe, "one", 1, 1); one.Save(one.Unsaved()[0], null); Put(two, kb, Shape.Probe, "two", 2, 2); Ok("A file that changed in the meantime is not overwritten without asking", two.NeedsPath(two.Unsaved()[0])); string other = Path.Combine(dir, "Measurements 2.dvm"); Ok("A free name is suggested", Studies.FreeName(dir) == "Measurements 2.dvm"); two.Save(two.Unsaved()[0], other); again = Reopen(dir); Ok("Both sets come back, nothing twice", again.Marks[ka].Count == 1 && again.Marks[kb].Count == 3 && again.Unsaved().Count == 0, Show(again));
        // Failures
        s = Reopen(dir); Put(s, ka, Shape.Probe, "x", 3, 3); byte[] was = File.ReadAllBytes(file); using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) Ok("A file that can't be written is reported", Throws<IOException>(() => s.Save(s.Unsaved()[0], null))); Ok("Then the old file is untouched, and the change still counts as unsaved", File.ReadAllBytes(file).SequenceEqual(was) && s.Unsaved().Count == 1 && Directory.GetFiles(dir, "*.tmp").Length == 0); s.Save(s.Unsaved()[0], null); Ok("It works on the next try", s.Unsaved().Count == 0);
        // Two patients, sizes, and files without an image number
        string p1 = Save("two\\p1.dcm", Xray("1.2.71", 8, "AA", 1)), p2 = Save("two\\p2.dcm", Xray("1.2.72", 8, "BBB", 2)), f1 = Path.Combine(work, "two\\one.dvm"), f2 = Path.Combine(work, "two\\other.dvm"); s = Reopen(p1, p2); string k1 = KeyOf(s, "p1.dcm"), k2 = KeyOf(s, "p2.dcm"); Put(s, k1, Shape.Probe, "first", 1, 1); Put(s, k2, Shape.Probe, "second", 1, 1); Ok("Two patients are saved apart", s.Unsaved().Count == 2); s.Save(s.Unsaved().First(i => i.Name == "p1.dcm"), f1); s.Save(s.Unsaved().Single(), f2); Ok("Each file holds one patient", File.ReadAllText(f1).Contains("1.2.71") && !File.ReadAllText(f1).Contains("1.2.72") && File.ReadAllText(f2).Contains("1.2.72") && !File.ReadAllText(f2).Contains("1.2.71"));
        Ok("Measurements don't land on a resized copy of the image", KeyOf(Reopen(Save("resized\\p1.dcm", Xray("1.2.71", 4, "AA", 1))), "p1.dcm") != k1); string n1 = KeyOf(Reopen(Save("none1\\x.dcm", Xray("", 8, "AA", 1))), "x.dcm"), n2 = KeyOf(Reopen(Save("none2\\x.dcm", Xray("", 8, "AA", 1))), "x.dcm"), n3 = KeyOf(Reopen(Save("none3\\x.dcm", Xray("", 8, "AA", 7))), "x.dcm"); Ok("An image without a number is known by its pixels", n1 == n2 && n1 != n3);
        // A scale set by the reader
        s = Reopen(p1); var item = s.Items[0]; var fr = FrameReader.Read(DicomFile.Read(item.Read()), item)[0]; if (!fr.HasPlane) { fr.SpX = fr.SpY = 0.25; s.KeepScale(fr); s.Save(s.Unsaved()[0], null); s = Reopen(p1); var fresh = FrameReader.Read(DicomFile.Read(item.Read()), item); s.Register(fresh, item); Ok("A scale set by the reader comes back, and is labeled", fresh[0].SpX == 0.25 && fresh[0].SpacingNote == "scale set by reader"); }
        // From a zip
        string zip = Path.Combine(work, "marks.zip"); using (var z = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create)) foreach (var p in new[] { a, file }) using (var e = z.CreateEntry(Path.GetFileName(p)).Open()) { var d = File.ReadAllBytes(p); e.Write(d, 0, d.Length); }
        s = Reopen(zip); Ok("Measurements in a zip come back", s.Marks[ka].Count == 2 && s.Unsaved().Count == 0, Show(s)); Put(s, ka, Shape.Probe, "z", 4, 4); Ok("New ones ask for a place, because the zip is never changed", s.NeedsPath(s.Unsaved()[0]));
        // Other regions write numbers with a comma
        var culture = System.Threading.Thread.CurrentThread.CurrentCulture; try { System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE"); s = Reopen(dir); Put(s, ka, Shape.Probe, "de", 1.5f, 2.5f); s.Save(s.Unsaved()[0], null); } finally { System.Threading.Thread.CurrentThread.CurrentCulture = culture; } Ok("Files are the same in every region", Reopen(dir).Marks[ka].Any(m => m.Text == "de" && m.P[0].X == 1.5f));
        // Damaged files
        var good = File.ReadAllBytes(file); int refused = 0; for (int n = 0; n < good.Length; n++) if (Throws<DicomException>(() => Studies.ParseMarks(good.Take(n).ToArray()))) refused++; Ok("A cut-off measurements file is refused at every length", refused == good.Length, refused + " of " + good.Length);
        var rnd = new Random(5); int strange = 0; for (int n = 0; n < 5000; n++) { var d = (byte[])good.Clone(); for (int i = 0; i < 1 + n % 4; i++) d[rnd.Next(d.Length)] = (byte)rnd.Next(256); try { Studies.ParseMarks(d); } catch (DicomException) { } catch (Exception e) { strange++; Console.WriteLine("      " + e.GetType().Name + ": " + e.Message); } } Ok("5,000 damaged measurements files never crash it", strange == 0);
        Ok("A file from a newer version says so", Throws<DicomException>(() => Studies.ParseMarks(Encoding.UTF8.GetBytes("DICOM Viewer measurements 2\nend\t0\n")))); var bad = Open(new Studies(), new[] { a, Save("broken\\x.dvm", good.Take(50).ToArray()) }); Ok("A damaged one is named, and the scans still open", bad.Found.Count == 1 && bad.Problems.Count == 1 && bad.Problems[0].Contains("x.dvm"));
    }
}
