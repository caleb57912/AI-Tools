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
    public SafeKey Key;   // the file's own key, so it can be read even if the start of the file is lost

    public void Write(BinaryWriter w)
    {
        foreach (var s in new[] { Id, Name, Hash, PatientId, Patient, Birth, Sex, StudyUid, StudyDate, StudyTime, StudyText, Accession, SeriesUid, SeriesText, Modality, SopUid, Syntax, Added, BodyPart, Referrer }) w.Write(s ?? "");
        w.Write(SeriesNumber); w.Write(InstanceNumber); w.Write(Frames); w.Write(Rows); w.Write(Columns); w.Write(Size); w.Write(IsDicom); w.Write(Key == null ? 0 : Key.Size); if (Key != null) Key.Use(b => w.Write(b));
    }

    public static Item Read(BinaryReader r, int version)
    {
        var i = new Item();
        i.Id = r.ReadString(); i.Name = r.ReadString(); i.Hash = r.ReadString(); i.PatientId = r.ReadString(); i.Patient = r.ReadString(); i.Birth = r.ReadString(); i.Sex = r.ReadString();
        i.StudyUid = r.ReadString(); i.StudyDate = r.ReadString(); i.StudyTime = r.ReadString(); i.StudyText = r.ReadString(); i.Accession = r.ReadString();
        i.SeriesUid = r.ReadString(); i.SeriesText = r.ReadString(); i.Modality = r.ReadString(); i.SopUid = r.ReadString(); i.Syntax = r.ReadString(); i.Added = r.ReadString(); i.BodyPart = r.ReadString(); i.Referrer = r.ReadString();
        i.SeriesNumber = r.ReadInt32(); i.InstanceNumber = r.ReadInt32(); i.Frames = r.ReadInt32(); i.Rows = r.ReadInt32(); i.Columns = r.ReadInt32(); i.Size = r.ReadInt64(); i.IsDicom = r.ReadBoolean();
        if (version > 1) { int n = r.ReadInt32(); if (n == Crypto.KeySize) i.Key = SafeKey.From(r.ReadBytes(n)); else if (n != 0) throw new IOException("The index is damaged."); }
        return i;
    }
}

// The encrypted folder. On disk:
//   vault.key    the people who can sign in, and the master key sealed for each of them (see Keys.cs)
//   index.dat    encrypted list of everything stored, with notes and measurements
//   audit.dat    encrypted activity log; each entry is chained to the one before it
//   audit.head   encrypted position of the last log entry, so a shortened log is noticed
//   failed.dat   wrong passwords since the last sign-in; anyone can add to it, only the vault can read it
//   tries.dat    how many sign-ins in a row have failed, so the wait goes on after the app is restarted
//   files\*.bin  one encrypted file each, with a random name and its own random key
class Vault : IDisposable
{
    // ===================== VARIABLES =====================
    public const int Iterations = 600000;
    const int FreeTries = 5, LongestWait = 300;   // after 5 wrong sign-ins in a row, a wait of 5 seconds that doubles up to 5 minutes
    const int Chunk = 1 << 20;
    // =====================================================

    static readonly byte[] KeyMagic = Encoding.ASCII.GetBytes("DCMVAULT1"), FileMagic = Encoding.ASCII.GetBytes("DVF1");
    static readonly byte[] IndexTag = Encoding.ASCII.GetBytes("index");

    public readonly string Folder;
    public readonly List<Item> Items = new List<Item>();
    public readonly Dictionary<string, string> Extra = new Dictionary<string, string>();   // notes, measurements, key images, settings
    public string Warning = "";
    readonly object gate = new object();
    SafeKey master, indexKey, fileKey, auditKey; byte[] lastAudit = new byte[16];
    int auditCount, seenOutside;
    FileStream hold;
    KeyFile keys;
    public Person Me;             // who is signed in
    public bool Restored;         // this folder was just restored from a backup
    [ThreadStatic] public static Action<string> Halt;   // lets the tests stop a change half way
    static void Step(string name) { if (Halt != null) Halt(name); }

    Vault(string folder) { Folder = folder; }

    string PathOf(string name) { return Path.Combine(Folder, name); }
    string FileOf(Item item)
    {
        Guid ok;
        if (!Guid.TryParseExact(item.Id, "N", out ok)) throw new TamperedException();   // an ID can never point outside the vault
        return Path.Combine(Folder, "files", item.Id + ".bin");
    }

    public static bool Exists(string folder) { return File.Exists(Path.Combine(folder, "vault.key")); }

    public static string NameProblem(string name)
    {
        name = KeyFile.Clean(name);
        return name.Length < 2 || name.Length > 64 ? "Type a name of 2 to 64 characters." : name.Any(char.IsControl) ? "That name has characters that can't be used." : "";
    }

    public static Vault Create(string folder, string name, string password, out string recoveryKey)
    {
        string problem = NameProblem(name); if (problem == "") problem = Passwords.Problem(password, name);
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
            v.SetMaster(SafeKey.Random());
            recoveryKey = v.FirstPerson(name, password);
            v.Save();
            v.keys.Save(folder, v.master);
            v.Audit("Vault created");
            v.Save();
            return v;
        }
        catch { v.Dispose(); throw; }
    }

    string FirstPerson(string name, string password)
    {
        keys = new KeyFile(); keys.NewLogPair();
        Me = new Person { Name = KeyFile.Clean(name), Admin = true, Added = Now() }; keys.SetSecret(Me, password);
        return keys.NewRecovery();
    }

    static string Now() { return DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"); }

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

    public static bool NeedsUpgrade(string folder) { return KeyFile.IsOld(folder); }

    public static Vault Open(string folder, string name, string password)
    {
        var v = new Vault(folder);
        v.Hold();
        try
        {
            v.keys = KeyFile.Load(folder); v.CountTry(); var slot = v.keys.Find(name);
            if (slot == null) { Crypto.Stretch(password, new byte[32], Iterations).Dispose(); v.Failed("(unknown name)", "password"); throw new TamperedException(); }   // takes as long as a wrong password
            v.Unlock(slot, password, "password");
            v.Start(null);
            v.Audit(v.Me.MustChange ? "Signed in with a temporary password" : "Signed in");
            return v;
        }
        catch { v.Dispose(); throw; }
    }

    // The recovery key gives an administrator a new password. It works once: a new recovery key replaces it.
    public static Vault Recover(string folder, string recoveryKey, string name, string newPassword, out string newRecovery)
    {
        string problem = Passwords.Problem(newPassword, name); if (problem != "") throw new ArgumentException(problem);
        if (NeedsUpgrade(folder)) return UpgradeWith(folder, recoveryKey, true, name, newPassword, out newRecovery);
        var v = new Vault(folder);
        v.Hold();
        try
        {
            v.keys = KeyFile.Load(folder); v.CountTry(); var slot = v.keys.RecoverySlot; if (slot == null) throw new TamperedException();
            v.Unlock(slot, Crypto.CleanRecoveryKey(recoveryKey), "recovery key");
            var who = v.keys.Find(name); var person = who == null ? null : v.keys.People.FirstOrDefault(p => p.Id.SequenceEqual(who.Id));
            if (person == null || !person.Admin) throw new ArgumentException("The recovery key is right, but that is not an administrator of this vault. Administrators: " + string.Join(", ", v.keys.People.Where(p => p.Admin).Select(p => p.Name).ToArray()) + ".");
            v.Me = person; v.Start(null);
            v.Audit("Recovery key used to give " + person.Name + " a new password");
            string made = null; v.Change(() => { v.Me.MustChange = false; v.keys.SetSecret(v.Me, newPassword); made = v.keys.NewRecovery(); }); newRecovery = made;
            v.Audit("New password and recovery key made");
            return v;
        }
        catch { v.Dispose(); throw; }
    }

    // A vault made by version 1.0 had one password for everybody. Whoever unlocks it becomes its first administrator.
    public static Vault Upgrade(string folder, string name, string password, out string newRecovery) { return UpgradeWith(folder, password, false, name, password, out newRecovery); }

    static Vault UpgradeWith(string folder, string secret, bool recovery, string name, string password, out string newRecovery)
    {
        string problem = NameProblem(name); if (problem != "") throw new ArgumentException(problem);
        var v = new Vault(folder);
        v.Hold();
        try
        {
            v.CountTry(); v.SetMaster(KeyFile.UnlockOld(folder, secret, recovery)); newRecovery = v.FirstPerson(name, password);
            v.oldFormat = true; v.Start(null); v.oldFormat = false;
            v.Audit("Vault upgraded from version 1.0" + (recovery ? " with the recovery key" : ""));
            v.Change(() => { });
            return v;
        }
        catch { v.Dispose(); throw; }
    }
    bool oldFormat;

    void Unlock(KeySlot slot, string secret, string how)
    {
        try { SetMaster(keys.Unlock(slot, secret)); } catch (TamperedException) { Failed(slot.Recovery ? "" : slot.Name, how); throw; }
        Me = keys.People.First(p => p.Id.SequenceEqual(slot.Id));
    }

    // Counted before the password is checked, so closing the app half way doesn't give a free try. A good sign-in starts from zero again.
    // Someone who can change the vault folder can remove this file, so it slows down guessing in the app, not guessing on a stolen copy.
    void CountTry()
    {
        string path = PathOf("tries.dat"); int tries = 0; var last = DateTime.MinValue; var now = DateTime.UtcNow;
        if (File.Exists(path)) { var b = File.ReadAllBytes(path); if (b.Length == 12) { tries = Math.Max(0, BitConverter.ToInt32(b, 0)); last = new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Ticks, BitConverter.ToInt64(b, 4))), DateTimeKind.Utc); } }
        double wait = tries < FreeTries ? 0 : Math.Min(LongestWait, 5 * Math.Pow(2, Math.Min(20, tries - FreeTries))), left = Math.Min(wait, wait - (now - last).TotalSeconds);   // never longer than the wait itself, if the clock was changed
        if (left > 0) throw new WaitException((int)Math.Ceiling(left));
        WriteSafely(path, KeyFile.Join(BitConverter.GetBytes(tries == int.MaxValue ? tries : tries + 1), BitConverter.GetBytes(now.Ticks)), false);
    }

    // Everything that happens after the master key is known
    void Start(Action<int, int> progress)
    {
        SafeKey old = keys.OldMaster;
        Load(old); LoadAudit(old);
        if (old != null) FinishRekey(old);   // a change of password or people was interrupted
        FinishDeletes();
        FindUnlisted();
        if (File.Exists(PathOf("incomplete.txt"))) { MendAll(); File.Delete(PathOf("incomplete.txt")); Audit("WARNING: this copy came from a backup that was interrupted"); Warning = (Warning + " This copy came from a backup that was interrupted, so the newest files may be missing.").Trim(); }
        if (File.Exists(PathOf("restored.txt"))) { Restored = true; MendAll(); File.Delete(PathOf("restored.txt")); Audit("Vault restored from a backup"); }
        TakeFailed();
        if (File.Exists(PathOf("tries.dat"))) File.Delete(PathOf("tries.dat"));
    }

    // Stops two copies of the app from changing the vault at once
    void Hold()
    {
        try { hold = new FileStream(PathOf("vault.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException) { throw new IOException("This vault is already open in another window."); }
    }

    void SetMaster(SafeKey key)
    {
        foreach (var k in new[] { master, indexKey, fileKey, auditKey }) if (k != null && k != key) k.Dispose();
        master = key;
        indexKey = Crypto.SubKey(key, "index"); fileKey = Crypto.SubKey(key, "files"); auditKey = Crypto.SubKey(key, "audit");
    }

    // ---- People ----

    public List<Person> People { get { lock (gate) return keys == null ? new List<Person>() : keys.People.Where(p => !p.Recovery).OrderBy(p => p.Name).ToList(); } }
    public bool IsAdmin { get { return Me != null && Me.Admin && !Me.MustChange; } }
    void AdminOnly() { if (!IsAdmin) throw new UnauthorizedAccessException("Only an administrator of this vault can do that."); }
    Person Find(string key) { var p = keys.People.FirstOrDefault(x => !x.Recovery && x.Key == key); if (p == null) throw new ArgumentException("That person is no longer in the list."); return p; }
    static void Good(string password, string name) { string problem = Passwords.Problem(password, name); if (problem != "") throw new ArgumentException(problem); }

    public bool CheckPassword(string password) { var s = keys.Find(Me.Name); return s != null && keys.Fits(s, password); }

    public void ChangePassword(string password)
    {
        Good(password, Me.Name); if (CheckPassword(password)) throw new ArgumentException("That is the password you have now. Choose a different one.");
        Change(() => { Me.MustChange = false; keys.SetSecret(Me, password); }); Audit("Own password changed");
    }

    public string ReplaceRecoveryKey()
    {
        AdminOnly(); string key = null; Change(() => key = keys.NewRecovery()); Audit("Recovery key replaced"); return key;
    }

    // The password an administrator sets is temporary: the person has to choose their own at the first sign-in
    public void AddPerson(string name, string password, bool admin)
    {
        AdminOnly(); name = KeyFile.Clean(name); string problem = NameProblem(name); if (problem != "") throw new ArgumentException(problem); Good(password, name);
        if (keys.Find(name) != null) throw new ArgumentException("There is already someone with that name.");
        var p = new Person { Name = name, Admin = admin, MustChange = true, Added = Now() }; var before = keys.Snapshot();
        try { keys.SetSecret(p, password); keys.Save(Folder, master); } catch { keys.Restore(before); throw; }
        Audit("Added " + name + " as " + (admin ? "an administrator" : "a standard user"));
    }

    public void ResetPerson(string key, string password)
    {
        AdminOnly(); var p = Find(key); Good(password, p.Name); if (p == Me) throw new ArgumentException("Use Change my password for yourself.");
        Change(() => { p.MustChange = true; keys.SetSecret(p, password); }); Audit("Gave " + p.Name + " a new temporary password");
    }

    public void RemovePerson(string key)
    {
        AdminOnly(); var p = Find(key); if (p == Me) throw new ArgumentException("You can't remove yourself. Another administrator has to do it.");
        Change(() => keys.Drop(p)); Audit("Removed " + p.Name);
    }

    public void SetAdmin(string key, bool admin)
    {
        AdminOnly(); var p = Find(key); if (p == Me) throw new ArgumentException("You can't change your own role. Another administrator has to do it.");
        Change(() => p.Admin = admin); Audit("Made " + p.Name + (admin ? " an administrator" : " a standard user"));
    }

    // ---- Changing the master key ----

    // Gives the vault a new master key. After this, no older copy of vault.key opens it, whatever password goes with that copy.
    // Writing vault.key is the one step that counts: before it the old keys work, after it the new ones do, and
    // the rest is finished at the next sign-in if it is interrupted.
    void Rekey()
    {
        lock (gate)
        {
            FillKeys(null);
            var old = master.Copy(); var fresh = SafeKey.Random();
            keys.OldMaster = old; Step("before the key file");
            try { keys.Save(Folder, fresh); } catch { keys.OldMaster = null; fresh.Dispose(); throw; }
            SetMaster(fresh);
            try { FinishRekey(old); }
            catch (Exception e) { Dispose(); if (!(e is IOException || e is UnauthorizedAccessException)) throw; throw new IOException("The change was saved, but the vault could not be brought fully up to date: " + e.Message + " Sign in again to finish it."); }
        }
    }

    // Makes a change to the people and replaces the master key. If it can't be saved, everything stays as it was.
    void Change(Action edit)
    {
        LogWhole(); var before = keys.Snapshot(); var id = Me.Id;
        try { edit(); Rekey(); }
        catch { if (master != null) { keys.Restore(before); Me = keys.People.First(p => p.Id.SequenceEqual(id)); } throw; }
    }
    public bool Closed { get { return master == null; } }

    void FillKeys(SafeKey old)
    {
        foreach (var i in Items) if (i.Key == null) try { i.Key = HeaderKey(FileOf(i), i.Id, fileKey) ?? (old == null ? null : HeaderKey(FileOf(i), i.Id, old)); } catch (IOException) { }
    }

    SafeKey oldFileKey;   // until every stored file has been brought up to date

    void FinishRekey(SafeKey old)
    {
        oldFileKey = Crypto.SubKey(old, "files"); Step("after the key file"); FillKeys(oldFileKey);
        RewriteLog(); Step("before the index");
        Save(); Step("between the index copies"); Save();   // twice, so the previous copy is sealed with the new key too
        int left = 0;
        foreach (var path in Directory.GetFiles(PathOf("files"), "*.bin"))
        {
            try
            {
                string id = Path.GetFileNameWithoutExtension(path); SafeKey key = HeaderKey(path, id, fileKey); if (key != null) { key.Dispose(); continue; }
                key = HeaderKey(path, id, oldFileKey); if (key == null) { var item = Items.FirstOrDefault(i => i.Id == id); if (item == null || item.Key == null || new FileInfo(path).Length < HeadSize) continue; key = item.Key.Copy(); }
                using (key) WriteHeader(path, id, key);
            }
            catch (IOException) { left++; }
            catch (UnauthorizedAccessException) { left++; }
            Step("a stored file");
        }
        if (left > 0) { Warning = (Warning + " " + left + " stored file(s) were in use and still have to be brought up to date. That will be tried again at the next sign-in.").Trim(); return; }
        Step("before the end"); keys.OldMaster = null; keys.Save(Folder, master); var done = oldFileKey; oldFileKey = null; done.Dispose(); old.Dispose();
    }

    const int HeadSize = 4 + Crypto.NonceSize + Crypto.KeySize + Crypto.TagSize;

    // The file's own key, or null when this key doesn't open it
    static SafeKey HeaderKey(string path, string id, SafeKey with)
    {
        var head = new byte[HeadSize];
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) if (Fill(f, head) != head.Length || !head.Take(4).SequenceEqual(FileMagic)) return null;
        try { return Crypto.OpenKey(with, head, 4, Encoding.ASCII.GetBytes(id)); } catch (TamperedException) { return null; }
    }

    void WriteHeader(string path, string id, SafeKey key)
    {
        var head = KeyFile.Join(FileMagic, Crypto.SealKey(fileKey, key, Encoding.ASCII.GetBytes(id)));
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read)) { f.Write(head, 0, head.Length); f.Flush(true); }
    }

    // The start of a file can be behind the rest of the vault after an interrupted backup. It is written again, but only if the contents are proven good.
    bool Mend(Item item)
    {
        if (item.Key == null || !File.Exists(FileOf(item)) || new FileInfo(FileOf(item)).Length < HeadSize) return false;
        var now = HeaderKey(FileOf(item), item.Id, fileKey); if (now != null) { now.Dispose(); return false; }
        if (!Matches(item, FileOf(item), true)) return false;
        WriteHeader(FileOf(item), item.Id, item.Key); return true;
    }
    void MendAll() { foreach (var i in Items.ToArray()) try { Mend(i); } catch (IOException) { } }

    // Decrypts a stored file, here or in a backup, and compares it with the fingerprint taken at import
    bool Matches(Item item, string path, bool skipHeader)
    {
        try
        {
            using (var sha = Crypto.Sha256())
            using (var s = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) { Read(item, s, path, skipHeader); s.FlushFinalBlock(); return Crypto.Hex(sha.Hash) == item.Hash; }
        }
        catch (TamperedException) { return false; }
        catch (FileNotFoundException) { return false; }
    }

    // Write to a new file, force it to disk, then swap it in, so a power cut can't leave half a file
    public static void WriteSafely(string path, byte[] data, bool keepOld)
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
            using (var stream = new WipedStream())
            {
                using (var w = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    w.Write(2); w.Write(auditCount); w.Write(lastAudit);
                    w.Write(Items.Count);
                    foreach (var i in Items) i.Write(w);
                    w.Write(Extra.Count);
                    foreach (var p in Extra) { w.Write(p.Key); w.Write(p.Value); }
                }
                WriteSafely(PathOf("index.dat"), Crypto.SealBox(indexKey, stream.GetBuffer(), (int)stream.Length, IndexTag), true);
            }
        }
    }

    int expectedAudit;
    byte[] expectedTag;

    void Load(SafeKey old)
    {
        SafeKey oldIndex = old == null ? null : Crypto.SubKey(old, "index");
        try { LoadIndex(PathOf("index.dat"), oldIndex); }
        catch (Exception e)
        {
            if (!(e is TamperedException || e is IOException)) throw;
            try
            {
                LoadIndex(PathOf("index.dat.bak"), oldIndex);
                Warning = "The main index was damaged, so the previous copy was used. Your last change to notes or measurements may be missing.";
            }
            catch (Exception e2)
            {
                if (!(e2 is TamperedException || e2 is IOException)) throw;
                // An out-of-date vault.key must never lead to the list being rebuilt and saved over the real one
                if (!Fits(old)) throw new TamperedException("This vault.key is from an older copy of the vault, so it can't open it. Put the current vault.key back, or restore a backup.");
                Items.Clear(); Extra.Clear(); expectedAudit = 0; expectedTag = new byte[16];
                Warning = "Both copies of the index were damaged, so the list was rebuilt from the stored files. Notes and measurements are missing. If you have a backup, use it.";
            }
        }
    }

    // Do these keys belong to what is in the folder?
    bool Fits(SafeKey old)
    {
        var tries = new List<SafeKey> { fileKey }; if (old != null) tries.Add(Crypto.SubKey(old, "files"));
        foreach (var path in Directory.GetFiles(PathOf("files"), "*.bin")) foreach (var k in tries) { var key = HeaderKey(path, Path.GetFileNameWithoutExtension(path), k); if (key != null) { key.Dispose(); return true; } }
        return ReadLog(auditKey).Lines.Count > 0 || (old != null && ReadLog(Crypto.SubKey(old, "audit")).Lines.Count > 0);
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
            var own = HeaderKey(path, id, fileKey); var item = new Item { Id = id, Key = own, Size = inside - chunks * Crypto.TagSize, Added = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"), StudyUid = "documents", StudyText = "Documents", Modality = "DOC", Name = "Recovered file " + id.Substring(0, 8) };
            try
            {
                using (var sha = Crypto.Sha256())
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

    void LoadIndex(string path, SafeKey oldKey)
    {
        var data = File.ReadAllBytes(path);
        try { Crypto.OpenBox(indexKey, data, IndexTag, ReadIndex); } catch (TamperedException) { if (oldKey == null) throw; Crypto.OpenBox(oldKey, data, IndexTag, ReadIndex); }
    }

    int ReadIndex(byte[] plain)
    {
        Items.Clear(); Extra.Clear();
        using (var r = new BinaryReader(new MemoryStream(plain), Encoding.UTF8))
        {
            int version = r.ReadInt32(); if (version < 1 || version > 2) throw new IOException("This vault was made by a newer version of the app.");
            expectedAudit = r.ReadInt32(); expectedTag = r.ReadBytes(16);
            for (int n = r.ReadInt32(); n > 0; n--) Items.Add(Item.Read(r, version));
            for (int n = r.ReadInt32(); n > 0; n--) { string key = r.ReadString(); Extra[key] = r.ReadString(); }
        }
        return Items.Count;
    }

    public string Get(string key) { string v; lock (gate) return Extra.TryGetValue(key, out v) ? v : ""; }

    public void Set(string key, string value)
    {
        lock (gate) { if (string.IsNullOrEmpty(value)) Extra.Remove(key); else Extra[key] = value; }
        Save();
    }

    // ---- Activity log ----

    static byte[] AuditLink(int number, byte[] previous) { return BitConverter.GetBytes(number).Concat(previous).ToArray(); }
    static readonly byte[] HeadTag = Encoding.ASCII.GetBytes("log position");

    // Adds a line to the activity log. Returns false when the vault is locked: then nothing was logged, so the caller must not go on.
    public bool Audit(string text, Item about = null)
    {
        lock (gate)
        {
            if (master == null) return false;
            var e = new LogEntry { Time = Now(), Person = Me == null ? "" : Me.Name, Action = text, Patient = about == null ? "" : about.PatientId, Study = about == null || about.StudyUid == "documents" ? "" : (about.StudyDate + " " + about.StudyText).Trim(), Windows = Environment.UserName + " on " + Environment.MachineName };
            Append(e.ToString()); Outside.Write(Crypto.Hex(keys.VaultId), auditCount); return true;
        }
    }

    void Append(string line)
    {
        var box = Crypto.SealBox(auditKey, Encoding.UTF8.GetBytes(line), AuditLink(auditCount, lastAudit));
        using (var f = new FileStream(PathOf("audit.dat"), FileMode.OpenOrCreate, FileAccess.Write))
        {
            long before = f.Seek(0, SeekOrigin.End);
            try { f.Write(BitConverter.GetBytes(box.Length), 0, 4); f.Write(box, 0, box.Length); f.Flush(true); } catch (IOException) { try { f.SetLength(before); } catch (IOException) { } throw; }
        }
        lastAudit = box.Skip(box.Length - 16).ToArray(); auditCount++; SaveHead();
    }

    void SaveHead() { WriteSafely(PathOf("audit.head"), Crypto.SealBox(auditKey, KeyFile.Join(BitConverter.GetBytes(auditCount), lastAudit, BitConverter.GetBytes(seenOutside)), HeadTag), false); }

    public List<string> AuditEntries() { lock (gate) { AdminOnly(); return ReadLog(auditKey).Lines; } }

    class LogRead { public List<string> Lines = new List<string>(); public List<byte[]> Tags = new List<byte[]> { new byte[16] }; public long GoodBytes; public bool Clean = true; }

    LogRead ReadLog(SafeKey key)
    {
        var r = new LogRead(); if (!File.Exists(PathOf("audit.dat"))) return r;
        var data = File.ReadAllBytes(PathOf("audit.dat")); int at = 0;
        try
        {
            while (at < data.Length)
            {
                int size = at + 4 <= data.Length ? BitConverter.ToInt32(data, at) : -1;
                if (size < 28 || size > data.Length - at - 4) throw new TamperedException();
                var box = new byte[size];
                Buffer.BlockCopy(data, at + 4, box, 0, size);
                r.Lines.Add(Encoding.UTF8.GetString(Crypto.OpenBox(key, box, AuditLink(r.Lines.Count, r.Tags[r.Tags.Count - 1]))));
                r.Tags.Add(box.Skip(size - 16).ToArray()); at += 4 + size; r.GoodBytes = at;
            }
        }
        catch (TamperedException) { r.Clean = false; }
        return r;
    }

    // Called before the keys change, so a log that was altered while the vault was open is not sealed again as if it were good
    void LogWhole()
    {
        lock (gate) { var r = ReadLog(auditKey); if (!r.Clean || r.Lines.Count != auditCount || !r.Tags[auditCount].SequenceEqual(lastAudit)) throw new IOException("The activity log was changed outside the app. Lock the vault and sign in again first."); }
    }

    void RewriteLog()
    {
        var now = ReadLog(auditKey); List<string> lines = now.Lines;
        if (lines.Count == 0 && keys.OldMaster != null) { using (var k = Crypto.SubKey(keys.OldMaster, "audit")) lines = ReadLog(k).Lines; }
        using (var m = new MemoryStream())
        {
            var last = new byte[16]; int n = 0;
            foreach (var line in lines) { var box = Crypto.SealBox(auditKey, Encoding.UTF8.GetBytes(line), AuditLink(n++, last)); m.Write(BitConverter.GetBytes(box.Length), 0, 4); m.Write(box, 0, box.Length); last = box.Skip(box.Length - 16).ToArray(); }
            WriteSafely(PathOf("audit.dat"), m.ToArray(), false); lastAudit = last; auditCount = n;
        }
        Step("before the log position"); SaveHead();
    }

    void LoadAudit(SafeKey old)
    {
        var r = ReadLog(auditKey); SafeKey oldKey = old == null ? null : Crypto.SubKey(old, "audit"); bool changing = old != null;
        if (changing && r.Lines.Count == 0) r = ReadLog(oldKey);
        int count = r.Lines.Count, headCount = -1; byte[] headTag = null;
        try
        {
            var data = File.ReadAllBytes(PathOf("audit.head")); byte[] head;
            try { head = Crypto.OpenBox(auditKey, data, HeadTag); } catch (TamperedException) { if (!changing) throw; head = Crypto.OpenBox(oldKey, data, HeadTag); }
            headCount = BitConverter.ToInt32(head, 0); headTag = head.Skip(4).Take(16).ToArray(); seenOutside = BitConverter.ToInt32(head, 20);
        }
        catch (TamperedException) { } catch (IOException) { }
        // While keys are being changed the log is sealed again, so only the number of entries can be compared
        Func<int, byte[], bool> has = (n, tag) => n <= count && (changing || r.Tags[n].SequenceEqual(tag));
        bool whole = r.Clean && has(expectedAudit, expectedTag) && (headCount >= 0 ? has(headCount, headTag) : oldFormat);
        int outside = oldFormat ? 0 : Outside.Highest(Crypto.Hex(keys.VaultId)), known = Math.Max(count, seenOutside); bool rolledBack = whole && outside > known;
        lastAudit = r.Tags[count]; auditCount = count; seenOutside = Math.Max(seenOutside, outside);
        if (whole && !rolledBack) return;
        string what;
        if (!whole)
        {
            // Keep the damaged log as evidence, and go on with the entries that can still be trusted
            int missing = Math.Max(Math.Max(headCount, expectedAudit), 0) - count;
            if (File.Exists(PathOf("audit.dat"))) { File.Copy(PathOf("audit.dat"), PathOf("audit-damaged-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".dat")); using (var f = new FileStream(PathOf("audit.dat"), FileMode.Open, FileAccess.Write)) f.SetLength(r.GoodBytes); }
            what = "The activity log was cut short or changed outside the app." + (missing > 0 ? " " + missing + " entries are missing." : "");
        }
        else what = "Windows' own event log shows " + (outside - count) + " later activity log entries that are not in this vault. This is expected if you opened or restored a backup. Otherwise someone put an older copy of the files back.";
        if (changing) { pendingNote = "WARNING: " + what; } else { Audit("WARNING: " + what); Save(); }
        Warning = (Warning + " " + what).Trim();
    }
    string pendingNote;

    // ---- Failed sign-ins ----

    const int MostFailed = 1 << 16;
    byte[] FailedTag { get { return KeyFile.Join(Encoding.ASCII.GetBytes("failed"), keys.VaultId); } }

    // Nobody is signed in yet, so this is sealed to the log's public key: it can be added to now, and read only after the next sign-in.
    // A name that isn't in the vault is not recorded, because people sometimes type their password there.
    void Failed(string name, string how)
    {
        try
        {
            string path = PathOf("failed.dat"); if (File.Exists(path) && new FileInfo(path).Length > MostFailed) return;
            var box = Crypto.SealTo(keys.LogPublic, null, Encoding.UTF8.GetBytes(Now() + "\t" + name + "\t" + how + "\t" + Environment.UserName + " on " + Environment.MachineName), FailedTag);
            using (var f = new FileStream(path, FileMode.Append, FileAccess.Write)) { f.Write(BitConverter.GetBytes(box.Length), 0, 4); f.Write(box, 0, box.Length); f.Flush(true); }
        }
        catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is CryptographicException)) throw; }   // the wrong password is refused either way
    }

    void TakeFailed()
    {
        if (pendingNote != null) { Audit(pendingNote); pendingNote = null; }
        string path = PathOf("failed.dat"); int found = 0; bool odd = keys.LogSwapped;
        if (File.Exists(path))
        {
            var data = File.ReadAllBytes(path); int at = 0; if (data.Length > MostFailed) odd = true;
            lock (gate)
                while (at < data.Length)
                {
                    int size = at + 4 <= data.Length ? BitConverter.ToInt32(data, at) : -1; if (size < 1 || size > data.Length - at - 4) { odd = true; break; }
                    try { var p = Crypto.OpenWith(keys.LogPrivate, null, KeyFile.Part(data, at + 4, size), FailedTag, b => Encoding.UTF8.GetString(b)).Split('\t'); Append(new LogEntry { Time = p[0], Person = p[1], Action = "FAILED sign-in: wrong " + p[2], Windows = p[3] }.ToString()); found++; }
                    catch (TamperedException) { odd = true; }
                    at += 4 + size;
                }
        }
        if (odd) { Audit("WARNING: the record of failed sign-ins was full or changed outside the app"); Warning = (Warning + " The record of failed sign-ins was full or changed outside the app.").Trim(); }
        if (keys.LogSwapped) { keys.Save(Folder, master); keys.LogSwapped = false; }
        FailedBefore = found; if (found == 0 && !odd) return;
        Outside.Write(Crypto.Hex(keys.VaultId), auditCount); if (File.Exists(path)) File.Delete(path);
    }
    public int FailedBefore;   // wrong passwords since the last sign-in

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
        var key = SafeKey.Random(); item.Key = key;
        byte[] buffer = new byte[Chunk], next = new byte[Chunk], sealedChunk = new byte[Chunk + Crypto.TagSize];
        try
        {
            using (var sha = Crypto.Sha256())
            using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(FileMagic, 0, 4);
                var wrapped = Crypto.SealKey(fileKey, key, Encoding.ASCII.GetBytes(item.Id));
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
        finally { Crypto.Wipe(buffer); Crypto.Wipe(next); }
        lock (gate) Items.Add(item);
    }

    static int Fill(Stream s, byte[] buffer)
    {
        int have = 0, n;
        while (have < buffer.Length && (n = s.Read(buffer, have, buffer.Length - have)) > 0) have += n;
        return have;
    }

    // Decrypts into the given stream. Every chunk is checked before any of it is used.
    public void Read(Item item, Stream target) { Read(item, target, FileOf(item), false); }

    void Read(Item item, Stream target, string path, bool skipHeader)
    {
        SafeKey wrapKey = fileKey, key = null, own = null;
        if (wrapKey == null) throw new ObjectDisposedException("Vault");
        byte[] sealedChunk = new byte[Chunk + Crypto.TagSize], plain = new byte[Chunk];
        try
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            {
                var head = new byte[4 + Crypto.NonceSize + Crypto.KeySize + Crypto.TagSize];
                if (Fill(f, head) != head.Length || !head.Take(4).SequenceEqual(FileMagic)) throw new TamperedException();
                if (skipHeader) key = item.Key;
                else
                {
                    try { own = Crypto.OpenKey(wrapKey, head, 4, Encoding.ASCII.GetBytes(item.Id)); }
                    catch (TamperedException) { var older = oldFileKey; if (older == null) throw; own = Crypto.OpenKey(older, head, 4, Encoding.ASCII.GetBytes(item.Id)); }
                    key = own; if (item.Key != null && !key.Same(item.Key)) throw new TamperedException();
                }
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
        finally { if (own != null) own.Dispose(); Crypto.Wipe(plain); }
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

    // Overwrites the start of the file, which holds its own key, before removing it. An SSD may keep the old data, but only in encrypted form.
    public void Delete(IEnumerable<Item> items)
    {
        AdminOnly();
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
            if (!File.Exists(FileOf(all[n]))) problems.Add(all[n].Name + ": missing");
            else if (!Matches(all[n], FileOf(all[n]), false) && !Mend(all[n])) problems.Add(all[n].Name + ": changed or damaged");
        }
        return problems;
    }

    // Copies the vault as it is, still encrypted, and compares every file in the backup with the vault, not only the new ones.
    // Returns how many files were copied. A file that is damaged in the vault never replaces a good copy: it is listed in BackupProblems.
    public List<string> BackupProblems = new List<string>();
    public int Backup(string target, Action<int, int> progress)
    {
        string full = Path.GetFullPath(target).TrimEnd('\\') + "\\", mine = Path.GetFullPath(Folder).TrimEnd('\\') + "\\"; BackupProblems = new List<string>();
        if (full.StartsWith(mine, StringComparison.OrdinalIgnoreCase) || mine.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose a folder outside the vault, ideally on another drive.");
        if (Exists(target) || Directory.Exists(Path.Combine(target, "files")))
        {
            if (!Shares(target)) throw new IOException("That folder holds a different vault. Choose another folder.");
        }
        else if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()) throw new IOException("Choose an empty or new folder, or an earlier backup of this vault.");
        Directory.CreateDirectory(Path.Combine(target, "files"));
        Audit("Backup started to " + full);
        Save();
        string marker = Path.Combine(target, "incomplete.txt"); File.WriteAllText(marker, "This backup was started but not finished. Run it again.");
        Item[] all;
        lock (gate) all = Items.ToArray();
        int copied = 0;
        for (int n = 0; n < all.Length; n++)
        {
            if (progress != null) progress(n, all.Length);
            string from = FileOf(all[n]), to = Path.Combine(target, "files", all[n].Id + ".bin");
            if (File.Exists(from) && File.Exists(to) && new FileInfo(to).Length == new FileInfo(from).Length && SameFile(from, to)) continue;
            if (!Matches(all[n], from, false)) { BackupProblems.Add(all[n].Name + (File.Exists(to) && all[n].Key != null && Matches(all[n], to, true) ? ": damaged or missing in the vault. The backup still has a good copy" : ": damaged or missing in the vault, and there is no good copy in this backup")); continue; }
            File.Copy(from, to + ".part", true);
            if (!SameFile(from, to + ".part")) throw new IOException("A copied file did not match. Check the backup drive.");
            if (File.Exists(to)) File.Delete(to);
            File.Move(to + ".part", to);
            copied++; Step("a backed up file");
        }
        // The key file goes last. Until then the old one still opens the backup, with the copy of the index that goes with it.
        var set = new Dictionary<string, byte[]>(); lock (gate) foreach (var name in new[] { "audit.dat", "audit.head", "index.dat", "vault.key" }) set[name] = File.ReadAllBytes(PathOf(name));
        foreach (var f in set) { string path = Path.Combine(target, f.Key); WriteSafely(path, f.Value, f.Key == "index.dat" && !File.Exists(path + ".bak")); if (!File.ReadAllBytes(path).SequenceEqual(f.Value)) throw new IOException("A copied file did not match. Check the backup drive."); Step("backup " + f.Key); }
        string previous = Path.Combine(target, "index.dat.bak"); if (File.Exists(previous)) File.Delete(previous);
        // What was deleted from the vault must not live on in its backup, or come back when the backup is used
        var kept = new HashSet<string>(all.Select(i => i.Id + ".bin"), StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(Path.Combine(target, "files"), "*.bin")) if (!kept.Contains(Path.GetFileName(f))) File.Delete(f);
        foreach (var f in Directory.GetFiles(Path.Combine(target, "files"), "*.part")) File.Delete(f);
        File.Delete(marker);
        Audit("Backup finished: " + copied + " file(s) copied, all " + all.Length + " compared, " + BackupProblems.Count + " problem(s), in " + full);
        if (BackupProblems.Count == 0) Set("backup:last", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm")); else Save();
        return copied;
    }

    // Days since the last complete backup, or -1 when there has been none
    public int BackupAge() { DateTime t; return DateTime.TryParseExact(Get("backup:last"), "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out t) ? Math.Max(0, (int)(DateTime.UtcNow - t).TotalDays) : -1; }

    // Copies a backup into a new folder. The backup itself is never changed or opened in place.
    public static void Restore(string from, string to, Action<int, int> progress)
    {
        if (!Exists(from)) throw new IOException("There is no DICOM Vault backup in that folder.");
        string a = Path.GetFullPath(from).TrimEnd('\\') + "\\", b = Path.GetFullPath(to).TrimEnd('\\') + "\\"; if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose a folder outside the backup.");
        if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any()) throw new IOException("Choose an empty or new folder to restore into.");
        Directory.CreateDirectory(to); Restrict(to); Directory.CreateDirectory(Path.Combine(to, "files"));
        var files = Directory.GetFiles(Path.Combine(from, "files"), "*.bin").Select(f => "files\\" + Path.GetFileName(f)).Concat(new[] { "audit.dat", "audit.head", "index.dat", "index.dat.bak", "failed.dat", "incomplete.txt" }.Where(n => File.Exists(Path.Combine(from, n)))).ToList(); files.Add("vault.key");   // last, so a stopped restore is not mistaken for a vault
        for (int n = 0; n < files.Count; n++)
        {
            if (progress != null) progress(n, files.Count);
            if (files[n] == "vault.key") File.WriteAllText(Path.Combine(to, "restored.txt"), "Restored from a backup");
            string x = Path.Combine(from, files[n]), y = Path.Combine(to, files[n]); File.Copy(x, y); File.SetAttributes(y, FileAttributes.Normal); if (!SameFile(x, y)) throw new IOException("A copied file did not match. Check the backup drive.");
        }
    }

    // The same vault has the same ID. Older backups have no ID, but their file names are random, so one match is proof.
    bool Shares(string target)
    {
        try { if (Exists(target) && !KeyFile.IsOld(target) && KeyFile.Load(target).VaultId.SequenceEqual(keys.VaultId)) return true; } catch (TamperedException) { } catch (IOException) { }
        var mine = new HashSet<string>(Items.Select(i => i.Id + ".bin"), StringComparer.OrdinalIgnoreCase);
        if (!Exists(target) && Directory.EnumerateFileSystemEntries(target).All(f => Path.GetFileName(f) == "incomplete.txt" || Path.GetFileName(f) == "files") && !Directory.EnumerateFileSystemEntries(Path.Combine(target, "files")).Any()) return true;   // a first backup that was stopped at once
        return Directory.Exists(Path.Combine(target, "files")) && Directory.GetFiles(Path.Combine(target, "files"), "*.bin").Any(f => mine.Contains(Path.GetFileName(f)));
    }

    static bool SameFile(string a, string b)
    {
        using (var sha = Crypto.Sha256())
        using (var x = File.OpenRead(a))
        using (var y = File.OpenRead(b)) return sha.ComputeHash(x).SequenceEqual(sha.ComputeHash(y));
    }

    public void Dispose()
    {
        lock (gate)
        {
            var all = new List<SafeKey> { master, indexKey, fileKey, auditKey, oldFileKey }; all.AddRange(Items.Select(i => i.Key));
            master = indexKey = fileKey = auditKey = oldFileKey = null; Me = null;
            if (keys != null) { all.AddRange(keys.People.Select(p => p.Shared)); all.Add(keys.LogPrivate); all.Add(keys.OldMaster); }
            foreach (var k in all) if (k != null) k.Dispose();
            Items.Clear(); Extra.Clear();
        }
        if (hold != null) { hold.Dispose(); hold = null; }
    }
}

// Notes the length of the activity log in Windows' own event log, which standard Windows accounts can add to but not clear.
// Putting an older copy of the vault's files back then no longer goes unnoticed. It holds the vault's random ID and a number, nothing else.
static class Outside
{
    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr RegisterEventSource(string server, string source);
    [System.Runtime.InteropServices.DllImport("advapi32.dll")] static extern bool DeregisterEventSource(IntPtr log);
    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool ReportEvent(IntPtr log, short type, short category, int id, IntPtr user, short texts, int size, string[] text, IntPtr data);
    public static bool On = true;
    public static string Source = "DICOM Vault";

    public static void Write(string vault, int count)
    {
        if (!On) return; var log = RegisterEventSource(null, Source); if (log == IntPtr.Zero) return;
        try { ReportEvent(log, 4, 0, 1, IntPtr.Zero, 2, 0, new[] { vault, count.ToString() }, IntPtr.Zero); } finally { DeregisterEventSource(log); }
    }

    public static int Highest(string vault)
    {
        int most = 0; if (!On) return 0;
        try
        {
            var query = new System.Diagnostics.Eventing.Reader.EventLogQuery("Application", System.Diagnostics.Eventing.Reader.PathType.LogName, "*[System[Provider[@Name='" + Source + "'] and (EventID=1)]]") { ReverseDirection = true };
            using (var reader = new System.Diagnostics.Eventing.Reader.EventLogReader(query))
                for (int n = 0; n < 3000; n++)
                    using (var e = reader.ReadEvent())
                    {
                        if (e == null) break; int count;
                        if (e.Properties.Count == 2 && (e.Properties[0].Value as string) == vault && int.TryParse(e.Properties[1].Value as string, out count)) most = Math.Max(most, count);
                    }
        }
        catch (Exception e) { if (!(e is System.Diagnostics.Eventing.Reader.EventLogException || e is UnauthorizedAccessException)) throw; }   // the check is extra: without it the vault still opens
        return most;
    }
}

// Too many wrong sign-ins in a row
class WaitException : Exception
{
    public WaitException(int seconds) : base("Too many wrong tries. Wait " + (seconds < 120 ? seconds + " seconds." : (seconds + 59) / 60 + " minutes.")) { }
}
