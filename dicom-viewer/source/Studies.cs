using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

// One opened DICOM file. The file stays where it is and is only ever read.
class Item
{
    public string Name = "", PatientId = "", Patient = "", Birth = "", Sex = "", StudyUid = "", StudyDate = "", StudyTime = "", StudyText = "", Accession = "";
    public string SeriesUid = "", SeriesText = "", Modality = "", SopUid = "", Syntax = "", BodyPart = "", Referrer = "";
    public int SeriesNumber, InstanceNumber, Frames, Rows, Columns;
    public string Path = ""; public int Entry = -1;   // Entry: position inside a zip file, or -1
    public long Size;

    public bool Practice { get { return Path == PracticeScan.Path; } }
    public string Id { get { return Path + (Entry < 0 ? "" : "|" + Entry); } }

    public byte[] Read()
    {
        try
        {
            using (var f = Practice ? PracticeScan.Open() : new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (Entry < 0) return Take(f, f.Length, int.MaxValue, true);
                using (var zip = new ZipArchive(f, ZipArchiveMode.Read))
                {
                    if (Entry >= zip.Entries.Count) throw new InvalidDataException();
                    using (var s = zip.Entries[Entry].Open()) return Take(s, zip.Entries[Entry].Length, int.MaxValue, false);
                }
            }
        }
        catch (UnauthorizedAccessException) { throw new IOException("Windows does not allow reading this file."); }
        catch (InvalidDataException) { throw new IOException("This zip file is damaged or was changed."); }
    }

    // Reads up to "most" bytes. The size given in a zip file can be false, so memory is only set aside as data arrives.
    public static byte[] Take(Stream s, long length, int most, bool sure)
    {
        if (length > Studies.Largest) throw new IOException("This file is larger than 2 GB.");
        int want = (int)Math.Min(length, most), at = 0, n; var data = new byte[sure ? want : Math.Min(want, 1 << 20)];
        while (at < want)
        {
            if (at == data.Length) Array.Resize(ref data, (int)Math.Min(want, data.Length * 2L));
            if ((n = s.Read(data, at, data.Length - at)) == 0) throw new IOException("This file is cut short.");
            at += n;
        }
        return data;
    }
}

class OpenResult
{
    public List<Item> Found = new List<Item>(); public List<string> Problems = new List<string>(); public List<MarksFile> MarksFiles = new List<MarksFile>(); public int NotDicom; public bool Stopped;
    public string Summary()
    {
        var t = new StringBuilder();
        if (Found.Count == 0 && !MarksFiles.Any(m => !m.Beside)) t.AppendLine(Stopped ? "Stopped before anything was opened." : "No DICOM files were found there.");
        if (Problems.Count > 0) t.AppendLine((Found.Count == 0 ? "\n" : Found.Count + " file(s) opened. ") + Problems.Count + " could not be opened:\n").AppendLine(string.Join("\n", Problems.Take(200).ToArray()));
        return t.ToString().Trim();
    }
}

// Everything that is open now, with the measurements made on it. Measurements are gone when the app closes, unless they are saved.
partial class Studies
{
    // ===================== VARIABLES =====================
    public const long Largest = 2000000000;
    const int Start = 1 << 18;   // patient and study details are nearly always in the first 256 KB
    // =====================================================

    public readonly List<Item> Items = new List<Item>();
    public readonly Dictionary<string, List<Mark>> Marks = new Dictionary<string, List<Mark>>(); public readonly HashSet<string> Keys = new HashSet<string>();
    readonly Dictionary<string, Item> known = new Dictionary<string, Item>();

    public static string Group(Item i) { return i.PatientId + "|" + i.StudyUid; }
    // Only the same ID, name and birth date together count as the same patient
    public static bool SamePatient(Item a, Item b) { return a.PatientId == b.PatientId && a.Patient == b.Patient && a.Birth == b.Birth && (a.PatientId != "" || a.StudyUid == b.StudyUid); }

    // The study of this file first, then the patient's other studies, so they can be compared
    public List<Item> WithOlder(Item first) { return Items.Where(i => Group(i) == Group(first)).Concat(Items.Where(i => Group(i) != Group(first) && SamePatient(i, first) && i.Frames > 0)).ToList(); }

    public void Clear() { Items.Clear(); Marks.Clear(); Keys.Clear(); known.Clear(); ClearSaved(); }

    public OpenResult Open(IEnumerable<string> paths, Action<string> say, Func<bool> stop)
    {
        var r = new OpenResult(); var chosen = paths.ToList(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Files(chosen, r).Concat(Beside(chosen)))
        {
            if (stop()) { r.Stopped = true; break; }
            string name = Path.GetFileName(path); if (name.ToUpperInvariant() == "DICOMDIR") continue;   // only a list of the other files
            say(r.Found.Count + " found. Reading " + name);
            try
            {
                if (IsMarks(name)) { if (seen.Add(Path.GetFullPath(path))) { var m = ReadMarks(path); m.Beside = !chosen.Contains(path); r.MarksFiles.Add(m); } continue; }
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (Path.GetExtension(path).ToLowerInvariant() == ".zip") Zip(f, path, r, say, stop);
                    else One(() => { f.Position = 0; return f; }, f.Length, new Item { Name = name, Path = path }, path, r);
                }
            }
            catch (IOException e) { r.Problems.Add(path + ": " + e.Message); }
            catch (DicomException e) { r.Problems.Add(path + ": " + e.Message); }
            catch (UnauthorizedAccessException) { r.Problems.Add(path + ": Windows does not allow reading this file"); }
            catch (InvalidDataException) { r.Problems.Add(path + ": damaged or password-protected"); }
        }
        return r;
    }

    static bool IsMarks(string name) { return name.EndsWith(MarksExtension, StringComparison.OrdinalIgnoreCase); }

    // Measurements files in the same folder as a scan that was opened by itself
    static IEnumerable<string> Beside(List<string> chosen)
    {
        var folders = chosen.Where(p => !IsMarks(p) && File.Exists(p)).Select(p => Path.GetDirectoryName(Path.GetFullPath(p))).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var d in folders) { string[] files; try { files = Directory.GetFiles(d); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; } foreach (var f in files) if (IsMarks(f)) yield return f; }
    }

    // One of the scans that come with the app
    public OpenResult OpenPractice(PracticeScan scan, Action<string> say, Func<bool> stop) { var r = new OpenResult(); using (var f = PracticeScan.Open()) Zip(f, PracticeScan.Path, r, say, stop, scan.Folder + "/"); return r; }

    void Zip(Stream file, string path, OpenResult r, Action<string> say, Func<bool> stop, string only = "")
    {
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            for (int n = 0; n < zip.Entries.Count; n++)
            {
                var entry = zip.Entries[n]; if (stop()) { r.Stopped = true; return; }
                if (!entry.FullName.StartsWith(only, StringComparison.Ordinal)) continue; if (entry.Name == "" || entry.Name.ToUpperInvariant() == "DICOMDIR") continue;
                say(r.Found.Count + " found. Reading " + entry.Name); string label = Path.GetFileName(path) + " > " + entry.FullName;
                try { if (IsMarks(entry.Name)) { using (var s = entry.Open()) r.MarksFiles.Add(ParseMarks(Item.Take(s, Math.Min(entry.Length, LargestMarksFile), LargestMarksFile, false))); continue; } One(() => entry.Open(), entry.Length, new Item { Name = entry.Name, Path = path, Entry = n }, label, r); }
                catch (InvalidDataException) { r.Problems.Add(label + ": damaged or password-protected"); }
                catch (DicomException e) { r.Problems.Add(label + ": " + e.Message); }
                catch (IOException e) { r.Problems.Add(label + ": " + e.Message); }
            }
    }

    // Reads only the details at the start of a file. The pixels are read when the series is shown.
    void One(Func<Stream> open, long length, Item item, string label, OpenResult r)
    {
        Func<int, byte[]> take = most => { var s = open(); try { return Item.Take(s, length, most, item.Entry < 0); } finally { if (item.Entry >= 0) s.Dispose(); } };
        if (length > Largest) { r.Problems.Add(label + ": larger than 2 GB"); return; }
        var data = take(Start); if (!DicomFile.LooksLikeDicom(data, data.Length)) { r.NotDicom++; return; }
        try
        {
            DicomFile file = null; bool all = data.Length == length;
            try { file = DicomFile.Read(data, true); } catch (DicomException) { if (all) throw; } catch (InvalidDataException) { if (all) throw; }
            if (!all && (file == null || file.PixelEnd == 0)) file = DicomFile.Read(take(int.MaxValue), true);
            if (file.PixelEnd > length) throw new DicomException("This DICOM file is cut short or damaged.");
            file.Describe(item); item.Size = length;
        }
        catch (DicomException e) { r.Problems.Add(label + ": " + e.Message); return; }
        string key = item.SopUid == "" ? item.Id : item.SopUid; Item old;
        if (known.TryGetValue(key, out old))
        {
            if (old.Id != item.Id && !old.Read().SequenceEqual(take(int.MaxValue))) { r.Problems.Add(label + ": a different version of this image is already open, so this one was left out"); return; }
            r.Found.Add(old); return;
        }
        known[key] = item; Items.Add(item); r.Found.Add(item);
    }

    static IEnumerable<string> Files(IEnumerable<string> paths, OpenResult r)
    {
        // Opening the DICOMDIR file of a disc means opening the disc
        var todo = new Stack<string>(paths.Select(p => Path.GetFileName(p).ToUpperInvariant() == "DICOMDIR" && File.Exists(p) ? Path.GetDirectoryName(Path.GetFullPath(p)) : p).Reverse());
        while (todo.Count > 0)
        {
            string p = todo.Pop(); if (!Directory.Exists(p)) { yield return p; continue; }
            string[] inside = null;
            try { inside = Directory.GetFileSystemEntries(p).Where(i => !Directory.Exists(i) || (File.GetAttributes(i) & FileAttributes.ReparsePoint) == 0).ToArray(); }
            catch (UnauthorizedAccessException) { r.Problems.Add(p + ": Windows does not allow opening this folder"); }
            catch (IOException e) { r.Problems.Add(p + ": " + e.Message); }
            if (inside == null) continue;
            Array.Sort(inside, StringComparer.OrdinalIgnoreCase); foreach (var i in Enumerable.Reverse(inside)) todo.Push(i);
        }
    }
}
