using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// What one measurements file holds. "Mark" lines are measurements and notes, "key" lines are key images, "scale" lines are scales set by the reader.
class MarksFile
{
    public string Path = "", Stamp = ""; public bool Beside;   // Path is empty inside a zip file. Beside: found next to an opened scan, not chosen by the reader
    public readonly Dictionary<string, List<Mark>> Marks = new Dictionary<string, List<Mark>>(); public readonly HashSet<string> Keys = new HashSet<string>(); public readonly Dictionary<string, double[]> Scales = new Dictionary<string, double[]>();
    public IEnumerable<string> Ids { get { return Marks.Keys.Concat(Keys).Concat(Scales.Keys).Distinct(); } }
}

// Saving measurements in a small file of their own, so the scans never change.
// The file holds image numbers, positions and typed notes, but no patient name.
partial class Studies
{
    // ===================== VARIABLES =====================
    public const string MarksExtension = ".dvm";
    const string FirstLine = "DICOM Viewer measurements 1"; const int LargestMarksFile = 50000000;
    // =====================================================

    public readonly Dictionary<string, double[]> Scales = new Dictionary<string, double[]>();
    readonly Dictionary<string, Item> owners = new Dictionary<string, Item>();        // which opened file an image came from
    readonly Dictionary<string, string> saved = new Dictionary<string, string>();     // what is on the disk for an image
    readonly Dictionary<string, string> from = new Dictionary<string, string>();      // the measurements file it is in
    readonly Dictionary<string, string> stamps = new Dictionary<string, string>();    // date and size of each measurements file when it was last read or written

    void ClearSaved() { lock (owners) { owners.Clear(); Scales.Clear(); } saved.Clear(); from.Clear(); stamps.Clear(); }

    // The part of an image's key that is the same for every frame of the file
    public static string FileOf(string key) { int a = key.StartsWith("mpr:") ? 4 : 0, b = key.IndexOf('#', a); return b < 0 ? key.Substring(a) : key.Substring(a, b - a); }
    static string Person(Item i) { return i == null ? "" : i.PatientId + "|" + i.Patient + "|" + i.Birth + (i.PatientId == "" ? "|" + i.StudyUid : ""); }
    Item Owner(string id) { Item i; lock (owners) return owners.TryGetValue(FileOf(id), out i) ? i : null; }

    // Called for every image that is read, also from other threads
    public void Register(List<Frame> frames, Item item)
    {
        lock (owners) foreach (var f in frames)
        {
            string file = FileOf(f.Key); double[] s; owners[file] = item;
            if (Scales.TryGetValue(file, out s) && !f.HasPlane && f.Regions.Count == 0) { f.SpX = s[0]; f.SpY = s[1]; f.SpacingNote = "scale set by reader"; }
        }
    }

    public void KeepScale(Frame f) { lock (owners) Scales[FileOf(f.Key)] = new[] { f.SpX, f.SpY }; }

    // ---- What an image has on it, as lines of text ----

    static string Number(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
    static string Line(string id, Mark m) { return "mark\t" + Uri.EscapeDataString(id) + "\t" + m.Shape + "\t" + string.Join(" ", m.P.Select(p => Number(p.X) + "," + Number(p.Y)).ToArray()) + "\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(m.Text)); }

    string Lines(string id)
    {
        var t = new StringBuilder(); List<Mark> marks; double[] s;
        if (Marks.TryGetValue(id, out marks)) foreach (var m in marks) t.Append(Line(id, m)).Append('\n');
        if (Keys.Contains(id)) t.Append("key\t" + Uri.EscapeDataString(id) + "\n");
        if (Scales.TryGetValue(id, out s)) t.Append("scale\t" + Uri.EscapeDataString(id) + "\t" + Number(s[0]) + "\t" + Number(s[1]) + "\n");
        return t.ToString();
    }

    string Saved(string id) { string t; return saved.TryGetValue(id, out t) ? t : ""; }
    List<string> Ids() { return Marks.Keys.Concat(Keys).Concat(Scales.Keys).Concat(saved.Keys).Distinct().ToList(); }

    // One opened file for each patient who has measurements that are not on the disk yet
    public List<Item> Unsaved() { return Ids().Where(id => Lines(id) != Saved(id)).Select(Owner).Where(i => i != null).GroupBy(Person).Select(g => g.First()).ToList(); }

    // ---- Saving ----

    static string Stamp(string path) { var f = new FileInfo(path); return f.Exists ? f.LastWriteTimeUtc.Ticks + "|" + f.Length : ""; }

    // The file these measurements belong in, or null when there is none, or when something else changed it in the meantime
    string Home(string id) { string path; return from.TryGetValue(id, out path) && stamps[path] == Stamp(path) ? path : null; }
    string HomeOf(Item patient) { string who = Person(patient); return Ids().Where(id => Person(Owner(id)) == who).Select(Home).FirstOrDefault(p => p != null); }

    public bool NeedsPath(Item patient) { string who = Person(patient); return HomeOf(patient) == null || Ids().Any(id => Person(Owner(id)) == who && from.ContainsKey(id) && Home(id) == null); }

    // The folder that holds the whole study, so the measurements are found again when it is opened
    public string Folder(Item patient)
    {
        string best = null; if (patient.Practice) return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        foreach (var i in Items.Where(i => Group(i) == Group(patient))) { string d = Path.GetDirectoryName(Path.GetFullPath(i.Path)); if (best == null) best = d; while (best != null && !(d + "\\").StartsWith(best.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) best = Path.GetDirectoryName(best); }
        try { if (best != null && Directory.Exists(best) && (best.StartsWith("\\\\") || new DriveInfo(best).DriveType != DriveType.CDRom)) return best; } catch (ArgumentException) { }
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    public static string FreeName(string folder) { string name = "Measurements" + MarksExtension; for (int n = 2; File.Exists(Path.Combine(folder, name)); n++) name = "Measurements " + n + MarksExtension; return name; }

    // Saves one patient. Measurements stay in the file they came from. Everything else goes to "path", or to the file already in use.
    public void Save(Item patient, string path)
    {
        string who = Person(patient), main = path ?? HomeOf(patient); if (main == null) throw new IOException("Choose where to save the measurements."); main = Path.GetFullPath(main);
        var all = Ids(); var target = new Dictionary<string, string>(); var moved = new HashSet<string>();
        foreach (var id in all.Where(id => Person(Owner(id)) == who)) { string home = Home(id); if (home == null && from.ContainsKey(id)) moved.Add(from[id]); target[id] = home ?? main; }
        foreach (var id in all.Where(id => !target.ContainsKey(id) && from.ContainsKey(id))) if (moved.Contains(from[id])) target[id] = main; else if (target.ContainsValue(from[id])) target[id] = from[id];   // also in the same file, but not open now
        foreach (var file in target.GroupBy(t => t.Value).ToList())
        {
            var text = file.ToDictionary(t => t.Key, t => Lines(t.Key)); if (file.Key != main && text.All(t => t.Value == Saved(t.Key))) continue;
            Write(file.Key, string.Concat(text.Values)); stamps[file.Key] = Stamp(file.Key);
            foreach (var t in text) if (t.Value == "") { saved.Remove(t.Key); from.Remove(t.Key); } else { saved[t.Key] = t.Value; from[t.Key] = file.Key; }
        }
    }

    // Writes beside the old file first, so a full disk or a power cut can't destroy what was saved before
    static void Write(string path, string lines)
    {
        string fresh = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp"; var data = new UTF8Encoding(false).GetBytes(FirstLine + "\n" + lines + "end\t" + lines.Count(c => c == '\n') + "\n");
        try
        {
            using (var f = new FileStream(fresh, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) f.Write(data, 0, data.Length);
            if (File.Exists(path)) File.Replace(fresh, path, null); else File.Move(fresh, path);
        }
        finally { try { File.Delete(fresh); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    // ---- Reading ----

    static DicomException BadMarks() { return new DicomException("This measurements file is damaged, so nothing was taken from it."); }

    static MarksFile ReadMarks(string path)
    {
        string stamp = Stamp(path); using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (f.Length > LargestMarksFile) throw BadMarks(); var m = ParseMarks(Item.Take(f, f.Length, LargestMarksFile, true)); m.Path = Path.GetFullPath(path); m.Stamp = stamp; return m; }
    }

    public static MarksFile ParseMarks(byte[] data)
    {
        var lines = Encoding.UTF8.GetString(data).Replace("\r", "").Split('\n'); var m = new MarksFile();
        if (lines[0] != FirstLine) { if (lines[0].StartsWith("DICOM Viewer measurements ")) throw new DicomException("These measurements were saved by a newer version of this app."); throw BadMarks(); }
        if (lines.Length < 3 || lines[lines.Length - 1] != "" || lines[lines.Length - 2] != "end\t" + (lines.Length - 3)) throw BadMarks();
        try
        {
            for (int n = 1; n < lines.Length - 2; n++)
            {
                var p = lines[n].Split('\t'); string id = Uri.UnescapeDataString(p[1]); if (id == "") throw BadMarks();
                if (p[0] == "key" && p.Length == 2) m.Keys.Add(id);
                else if (p[0] == "scale" && p.Length == 4) { var s = new[] { Real(p[2]), Real(p[3]) }; if (s[0] <= 0 || s[1] <= 0) throw BadMarks(); m.Scales[id] = s; }
                else if (p[0] == "mark" && p.Length == 5)
                {
                    var mark = new Mark { Text = Encoding.UTF8.GetString(Convert.FromBase64String(p[4])) }; if (!Enum.IsDefined(typeof(Shape), p[2])) throw BadMarks(); mark.Shape = (Shape)Enum.Parse(typeof(Shape), p[2]);
                    foreach (var pair in p[3].Split(' ')) { var xy = pair.Split(','); if (xy.Length != 2) throw BadMarks(); mark.P.Add(new System.Drawing.PointF((float)Real(xy[0]), (float)Real(xy[1]))); }
                    if (mark.P.Count != Mark.PointsFor(mark.Shape)) throw BadMarks(); List<Mark> list; if (!m.Marks.TryGetValue(id, out list)) m.Marks[id] = list = new List<Mark>(); list.Add(mark);
                }
                else throw BadMarks();
            }
        }
        catch (FormatException) { throw BadMarks(); } catch (OverflowException) { throw BadMarks(); } catch (IndexOutOfRangeException) { throw BadMarks(); }
        return m;
    }

    static double Real(string t) { double v = double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture); if (!(Math.Abs(v) < 1e7)) throw BadMarks(); return v; }

    // Adds what was read to what is on the images now. Runs on the window's thread.
    public void Take(OpenResult r)
    {
        foreach (var m in r.MarksFiles)
        {
            string old; if (m.Path != "" && stamps.TryGetValue(m.Path, out old) && old == m.Stamp) continue;   // already read, and maybe changed on screen since
            if (m.Path != "") stamps[m.Path] = m.Stamp;
            foreach (var id in m.Ids.ToList())
            {
                bool same = Lines(id) == Saved(id); List<Mark> more, list; double[] s;
                if (m.Marks.TryGetValue(id, out more)) { if (!Marks.TryGetValue(id, out list)) Marks[id] = list = new List<Mark>(); foreach (var k in more) if (!list.Any(o => Line(id, o) == Line(id, k))) list.Add(k); }
                if (m.Keys.Contains(id)) Keys.Add(id); if (m.Scales.TryGetValue(id, out s) && !Scales.ContainsKey(id)) lock (owners) Scales[id] = s;
                if (same) saved[id] = Lines(id); if (m.Path != "" && !from.ContainsKey(id)) from[id] = m.Path;
            }
        }
    }
}
