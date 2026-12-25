using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

class ImportResult
{
    public List<Item> Stored = new List<Item>();
    public int Added, Already, Documents; public List<string> Skipped = new List<string>(), Problems = new List<string>(); public bool Stopped;
    public string Summary()
    {
        var t = new StringBuilder();
        t.AppendLine(Added + " DICOM file(s) encrypted and stored." + (Stopped ? " You stopped the import before it finished." : ""));
        if (Documents > 0) t.AppendLine(Documents + " document(s) encrypted and stored.");
        if (Already > 0) t.AppendLine(Already + " file(s) were already in the vault.");
        if (Problems.Count > 0) t.AppendLine().AppendLine("NOT IMPORTED because of a problem (" + Problems.Count + "):").AppendLine(string.Join("\n", Problems.Take(200).ToArray()));
        if (Skipped.Count > 0) t.AppendLine().AppendLine("Skipped, not DICOM (" + Skipped.Count + "). Use Add documents for these:").AppendLine(string.Join("\n", Skipped.Take(200).ToArray()));
        if (Added + Documents > 0) t.AppendLine().AppendLine("The original files are still where they were, and they are NOT encrypted. Open the study to check it, then delete the originals yourself.");
        return t.ToString().Trim();
    }
}

static class Importer
{
    const long Largest = 2000000000;

    public static ImportResult Dicom(Vault vault, IEnumerable<string> paths, Action<string> progress, Func<bool> stop)
    {
        var r = new ImportResult(); var known = new Dictionary<string, string>();
        foreach (var i in vault.Items) if (i.IsDicom) known[i.SopUid == "" ? i.Hash : i.SopUid] = i.Hash;
        try
        {
            foreach (var path in Files(paths, r))
            {
                if (stop()) { r.Stopped = true; break; }
                progress(r.Added + " stored. Reading " + Path.GetFileName(path));
                try
                {
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        var head = new byte[132]; int n = f.Read(head, 0, 132); f.Position = 0;
                        if (n > 4 && head[0] == 'P' && head[1] == 'K' && Path.GetExtension(path).ToLowerInvariant() == ".zip") Zip(vault, f, Path.GetFileName(path), known, r, progress, stop);
                        else if (Path.GetFileName(path).ToUpperInvariant() == "DICOMDIR") continue;   // only an index of the other files
                        else if (!DicomFile.LooksLikeDicom(head, n)) r.Skipped.Add(path);
                        else if (f.Length > Largest) r.Problems.Add(path + ": larger than 2 GB");
                        else { var data = new byte[f.Length]; int at = 0, got; while (at < data.Length && (got = f.Read(data, at, data.Length - at)) > 0) at += got; One(vault, data, Path.GetFileName(path), path, known, r); }
                    }
                }
                catch (IOException e) { r.Problems.Add(path + ": " + e.Message); if (DiskFull(e)) break; }
                catch (UnauthorizedAccessException) { r.Problems.Add(path + ": Windows does not allow reading this file"); }
                catch (InvalidDataException) { r.Problems.Add(path + ": this zip file is damaged"); }
            }
        }
        finally
        {
            foreach (var g in r.Stored.GroupBy(i => i.PatientId + "|" + i.StudyUid)) vault.Audit("Imported " + g.Count() + " DICOM file(s)", g.First());
            vault.Audit("Import finished: " + r.Added + " DICOM file(s) stored, " + r.Already + " already there, " + r.Problems.Count + " problem(s)");
            vault.Save();
        }
        return r;
    }

    static bool DiskFull(IOException e) { int code = e.HResult & 0xFFFF; return code == 112 || code == 39; }

    static void Zip(Vault vault, Stream file, string name, Dictionary<string, string> known, ImportResult r, Action<string> progress, Func<bool> stop)
    {
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
            {
                if (stop()) { r.Stopped = true; return; }
                if (entry.Name == "" || entry.Name.ToUpperInvariant() == "DICOMDIR") continue;
                string label = name + " > " + entry.FullName;
                if (entry.Length > Largest) { r.Problems.Add(label + ": larger than 2 GB"); continue; }
                progress(r.Added + " stored. Reading " + entry.Name);
                try
                {
                    using (var s = entry.Open())
                    using (var m = new MemoryStream())
                    {
                        var buffer = new byte[81920]; int n;
                        while ((n = s.Read(buffer, 0, buffer.Length)) > 0) { m.Write(buffer, 0, n); if (m.Length > entry.Length) throw new InvalidDataException(); }
                        var data = m.ToArray();
                        if (DicomFile.LooksLikeDicom(data, data.Length)) One(vault, data, entry.Name, label, known, r); else r.Skipped.Add(label);
                    }
                }
                catch (InvalidDataException) { r.Problems.Add(label + ": damaged or password-protected"); }
            }
    }

    static void One(Vault vault, byte[] data, string name, string label, Dictionary<string, string> known, ImportResult r)
    {
        var item = new Item { Name = name };
        try { DicomFile.Read(data).Describe(item); }
        catch (DicomException e) { r.Problems.Add(label + ": " + e.Message); return; }
        string hash; using (var sha = SHA256.Create()) hash = Crypto.Hex(sha.ComputeHash(data));
        string key = item.SopUid == "" ? hash : item.SopUid, old;
        if (known.TryGetValue(key, out old))
        {
            if (old == hash) r.Already++; else r.Problems.Add(label + ": a different version of this image is already stored. Remove the stored one first if this one should replace it");
            return;
        }
        using (var m = new MemoryStream(data)) vault.Add(item, m);
        Crypto.Wipe(data);
        known[key] = hash; r.Added++; r.Stored.Add(item);
        if (item.Hash != hash) throw new IOException("The stored copy does not match the original.");
        if (r.Added % 500 == 0) vault.Save();   // so a crash during a long import loses little
    }

    static IEnumerable<string> Files(IEnumerable<string> paths, ImportResult r)
    {
        var todo = new Stack<string>(paths.Reverse());
        while (todo.Count > 0)
        {
            string p = todo.Pop();
            if (!Directory.Exists(p)) { yield return p; continue; }
            string[] inside = null;
            try { inside = Directory.GetFileSystemEntries(p); }
            catch (UnauthorizedAccessException) { r.Problems.Add(p + ": Windows does not allow opening this folder"); }
            catch (IOException e) { r.Problems.Add(p + ": " + e.Message); }
            if (inside == null) continue;
            Array.Sort(inside, StringComparer.OrdinalIgnoreCase);
            foreach (var i in Enumerable.Reverse(inside)) if ((File.GetAttributes(i) & FileAttributes.ReparsePoint) == 0 || !Directory.Exists(i)) todo.Push(i);
        }
    }

    // Any kind of file, filed under a study
    public static ImportResult Documents(Vault vault, IEnumerable<string> paths, Item study, Action<string> progress, Func<bool> stop)
    {
        var r = new ImportResult();
        try
        {
            foreach (var path in Files(paths, r))
            {
                if (stop()) { r.Stopped = true; break; }
                progress("Reading " + Path.GetFileName(path));
                try
                {
                    var item = new Item { Name = Path.GetFileName(path), Modality = "DOC" };
                    if (study != null) { item.PatientId = study.PatientId; item.Patient = study.Patient; item.Birth = study.Birth; item.Sex = study.Sex; item.StudyUid = study.StudyUid; item.StudyDate = study.StudyDate; item.StudyTime = study.StudyTime; item.StudyText = study.StudyText; item.Accession = study.Accession; item.Referrer = study.Referrer; }
                    else { item.StudyUid = "documents"; item.StudyText = "Documents"; }
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) vault.Add(item, f); vault.Audit("Added document " + item.Name, item);
                    r.Documents++;
                }
                catch (IOException e) { r.Problems.Add(path + ": " + e.Message); }
                catch (UnauthorizedAccessException) { r.Problems.Add(path + ": Windows does not allow reading this file"); }
            }
        }
        finally { vault.Save(); }
        return r;
    }

    // A file name that is safe on Windows and does not overwrite anything
    public static string FreeName(string folder, string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim(' ', '.'); if (name == "" ) name = "file"; if (name.Length > 120) name = name.Substring(0, 120);
        string stem = Path.GetFileNameWithoutExtension(name), type = Path.GetExtension(name), path = Path.Combine(folder, name);
        if (System.Text.RegularExpressions.Regex.IsMatch(stem, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) { stem = "_" + stem; path = Path.Combine(folder, stem + type); }
        for (int n = 2; File.Exists(path) || Directory.Exists(path); n++) path = Path.Combine(folder, stem + " (" + n + ")" + type);
        return path;
    }
}
