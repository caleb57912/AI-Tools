using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Someone who can sign in. The recovery key is kept the same way, as a "person" without a name.
class Person
{
    public byte[] Id = Crypto.Random(16), Shared, Public; public string Name = "", Added = ""; public bool Admin, MustChange, Recovery;
    public string Key { get { return Crypto.Hex(Id); } }
}

// What vault.key holds for one person
class KeySlot
{
    public byte[] Id, Salt, Secret, Master; public bool Recovery; public string Name = ""; public int Iterations;
}

// The vault.key file, version 2.
//   Each person has their own key pair. Their password unlocks the private half; the vault's master key is sealed to the public half.
//   So the master key can be replaced for everyone without knowing anyone else's password, and an old copy of this file is then useless.
//   The list of people, with their roles, is sealed with the master key, so it can't be edited from outside the app.
class KeyFile
{
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("DCMVAULT2"), OldMagic = Encoding.ASCII.GetBytes("DCMVAULT1");
    public byte[] VaultId = Crypto.Random(16), LogPublic, LogPrivate, People_;
    public byte[] OldMaster;   // only while a change of master key is being finished
    public List<KeySlot> Slots = new List<KeySlot>(); public List<Person> People = new List<Person>();

    static string PathIn(string folder) { return Path.Combine(folder, "vault.key"); }
    static TamperedException Damaged() { return new TamperedException("vault.key is damaged. Restore the vault from a backup."); }
    public static bool IsOld(string folder) { try { using (var f = new FileStream(PathIn(folder), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var b = new byte[OldMagic.Length]; return f.Read(b, 0, b.Length) == b.Length && b.SequenceEqual(OldMagic); } } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } }

    public static byte[] Join(params byte[][] parts) { return parts.SelectMany(p => p).ToArray(); }

    byte[] Context(KeySlot s)
    {
        var name = Encoding.UTF8.GetBytes(s.Name);
        return Join(Magic, VaultId, s.Id, new[] { (byte)(s.Recovery ? 1 : 0) }, BitConverter.GetBytes(name.Length), name, BitConverter.GetBytes(s.Iterations), s.Salt);
    }

    static void Put(BinaryWriter w, byte[] b) { w.Write(b.Length); w.Write(b); }
    static byte[] Take(BinaryReader r, int most) { int n = r.ReadInt32(); if (n < 0 || n > most) throw new EndOfStreamException(); var b = r.ReadBytes(n); if (b.Length != n) throw new EndOfStreamException(); return b; }

    public static KeyFile Load(string folder)
    {
        var data = File.ReadAllBytes(PathIn(folder)); var k = new KeyFile();
        if (data.Length < Magic.Length || !data.Take(Magic.Length).SequenceEqual(Magic)) throw Damaged();
        try
        {
            using (var r = new BinaryReader(new MemoryStream(data, Magic.Length, data.Length - Magic.Length), Encoding.UTF8))
            {
                k.VaultId = Take(r, 16); k.LogPublic = Take(r, 1000); k.People_ = Take(r, 10000000); int n = r.ReadInt32(); if (n < 1 || n > 10000 || k.VaultId.Length != 16) throw Damaged();
                for (; n > 0; n--) { var s = new KeySlot { Id = Take(r, 16), Recovery = r.ReadBoolean(), Name = r.ReadString(), Iterations = r.ReadInt32(), Salt = Take(r, 64), Secret = Take(r, 2000), Master = Take(r, 2000) }; if (s.Iterations < 100000 || s.Iterations > 20000000) throw Damaged(); k.Slots.Add(s); }
            }
        }
        catch (EndOfStreamException) { throw Damaged(); }
        catch (FormatException) { throw Damaged(); }
        return k;
    }

    // Seals the people and the master key again, and replaces vault.key in one step
    public void Save(string folder, byte[] master)
    {
        foreach (var s in Slots) { var p = People.First(x => x.Id.SequenceEqual(s.Id)); s.Master = Crypto.SealTo(p.Public, p.Shared, master, Context(s)); }
        byte[] plain; using (var m = new MemoryStream()) { using (var w = new BinaryWriter(m, Encoding.UTF8, true)) { w.Write(1); Put(w, OldMaster ?? new byte[0]); Put(w, LogPrivate); Put(w, LogPublic); w.Write(People.Count); foreach (var p in People) { Put(w, p.Id); w.Write(p.Name); w.Write(p.Added); w.Write(p.Admin); w.Write(p.MustChange); w.Write(p.Recovery); Put(w, p.Shared); Put(w, p.Public); } } plain = m.ToArray(); Crypto.Wipe(m.GetBuffer()); }
        var key = Crypto.SubKey(master, "people"); People_ = Crypto.SealBox(key, plain, Join(Magic, VaultId)); Crypto.Wipe(plain); Crypto.Wipe(key); Write(folder);
    }

    public void Write(string folder)
    {
        using (var m = new MemoryStream())
        {
            using (var w = new BinaryWriter(m, Encoding.UTF8, true)) { w.Write(Magic); Put(w, VaultId); Put(w, LogPublic); Put(w, People_); w.Write(Slots.Count); foreach (var s in Slots) { Put(w, s.Id); w.Write(s.Recovery); w.Write(s.Name); w.Write(s.Iterations); Put(w, s.Salt); Put(w, s.Secret); Put(w, s.Master); } }
            Vault.WriteSafely(PathIn(folder), m.ToArray(), false);
        }
    }

    // Returns the master key, or throws when the password or key is wrong
    public byte[] Unlock(KeySlot s, string secret)
    {
        byte[] master = Secret(s, secret, (shared, own) => Crypto.OpenWith(own, shared, s.Master, Context(s)));
        var key = Crypto.SubKey(master, "people");
        try
        {
            var plain = Crypto.OpenBox(key, People_, Join(Magic, VaultId)); People.Clear();
            using (var r = new BinaryReader(new MemoryStream(plain), Encoding.UTF8))
            {
                if (r.ReadInt32() != 1) throw new IOException("This vault was made by a newer version of the app.");
                OldMaster = Take(r, 32); if (OldMaster.Length == 0) OldMaster = null; LogPrivate = Take(r, 2000); var pub = Take(r, 1000); LogSwapped = !pub.SequenceEqual(LogPublic); LogPublic = pub;
                for (int n = r.ReadInt32(); n > 0; n--) People.Add(new Person { Id = Take(r, 16), Name = r.ReadString(), Added = r.ReadString(), Admin = r.ReadBoolean(), MustChange = r.ReadBoolean(), Recovery = r.ReadBoolean(), Shared = Take(r, 64), Public = Take(r, 1000) });
            }
            Crypto.Wipe(plain);
        }
        finally { Crypto.Wipe(key); }
        if (!People.Any(p => p.Id.SequenceEqual(s.Id))) throw new TamperedException();
        return master;
    }
    public bool LogSwapped;   // someone replaced the key that seals failed sign-ins

    T Secret<T>(KeySlot s, string secret, Func<byte[], byte[], T> use)
    {
        var key = Crypto.Stretch(secret, s.Salt, s.Iterations); byte[] own = null, shared = null, priv = null;
        try { own = Crypto.OpenBox(key, s.Secret, Context(s)); shared = own.Take(32).ToArray(); priv = own.Skip(32).ToArray(); return use(shared, priv); }
        finally { Crypto.Wipe(key); Crypto.Wipe(own); Crypto.Wipe(shared); Crypto.Wipe(priv); }
    }
    public bool Fits(KeySlot s, string secret) { try { return Secret(s, secret, (a, b) => true); } catch (TamperedException) { return false; } }

    public KeySlot Find(string name) { name = Clean(name); return Slots.FirstOrDefault(s => !s.Recovery && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)); }
    public KeySlot RecoverySlot { get { return Slots.FirstOrDefault(s => s.Recovery); } }
    public static string Clean(string name) { return string.Join(" ", (name ?? "").Normalize(NormalizationForm.FormKC).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)); }

    // A new password always comes with a new key pair, so whatever the old password opened stays useless
    public void SetSecret(Person p, string secret)
    {
        byte[] priv; Crypto.NewPair(out priv, out p.Public); p.Shared = Crypto.Random(32);
        var s = new KeySlot { Id = p.Id, Name = p.Name, Recovery = p.Recovery, Iterations = Vault.Iterations, Salt = Crypto.Random(32) };
        var key = Crypto.Stretch(secret, s.Salt, s.Iterations); var own = Join(p.Shared, priv); s.Secret = Crypto.SealBox(key, own, Context(s)); Crypto.Wipe(key); Crypto.Wipe(own); Crypto.Wipe(priv);
        Slots.RemoveAll(x => x.Id.SequenceEqual(p.Id)); Slots.Add(s); if (!People.Contains(p)) People.Add(p);
    }

    public KeyFile Snapshot() { var k = new KeyFile { Slots = Slots.ToList() }; k.People = People.Select(p => new Person { Id = p.Id, Name = p.Name, Added = p.Added, Admin = p.Admin, MustChange = p.MustChange, Recovery = p.Recovery, Shared = p.Shared, Public = p.Public }).ToList(); return k; }
    public void Restore(KeyFile before) { Slots = before.Slots; People = before.People; OldMaster = null; }

    public void Drop(Person p) { People.Remove(p); Slots.RemoveAll(s => s.Id.SequenceEqual(p.Id)); }

    public string NewRecovery()
    {
        foreach (var p in People.Where(p => p.Recovery).ToList()) Drop(p);
        string key = Crypto.NewRecoveryKey(); SetSecret(new Person { Recovery = true }, Crypto.CleanRecoveryKey(key)); return key;
    }

    public void NewLogPair() { Crypto.NewPair(out LogPrivate, out LogPublic); }

    // ---- Version 1 had one password and one recovery key for everybody ----

    const int OldSlot = 36 + Crypto.NonceSize + Crypto.KeySize + Crypto.TagSize;
    public static byte[] UnlockOld(string folder, string secret, bool recovery)
    {
        var data = File.ReadAllBytes(PathIn(folder)); if (data.Length != OldMagic.Length + OldSlot * 2) throw Damaged();
        var slot = data.Skip(OldMagic.Length + (recovery ? OldSlot : 0)).Take(OldSlot).ToArray(); var head = slot.Take(36).ToArray(); int rounds = BitConverter.ToInt32(head, 0); if (rounds < 100000 || rounds > 20000000) throw Damaged();
        var key = Crypto.Stretch(recovery ? Crypto.CleanRecoveryKey(secret) : secret, head.Skip(4).ToArray(), rounds);
        try { return Crypto.OpenBox(key, slot.Skip(36).ToArray(), Join(head, Encoding.ASCII.GetBytes(recovery ? "recovery" : "password"))); } finally { Crypto.Wipe(key); }
    }
}

// One line of the activity log
class LogEntry
{
    public string Time = "", Person = "", Action = "", Patient = "", Study = "", Windows = "";
    public override string ToString() { return string.Join("\t", new[] { Time, Person, Action, Patient, Study, Windows }.Select(x => x.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')).ToArray()); }
    public static LogEntry Parse(string line)
    {
        var p = line.Split('\t'); Func<int, string> at = n => n < p.Length ? p[n] : "";
        return p.Length < 6 ? new LogEntry { Time = at(0), Person = "", Action = at(2), Windows = at(1) } : new LogEntry { Time = p[0], Person = p[1], Action = p[2], Patient = p[3], Study = p[4], Windows = p[5] };   // version 1 wrote three fields
    }
    static string Cell(string x) { if (x.Length > 0 && "=+-@".IndexOf(x[0]) >= 0) x = "'" + x; return "\"" + x.Replace("\"", "\"\"") + "\""; }   // a spreadsheet must never run it as a formula
    public static string Csv(IEnumerable<LogEntry> all) { return "Time (UTC),Person,Action,Patient ID,Study,Windows account\r\n" + string.Concat(all.Select(e => string.Join(",", new[] { e.Time, e.Person, e.Action, e.Patient, e.Study, e.Windows }.Select(Cell).ToArray()) + "\r\n").ToArray()); }
}
