using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

// One stored file: a DICOM image file or a document
class Item
{
    public string Id = "", Name = "", Hash = "", PatientId = "", Patient = "", Birth = "", Sex = "", StudyUid = "", StudyDate = "", StudyTime = "", StudyText = "", Accession = "";
    public string SeriesUid = "", SeriesText = "", Modality = "", SopUid = "", Syntax = "", Added = "", BodyPart = "", Referrer = "";
    public int SeriesNumber, InstanceNumber, Frames, Rows, Columns;
    public long Size;
    public bool IsDicom;

    public void Write(BinaryWriter w)
    {
        foreach (var s in new[] { Id, Name, Hash, PatientId, Patient, Birth, Sex, StudyUid, StudyDate, StudyTime, StudyText, Accession, SeriesUid, SeriesText, Modality, SopUid, Syntax, Added, BodyPart, Referrer }) w.Write(s ?? "");
        w.Write(SeriesNumber); w.Write(InstanceNumber); w.Write(Frames); w.Write(Rows); w.Write(Columns); w.Write(Size); w.Write(IsDicom);
    }

    public static Item Read(BinaryReader r)
    {
        var i = new Item();
        i.Id = r.ReadString(); i.Name = r.ReadString(); i.Hash = r.ReadString(); i.PatientId = r.ReadString(); i.Patient = r.ReadString(); i.Birth = r.ReadString(); i.Sex = r.ReadString();
        i.StudyUid = r.ReadString(); i.StudyDate = r.ReadString(); i.StudyTime = r.ReadString(); i.StudyText = r.ReadString(); i.Accession = r.ReadString();
        i.SeriesUid = r.ReadString(); i.SeriesText = r.ReadString(); i.Modality = r.ReadString(); i.SopUid = r.ReadString(); i.Syntax = r.ReadString(); i.Added = r.ReadString(); i.BodyPart = r.ReadString(); i.Referrer = r.ReadString();
        i.SeriesNumber = r.ReadInt32(); i.InstanceNumber = r.ReadInt32(); i.Frames = r.ReadInt32(); i.Rows = r.ReadInt32(); i.Columns = r.ReadInt32(); i.Size = r.ReadInt64(); i.IsDicom = r.ReadBoolean();
        return i;
    }
}

// The encrypted folder. On disk:
//   vault.key    settings for unlocking, plus the master key encrypted twice (password, recovery key)
//   index.dat    encrypted list of everything stored, with notes and measurements
//   audit.dat    encrypted activity log; each entry is chained to the one before it
//   files\*.bin  one encrypted file each, with a random name and its own random key
class Vault : IDisposable
{
    // ===================== VARIABLES =====================
    public const int Iterations = 600000;
    public const int MinPassword = 12;
    const int Chunk = 1 << 20;
    // =====================================================

    static readonly byte[] KeyMagic = Encoding.ASCII.GetBytes("DCMVAULT1"), FileMagic = Encoding.ASCII.GetBytes("DVF1");
    static readonly byte[] IndexTag = Encoding.ASCII.GetBytes("index");

    public readonly string Folder;
    public readonly List<Item> Items = new List<Item>();
    public readonly Dictionary<string, string> Extra = new Dictionary<string, string>();   // notes, measurements, key images, settings
    public string Warning = "";
    readonly object gate = new object();
    byte[] master, indexKey, fileKey, auditKey, lastAudit = new byte[16];
    int auditCount;
    FileStream hold;

    Vault(string folder) { Folder = folder; }

    string PathOf(string name) { return Path.Combine(Folder, name); }
    string FileOf(Item item)
    {
        Guid ok;
        if (!Guid.TryParseExact(item.Id, "N", out ok)) throw new TamperedException();   // an ID can never point outside the vault
        return Path.Combine(Folder, "files", item.Id + ".bin");
    }

    public static bool Exists(string folder) { return File.Exists(Path.Combine(folder, "vault.key")); }

    // Empty when the password is acceptable, otherwise the reason it is not
    public static string PasswordProblem(string password)
    {
        if (password.Length < MinPassword) return "Use at least " + MinPassword + " characters. A few random words work well.";
        if (password.Distinct().Count() < 6) return "That password repeats itself too much.";
        string low = password.ToLowerInvariant();
        foreach (var weak in new[] { "password", "123456", "qwerty", "letmein", "abcdef", "111111" })
            if (low.Contains(weak) && password.Length - weak.Length < 10) return "That password is too easy to guess.";
        return "";
    }

    public static Vault Create(string folder, string password, out string recoveryKey)
    {
        string problem = PasswordProblem(password);
        if (problem != "") throw new ArgumentException(problem);
        if (Exists(folder)) throw new IOException("There is already a vault in this folder.");
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new IOException("Choose an empty or new folder.");
        Directory.CreateDirectory(folder);
        Restrict(folder);
        Directory.CreateDirectory(Path.Combine(folder, "files"));
        var v = new Vault(folder);
        v.Hold();
        try
        {
            v.SetMaster(Crypto.Random(Crypto.KeySize));
            recoveryKey = Crypto.NewRecoveryKey();
            v.WriteKeys(Wrap(v.master, password, "password"), Wrap(v.master, Crypto.CleanRecoveryKey(recoveryKey), "recovery"));
            v.Save();
            v.Audit("Vault created");
            v.Save();
            return v;
        }
        catch { v.Dispose(); throw; }
    }

    // Only this Windows account, administrators and the system can open the folder
    static void Restrict(string folder)
    {
        try
        {
            var rules = new DirectorySecurity();
            rules.SetAccessRuleProtection(true, false);
            var all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (IdentityReference who in new IdentityReference[] { WindowsIdentity.GetCurrent().User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(folder, rules);
        }
        catch (Exception) { }   // FAT/exFAT drives have no permissions; the encryption does not depend on them
    }

    public static Vault Open(string folder, string secret, bool isRecoveryKey)
    {
        var v = new Vault(folder);
        v.Hold();
        try
        {
            byte[] byPassword, byRecovery;
            ReadKeys(folder, out byPassword, out byRecovery);
            v.SetMaster(isRecoveryKey ? Unwrap(byRecovery, Crypto.CleanRecoveryKey(secret), "recovery") : Unwrap(byPassword, secret, "password"));
            v.Load();
            v.LoadAudit();
            v.FinishDeletes();
            v.FindUnlisted();
            v.Audit(isRecoveryKey ? "Unlocked with the recovery key" : "Unlocked");
            return v;
        }
        catch { v.Dispose(); throw; }
    }

    // Stops two copies of the app from changing the vault at once
    void Hold()
    {
        try { hold = new FileStream(PathOf("vault.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException) { throw new IOException("This vault is already open in another window."); }
    }

    void SetMaster(byte[] key)
    {
        master = key;
        indexKey = Crypto.SubKey(key, "index"); fileKey = Crypto.SubKey(key, "files"); auditKey = Crypto.SubKey(key, "audit");
    }

    // iterations + salt + sealed master key. The settings are authenticated along with the key.
    static byte[] Wrap(byte[] master, string secret, string slot)
    {
        var head = BitConverter.GetBytes(Iterations).Concat(Crypto.Random(32)).ToArray();
        var key = Crypto.Stretch(secret, head.Skip(4).ToArray(), Iterations);
        try { return head.Concat(Crypto.SealBox(key, master, head.Concat(Encoding.ASCII.GetBytes(slot)).ToArray())).ToArray(); }
        finally { Crypto.Wipe(key); }
    }

    static byte[] Unwrap(byte[] slotData, string secret, string slot)
    {
        var head = slotData.Take(36).ToArray();
        int iterations = BitConverter.ToInt32(head, 0);
        if (iterations < 100000 || iterations > 20000000) throw new TamperedException("vault.key is damaged. Restore it from a backup.");
        var key = Crypto.Stretch(secret, head.Skip(4).ToArray(), iterations);
        try { return Crypto.OpenBox(key, slotData.Skip(36).ToArray(), head.Concat(Encoding.ASCII.GetBytes(slot)).ToArray()); }
        finally { Crypto.Wipe(key); }
    }

    const int SlotSize = 36 + Crypto.NonceSize + Crypto.KeySize + Crypto.TagSize;

    static void ReadKeys(string folder, out byte[] byPassword, out byte[] byRecovery)
    {
        var data = File.ReadAllBytes(Path.Combine(folder, "vault.key"));
        if (data.Length != KeyMagic.Length + SlotSize * 2 || !data.Take(KeyMagic.Length).SequenceEqual(KeyMagic)) throw new TamperedException("vault.key is damaged. Restore it from a backup.");
        byPassword = data.Skip(KeyMagic.Length).Take(SlotSize).ToArray();
        byRecovery = data.Skip(KeyMagic.Length + SlotSize).ToArray();
    }

    void WriteKeys(byte[] byPassword, byte[] byRecovery) { WriteSafely(PathOf("vault.key"), KeyMagic.Concat(byPassword).Concat(byRecovery).ToArray(), false); }

    public bool CheckPassword(string password)
    {
        byte[] a, b;
        ReadKeys(Folder, out a, out b);
        try { Crypto.Wipe(Unwrap(a, password, "password")); return true; } catch (TamperedException) { return false; }
    }

    public void ChangePassword(string password)
    {
        string problem = PasswordProblem(password);
        if (problem != "") throw new ArgumentException(problem);
        byte[] a, b;
        ReadKeys(Folder, out a, out b);
        WriteKeys(Wrap(master, password, "password"), b);
        Audit("Password changed");
    }

    public string ReplaceRecoveryKey()
    {
        byte[] a, b;
        ReadKeys(Folder, out a, out b);
        string key = Crypto.NewRecoveryKey();
        WriteKeys(a, Wrap(master, Crypto.CleanRecoveryKey(key), "recovery"));
        Audit("Recovery key replaced");
        return key;
    }

    // Write to a new file, force it to disk, then swap it in, so a power cut can't leave half a file
    static void WriteSafely(string path, byte[] data, bool keepOld)
    {
        string temp = path + ".new";
        using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(data, 0, data.Length); f.Flush(true); }
        if (File.Exists(path)) File.Replace(temp, path, keepOld ? path + ".bak" : null, true);
        else File.Move(temp, path);
    }

    // ---- Index ----

    public void Save()
    {
        lock (gate)
        {
            if (master == null) throw new ObjectDisposedException("Vault");
            using (var stream = new MemoryStream())
            {
                using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    w.Write(1); w.Write(auditCount); w.Write(lastAudit);
                    w.Write(Items.Count);
                    foreach (var i in Items) i.Write(w);
                    w.Write(Extra.Count);
                    foreach (var p in Extra) { w.Write(p.Key); w.Write(p.Value); }
                }
                var plain = stream.ToArray();
                WriteSafely(PathOf("index.dat"), Crypto.SealBox(indexKey, plain, IndexTag), true);
                Crypto.Wipe(plain); Crypto.Wipe(stream.GetBuffer());
            }
        }
    }

    int expectedAudit;
    byte[] expectedTag;

    void Load()
    {
        try { LoadIndex(PathOf("index.dat")); }
        catch (Exception e)
        {
            if (!(e is TamperedException || e is IOException)) throw;
            try
            {
                LoadIndex(PathOf("index.dat.bak"));
                Warning = "The main index was damaged, so the previous copy was used. Your last change to notes or measurements may be missing.";
            }
            catch (Exception e2)
            {
                if (!(e2 is TamperedException || e2 is IOException)) throw;
                Items.Clear(); Extra.Clear(); expectedAudit = 0; expectedTag = new byte[16];
                Warning = "Both copies of the index were damaged, so the list was rebuilt from the stored files. Notes and measurements are missing. If you have a backup, use it.";
            }
        }
    }

    // Files that are in the folder but not in the list, for example after a power cut during an import
    void FindUnlisted()
    {
        var known = new HashSet<string>(Items.Select(i => i.Id)); int found = 0, bad = 0;
        foreach (var path in Directory.GetFiles(PathOf("files"), "*.bin"))
        {
            Guid ok; string id = Path.GetFileNameWithoutExtension(path);
            if (known.Contains(id) || !Guid.TryParseExact(id, "N", out ok)) continue;
            long inside = new FileInfo(path).Length - 4 - Crypto.NonceSize - Crypto.KeySize - Crypto.TagSize, chunks = Math.Max(1, (inside + Chunk + Crypto.TagSize - 1) / (Chunk + Crypto.TagSize));
            var item = new Item { Id = id, Size = inside - chunks * Crypto.TagSize, Added = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"), StudyUid = "documents", StudyText = "Documents", Modality = "DOC", Name = "Recovered file " + id.Substring(0, 8) };
            try
            {
                using (var sha = SHA256.Create())
                using (var s = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) { Read(item, s); s.FlushFinalBlock(); item.Hash = Crypto.Hex(sha.Hash); }
                if (item.Size < 2000000000)
                {
                    var data = Read(item);
                    try { if (DicomFile.LooksLikeDicom(data, data.Length)) DicomFile.Read(data).Describe(item); } catch (DicomException) { }
                    Crypto.Wipe(data);
                }
                Items.Add(item); found++;
            }
            catch (Exception e) { if (!(e is TamperedException || e is IOException)) throw; bad++; }
        }
        if (found == 0 && bad == 0) return;
        if (found > 0) { Warning = (Warning + " " + found + " stored file(s) were missing from the list and have been added back.").Trim(); Audit("Added " + found + " unlisted file(s) back to the list"); Save(); }
        if (bad > 0) Warning = (Warning + " " + bad + " file(s) in the vault folder are damaged and could not be listed.").Trim();
    }

    // A delete that was interrupted is completed, so deleted files never come back
    void FinishDeletes()
    {
        string waiting = Get("deleting"); if (waiting == "") return;
        foreach (var id in waiting.Split(' ')) Shred(new Item { Id = id });
        Set("deleting", "");
    }

    void LoadIndex(string path)
    {
        var plain = Crypto.OpenBox(indexKey, File.ReadAllBytes(path), IndexTag);
        Items.Clear(); Extra.Clear();
        using (var r = new BinaryReader(new MemoryStream(plain), Encoding.UTF8))
        {
            if (r.ReadInt32() != 1) throw new IOException("This vault was made by a newer version of the app.");
            expectedAudit = r.ReadInt32(); expectedTag = r.ReadBytes(16);
            for (int n = r.ReadInt32(); n > 0; n--) Items.Add(Item.Read(r));
            for (int n = r.ReadInt32(); n > 0; n--) { string key = r.ReadString(); Extra[key] = r.ReadString(); }
        }
        Crypto.Wipe(plain);
    }

    public string Get(string key) { string v; lock (gate) return Extra.TryGetValue(key, out v) ? v : ""; }

    public void Set(string key, string value)
    {
        lock (gate) { if (string.IsNullOrEmpty(value)) Extra.Remove(key); else Extra[key] = value; }
        Save();
    }

    // ---- Activity log ----

    byte[] AuditLink(int number, byte[] previous) { return BitConverter.GetBytes(number).Concat(previous).ToArray(); }

    public void Audit(string text)
    {
        lock (gate)
        {
            if (master == null) return;
            var box = Crypto.SealBox(auditKey, Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + Environment.UserName + "\t" + text), AuditLink(auditCount, lastAudit));
            using (var f = new FileStream(PathOf("audit.dat"), FileMode.Append, FileAccess.Write))
            {
                f.Write(BitConverter.GetBytes(box.Length), 0, 4); f.Write(box, 0, box.Length); f.Flush(true);
            }
            lastAudit = box.Skip(box.Length - 16).ToArray(); auditCount++;
        }
    }

    public List<string> AuditEntries()
    {
        byte[] last; int count; bool whole;
        lock (gate) return ReadAudit(out last, out count, out whole);
    }

    List<string> ReadAudit(out byte[] last, out int count, out bool whole)
    {
        var entries = new List<string>();
        last = new byte[16]; count = 0; whole = expectedAudit == 0;
        if (!File.Exists(PathOf("audit.dat"))) return entries;
        var data = File.ReadAllBytes(PathOf("audit.dat"));
        int at = 0;
        try
        {
            while (at < data.Length)
            {
                int size = at + 4 <= data.Length ? BitConverter.ToInt32(data, at) : -1;
                if (size < 28 || size > data.Length - at - 4) throw new TamperedException();
                var box = new byte[size];
                Buffer.BlockCopy(data, at + 4, box, 0, size);
                entries.Add(Encoding.UTF8.GetString(Crypto.OpenBox(auditKey, box, AuditLink(count, last))));
                last = box.Skip(size - 16).ToArray(); count++; at += 4 + size;
                if (count == expectedAudit && last.SequenceEqual(expectedTag)) whole = true;
            }
        }
        catch (TamperedException) { whole = false; }
        return entries;
    }

    void LoadAudit()
    {
        bool whole;
        ReadAudit(out lastAudit, out auditCount, out whole);
        if (whole) return;
        // Keep the damaged log as evidence and start a new one
        if (File.Exists(PathOf("audit.dat"))) File.Move(PathOf("audit.dat"), PathOf("audit-damaged-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".dat"));
        lastAudit = new byte[16]; auditCount = 0; expectedAudit = 0;
        Audit("WARNING: the previous activity log was cut short or changed outside the app");
        Save();
        Warning = (Warning + " The activity log was cut short or changed outside the app. It was kept as evidence and a new one was started.").Trim();
    }

    // ---- Files ----

    static byte[] ChunkNonce(long number, bool last)
    {
        var n = new byte[Crypto.NonceSize];
        Buffer.BlockCopy(BitConverter.GetBytes(number), 0, n, 0, 8);
        n[11] = (byte)(last ? 1 : 0);
        return n;
    }

    // Encrypts straight from the source to the vault. No unencrypted copy is ever written.
    public void Add(Item item, Stream source)
    {
        item.Id = Guid.NewGuid().ToString("N");
        item.Added = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm");
        string path = FileOf(item);
        var key = Crypto.Random(Crypto.KeySize);
        byte[] buffer = new byte[Chunk], next = new byte[Chunk], sealedChunk = new byte[Chunk + Crypto.TagSize];
        try
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(FileMagic, 0, 4);
                var wrapped = Crypto.SealBox(fileKey, key, Encoding.ASCII.GetBytes(item.Id));
                f.Write(wrapped, 0, wrapped.Length);
                int have = Fill(source, buffer);
                long number = 0, total = 0;
                while (true)
                {
                    int more = have == Chunk ? Fill(source, next) : 0;
                    bool last = more == 0;
                    Crypto.Seal(key, ChunkNonce(number++, last), null, buffer, 0, have, sealedChunk, 0);
                    f.Write(sealedChunk, 0, have + Crypto.TagSize);
                    sha.TransformBlock(buffer, 0, have, null, 0);
                    total += have;
                    if (last) break;
                    var swap = buffer; buffer = next; next = swap; have = more;
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                item.Hash = Crypto.Hex(sha.Hash); item.Size = total;
                f.Flush(true);
            }
        }
        catch { try { File.Delete(path); } catch (IOException) { } throw; }
        finally { Crypto.Wipe(key); Crypto.Wipe(buffer); Crypto.Wipe(next); }
        lock (gate) Items.Add(item);
    }

    static int Fill(Stream s, byte[] buffer)
    {
        int have = 0, n;
        while (have < buffer.Length && (n = s.Read(buffer, have, buffer.Length - have)) > 0) have += n;
        return have;
    }

    // Decrypts into the given stream. Every chunk is checked before any of it is used.
    public void Read(Item item, Stream target)
    {
        byte[] wrapKey = fileKey;
        if (wrapKey == null) throw new ObjectDisposedException("Vault");
        byte[] key = null, sealedChunk = new byte[Chunk + Crypto.TagSize], plain = new byte[Chunk];
        try
        {
            using (var f = new FileStream(FileOf(item), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                var head = new byte[4 + Crypto.NonceSize + Crypto.KeySize + Crypto.TagSize];
                if (Fill(f, head) != head.Length || !head.Take(4).SequenceEqual(FileMagic)) throw new TamperedException();
                key = Crypto.OpenBox(wrapKey, head.Skip(4).ToArray(), Encoding.ASCII.GetBytes(item.Id));
                long number = 0, total = 0;
                while (true)
                {
                    int size = Fill(f, sealedChunk) - Crypto.TagSize;
                    if (size < 0) throw new TamperedException();
                    bool last = f.Position == f.Length;
                    Crypto.Open(key, ChunkNonce(number++, last), null, sealedChunk, 0, size, plain, 0);
                    target.Write(plain, 0, size);
                    total += size;
                    if (last) break;
                }
                if (total != item.Size) throw new TamperedException();
            }
        }
        finally { Crypto.Wipe(key); Crypto.Wipe(plain); }
    }

    public byte[] Read(Item item)
    {
        if (item.Size > int.MaxValue - 64) throw new IOException("This file is too large to open here. Save a copy instead.");
        var data = new byte[item.Size];
        using (var m = new MemoryStream(data)) Read(item, m);
        return data;
    }

    public void ExportTo(Item item, string path)
    {
        bool done = false;
        try
        {
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) Read(item, f);
            done = true;
        }
        finally { if (!done && File.Exists(path)) File.Delete(path); }
    }

    // Overwrites the file's own key first, so the rest can't be decrypted even if it is recovered from the disk
    public void Delete(IEnumerable<Item> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return;
        lock (gate) foreach (var i in list) Items.Remove(i);
        Set("deleting", string.Join(" ", list.Select(i => i.Id).ToArray()));
        foreach (var i in list) Shred(i);
        Set("deleting", "");
    }

    void Shred(Item item)
    {
        string path = FileOf(item);
        if (!File.Exists(path)) return;
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Write)) { var junk = Crypto.Random((int)Math.Min(f.Length, 4096)); f.Write(junk, 0, junk.Length); f.Flush(true); }
        File.Delete(path);
    }

    // Decrypts everything and compares it with the fingerprint taken at import. Returns the problems found.
    public List<string> Verify(Action<int, int> progress)
    {
        var problems = new List<string>();
        Item[] all;
        lock (gate) all = Items.ToArray();
        for (int n = 0; n < all.Length; n++)
        {
            if (progress != null) progress(n, all.Length);
            try
            {
                using (var sha = SHA256.Create())
                using (var s = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write))
                {
                    Read(all[n], s); s.FlushFinalBlock();
                    if (Crypto.Hex(sha.Hash) != all[n].Hash) problems.Add(all[n].Name + ": contents do not match");
                }
            }
            catch (FileNotFoundException) { problems.Add(all[n].Name + ": missing"); }
            catch (TamperedException) { problems.Add(all[n].Name + ": changed or damaged"); }
        }
        return problems;
    }

    // Copies the vault as it is, still encrypted. Stored files never change, so later backups only copy new ones.
    public int Backup(string target, Action<int, int> progress)
    {
        string full = Path.GetFullPath(target).TrimEnd('\\') + "\\", mine = Path.GetFullPath(Folder).TrimEnd('\\') + "\\";
        if (full.StartsWith(mine, StringComparison.OrdinalIgnoreCase) || mine.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose a folder outside the vault, ideally on another drive.");
        if (Exists(target))
        {
            if (!Shares(target)) throw new IOException("That folder holds a different vault. Choose another folder.");
        }
        else if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("Choose an empty or new folder, or an earlier backup of this vault.");
        Directory.CreateDirectory(Path.Combine(target, "files"));
        Audit("Backup made");
        Save();
        Item[] all;
        lock (gate) all = Items.ToArray();
        int copied = 0;
        for (int n = 0; n < all.Length; n++)
        {
            if (progress != null) progress(n, all.Length);
            string from = FileOf(all[n]), to = Path.Combine(target, "files", all[n].Id + ".bin");
            if (File.Exists(to) && new FileInfo(to).Length == new FileInfo(from).Length) continue;
            File.Copy(from, to + ".part", true);
            if (!SameFile(from, to + ".part")) throw new IOException("A copied file did not match. Check the backup drive.");
            if (File.Exists(to)) File.Delete(to);
            File.Move(to + ".part", to);
            copied++;
        }
        lock (gate) foreach (var name in new[] { "audit.dat", "index.dat", "vault.key" }) File.Copy(PathOf(name), Path.Combine(target, name), true);
        // What was deleted from the vault must not live on in its backup, or come back when the backup is used
        var kept = new HashSet<string>(all.Select(i => i.Id + ".bin"), StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(Path.Combine(target, "files"), "*.bin")) if (!kept.Contains(Path.GetFileName(f))) File.Delete(f);
        return copied;
    }

    bool Shares(string target)
    {
        try { Crypto.Wipe(Crypto.OpenBox(indexKey, File.ReadAllBytes(Path.Combine(target, "index.dat")), IndexTag)); return true; }
        catch (Exception) { return false; }
    }

    static bool SameFile(string a, string b)
    {
        using (var sha = SHA256.Create())
        using (var x = File.OpenRead(a))
        using (var y = File.OpenRead(b)) return sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
    }

    public void Dispose()
    {
        lock (gate)
        {
            foreach (var k in new[] { master, indexKey, fileKey, auditKey }) Crypto.Wipe(k);
            master = indexKey = fileKey = auditKey = null;
            Items.Clear(); Extra.Clear();
        }
        if (hold != null) { hold.Dispose(); hold = null; }
    }
}
