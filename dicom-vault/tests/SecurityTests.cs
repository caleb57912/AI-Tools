using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

// People, passwords, recovery, the activity log, backups and leaving the vault: the points from the HIPAA review
static partial class Tests
{
    class Crash : Exception { }
    const string New = "a brand new phrase 77", Temp = "temporary phrase 1234", Second = "Nurse Test Two";
    static string At(string name) { return Path.Combine(work, name); }
    static void CopyVault(string a, string b) { foreach (var f in Directory.GetFiles(a, "*", SearchOption.AllDirectories)) { string to = Path.Combine(b, f.Substring(a.Length + 1)); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(f, to, true); } }
    static Item Study(Vault v, string name, string patient, string text) { var i = new Item { Name = name, StudyUid = "1.2." + patient, PatientId = patient, Patient = "MADE-UP", StudyText = "CT HEAD", StudyDate = "2026-01-02" }; v.Add(i, new MemoryStream(Encoding.ASCII.GetBytes(text))); return i; }
    static string Text(Vault v, string name) { return Encoding.ASCII.GetString(v.Read(v.Items.First(i => i.Name == name))); }
    static List<LogEntry> Log(Vault v) { return v.AuditEntries().Select(LogEntry.Parse).ToList(); }
    static bool Opens(string dir, string who, string password) { try { using (Vault.Open(dir, who, password)) return true; } catch (TamperedException) { return false; } }

    static void SecurityTests()
    {
        Prepared(); System.Threading.Tasks.Parallel.Invoke(new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 5 }, () => Part("People", PeopleTests), () => Part("Waiting after wrong passwords", WaitTests), () => Part("Vaults from version 1.1", Version11Tests), () => Part("Recovery key", RecoveryTests), () => Part("Activity log", LogTests), () => Part("Leaving the vault", ReleaseTests), () => Part("Vaults from version 1.0", UpgradeTests));
    }
    static void KeyGroup() { Part("Hashing and keys", KeyTests); Part("Password rules", PasswordTests); Part("Keys in memory", MemoryTests); Part("Windows event log", OutsideTests); }   // one at a time: these look at the whole program
    static void ChangeGroup() { Prepared(); System.Threading.Tasks.Parallel.Invoke(() => Part("Password changes", RekeyTests), () => Part("Backup and restore", BackupTests));
    }

    static SafeKey Zeros() { return SafeKey.From(new byte[32]); }
    static byte[] FromHex(string h) { return Enumerable.Range(0, h.Length / 2).Select(n => Convert.ToByte(h.Substring(n * 2, 2), 16)).ToArray(); }

    static void KeyTests()
    {
        Ok("SHA-256 matches the published result", Crypto.Fingerprint(Encoding.ASCII.GetBytes("abc")) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        Ok("HMAC-SHA-256 matches the published result", Crypto.Hex(Crypto.Mac(Encoding.ASCII.GetBytes("Jefe"), Encoding.ASCII.GetBytes("what do ya want for nothing?"))) == "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843");
        Ok("Random numbers differ", !Crypto.Random(32).SequenceEqual(Crypto.Random(32)) && Crypto.Random(4096).Distinct().Count() > 200);
        bool same = true, wiped = true; foreach (int size in new[] { 1, 15, 16, 17, 32, 152 }) { var plain = Enumerable.Range(1, size).Select(n => (byte)n).ToArray(); var given = (byte[])plain.Clone(); var k = SafeKey.From(given); wiped &= given.All(b => b == 0); same &= k.Size == size && k.Use(b => b.SequenceEqual(plain)) && k.Use(b => b.SequenceEqual(plain)) && k.Copy().Same(k); } Ok("A protected key comes back unchanged, every time", same); Ok("The array it came from is wiped", wiped);
        SafeKey a = SafeKey.Random(), c = a.Copy(); byte[] seen = null; a.Use(b => { seen = b; }); Ok("The readable copy is wiped after use", seen.All(b => b == 0)); Ok("Different keys are told apart", !a.Same(SafeKey.Random())); a.Dispose(); a.Dispose(); Ok("A key can't be used once it is gone, and its copy still can", Throws<ObjectDisposedException>(() => a.Use(b => { })) && c.Use(b => b.Length) == 32);
        var box = Crypto.SealKey(c, c, new byte[] { 1 }); Ok("A sealed key opens again", Crypto.OpenKey(c, box, 0, new byte[] { 1 }).Same(c)); int missed = 0; for (int n = 0; n < box.Length; n++) { var bad = (byte[])box.Clone(); bad[n] ^= 1; try { Crypto.OpenKey(c, bad, 0, new byte[] { 1 }); missed++; } catch (TamperedException) { } } Ok("Any change to it is refused", missed == 0 && Throws<TamperedException>(() => Crypto.OpenKey(c, box, 0, new byte[] { 2 })) && Throws<TamperedException>(() => Crypto.OpenKey(c, box, 1, new byte[] { 1 })));
        var s = new WipedStream(); var data = Crypto.Random(5000); var before = new List<byte[]>(); for (int n = 0; n < 50; n++) { s.Write(data, n * 100, 100); if (!before.Contains(s.GetBuffer())) before.Add(s.GetBuffer()); } Ok("A growing list wipes its older copies", s.ToArray().SequenceEqual(data) && before.Count > 2 && before.Take(before.Count - 1).All(b => b.All(x => x == 0))); s.Dispose(); Ok("And itself at the end", before.Last().All(x => x == 0));
    }

    static void PasswordTests()
    {
        Func<string, bool> good = p => Passwords.Problem(p, Who) == "";
        Ok("15 characters are needed", !good("kV9$tq2Lw!xZ7r") && good("kV9$tq2Lw!xZ7rB")); Ok("The message says what to do", Passwords.Problem("short", "").Contains("at least 15"));
        var weak = new[] { "password1234567", "Password123456789!", "P@ssw0rd2026!!!!", "passwordpassword", "123456789012345", "qwertyuiopasdfgh", "1qaz2wsx3edc4rfv", "aaaaaaaaaaaaaaaa", "abcdefghijklmnop", "Welcome2Hospital2026!", "iloveyou iloveyou", "Summer2026Winter2026", "letmein letmein 1", "correct horse battery staple", "CorrectHorseBatteryStaple!", "Radiology2026!!!", "DicomVault12345!", "monkey dragon 123456", "abcabcabcabcabc1", "zxcvbnm,./zxcvbnm", "may the force be with you", "x7!x7!x7!x7!x7!x7!", "adminadmin2026!!" };
        var let = weak.Where(good).ToArray(); Ok("Common passwords and patterns are refused", let.Length == 0, string.Join(", ", let));
        var strong = new[] { Pass, New, Temp, "my cat sleeps on the piano", "t7#Lq!v2Zp$9mXeR", "$%&*(!x)#@^-+=|~?Qa", "plum-orbit-canvas-thirteen", "zebra lamp ocean fifty nine", "Пять случайных слов тут", "aVeryLongSentenceAboutGardening" };
        var stopped = strong.Where(p => !good(p)).ToArray(); Ok("Good passwords and phrases are accepted", stopped.Length == 0, string.Join(", ", stopped)); Ok("The person's own name doesn't count for much", Passwords.Problem("Bartholomew-Quigglesworth1", "Bartholomew Quigglesworth") != "" && Passwords.Problem("Bartholomew-Quigglesworth1", "Someone Else") == "");
        var rnd = new Random(8); int refused = 0; const string set = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!#$%&*+-=?@^_"; for (int n = 0; n < 5000; n++) if (!good(new string(Enumerable.Range(0, 15).Select(x => set[rnd.Next(set.Length)]).ToArray()))) refused++; Ok("Random passwords from a password manager are accepted", refused == 0, refused + " of 5000 refused");
    }

    static void WaitTests()
    {
        string dir = At("wait"), key, scrap; using (Vault.Create(dir, Who, Pass, out key)) { } string file = Path.Combine(dir, "tries.dat"); Func<string, bool> waits = p => { try { Vault.Open(dir, Who, p).Dispose(); return false; } catch (WaitException) { return true; } catch (TamperedException) { return false; } };
        Action<int, double> set = (count, ago) => File.WriteAllBytes(file, KeyFile.Join(BitConverter.GetBytes(count), BitConverter.GetBytes(DateTime.UtcNow.AddSeconds(-ago).Ticks))); Func<int> tries = () => File.Exists(file) ? BitConverter.ToInt32(File.ReadAllBytes(file), 0) : 0; Func<string> why = () => { try { Vault.Open(dir, Who, Pass).Dispose(); return ""; } catch (WaitException e) { return e.Message; } };
        for (int n = 0; n < 3; n++) Opens(dir, Who, "wrong password 1"); Ok("Wrong passwords are counted in the vault folder", tries() == 3); Ok("A good sign-in starts from zero", Opens(dir, Who, Pass) && tries() == 0);
        Opens(dir, "Nobody Here", "wrong password 1"); try { Vault.Recover(dir, "AAAA", Who, New, out scrap); } catch (TamperedException) { } Ok("Unknown names and wrong recovery keys count too", tries() == 2); for (int n = 0; n < 3; n++) Opens(dir, Who, "wrong password 1");
        Ok("After five, even the right password has to wait", waits(Pass) && Throws<WaitException>(() => Vault.Recover(dir, key, Who, New, out scrap))); Ok("Trying during the wait doesn't make it longer", tries() == 5); set(5, 6); Ok("After the wait the right password works", !waits(Pass) && tries() == 0);
        set(8, 0); Ok("The wait doubles", why().Contains("40 seconds"), why()); set(5000, 0); Ok("It is never longer than 5 minutes", why().Contains("5 minutes"), why()); set(5, -86400); Ok("Changing the clock can't lock anyone out for longer", why().Contains("5 seconds"), why()); set(5000, 301); Ok("And the person gets in after it", Opens(dir, Who, Pass));
        foreach (var junk in new[] { new byte[0], new byte[5], Enumerable.Repeat((byte)255, 12).ToArray() }) { File.WriteAllBytes(file, junk); if (!Opens(dir, Who, Pass)) Ok("A damaged count doesn't lock anyone out", false); } Ok("A damaged count doesn't lock anyone out", Opens(dir, Who, Pass));
        string copy = At("wait-copy"); using (var v = Vault.Open(dir, Who, Pass)) v.Backup(copy, null); Ok("The count isn't part of a backup", !File.Exists(Path.Combine(copy, "tries.dat")));
    }

    // A vault that the published version 1.1 made, with passwords that are too short for today's rules
    static void Version11Tests()
    {
        string dir = At("from-1.1"), again = At("from-1.1-b"), key; using (var z = new System.IO.Compression.ZipArchive(typeof(Tests).Assembly.GetManifestResourceStream("vault-1.1.zip"))) foreach (var e in z.Entries) { string to = Path.Combine(dir, e.FullName); Directory.CreateDirectory(Path.GetDirectoryName(to)); using (var i = e.Open()) using (var o = File.Create(to)) i.CopyTo(o); } key = File.ReadAllText(Path.Combine(dir, "recovery.txt")); File.Delete(Path.Combine(dir, "recovery.txt")); CopyVault(dir, again);
        using (var v = Vault.Open(dir, Who, "twelve chars")) { Ok("It opens, with its files, notes and log", v.Warning == "" && Text(v, "a") == "text a" && v.Get("note:x") == "my note" && v.Verify(null).Count == 0 && Log(v).Any(e => e.Action == "Vault created" && e.Windows == "tester on TEST-PC"), v.Warning); Ok("Its record of failed sign-ins is read", v.FailedBefore == 1); Ok("A new password has to meet the new rules", Throws<ArgumentException>(() => v.ChangePassword("fourteen chars"))); v.ChangePassword(New); }
        Ok("After that only the new password works", Opens(dir, Who, New) && !Opens(dir, Who, "twelve chars")); Ok("Other people's old passwords still work", Opens(dir, "Nurse Test Two", "temp 12 chars")); using (var v = Vault.Recover(again, key, Who, New, out key)) Ok("Its recovery key still works", Text(v, "a") == "text a");
    }

    // ---- Looks through all of this program's own memory for keys ----
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct Region { public IntPtr Base, AllocBase; public uint AllocProtect, Pad; public IntPtr Size; public uint State, Protect, Type, Pad2; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr VirtualQuery(IntPtr at, out Region r, IntPtr size);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr process, IntPtr at, IntPtr to, IntPtr size, out IntPtr done);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr VirtualAlloc(IntPtr at, IntPtr size, uint type, uint protect);

    // The keys are given masked, so the search itself never puts a readable one in memory
    static unsafe int[] Scan(List<byte[]> masked, out long looked)
    {
        const int step = 1 << 20; var hits = new int[masked.Count]; looked = 0; var buffer = VirtualAlloc(IntPtr.Zero, (IntPtr)(step + 64), 0x3000, 4); byte* b = (byte*)buffer; const ulong mask = 0x5A5A5A5A5A5A5A5A; var first = masked.Select(m => BitConverter.ToUInt64(m, 0)).ToArray(); Region r; long at = 0;
        var quick = new bool[65536]; foreach (var f in first) quick[(ushort)f] = true;
        while (VirtualQuery((IntPtr)at, out r, (IntPtr)sizeof(Region)) != IntPtr.Zero)
        {
            long start = (long)r.Base, size = (long)r.Size; at = start + size;
            if (r.State != 0x1000 || (r.Protect & 0x101) != 0 || r.Type == 0x1000000 && (r.Protect & 0xCC) == 0 || r.AllocBase == buffer) continue;   // memory in use, without guard pages and read-only program files
            for (long p = start; p < at; p += step)
            {
                IntPtr done; long want = Math.Min(step + 64, at - p); if (!ReadProcessMemory((IntPtr)(-1), (IntPtr)p, buffer, (IntPtr)want, out done)) continue; long have = (long)done; looked += Math.Min(have, step);
                for (long n = 0; n < Math.Min(step, have - 31); n++)
                {
                    if (!quick[(ushort)(*(ushort*)(b + n) ^ 0x5A5A)]) continue;
                    ulong v = *(ulong*)(b + n) ^ mask; for (int k = 0; k < first.Length; k++) if (v == first[k]) { int m = 8; while (m < 32 && (b[n + m] ^ 0x5A) == masked[k][m]) m++; if (m == 32) hits[k]++; }
                }
            }
        }
        return hits;
    }

    static void MemoryTests()
    {
        string dir = At("memory"), recovery; var names = new List<string>(); var masked = new List<byte[]>(); long looked;
        Action<string, SafeKey> add = (n, k) => { names.Add(n); masked.Add(k.Use(b => b.Skip(b.Length - 32).Select(x => (byte)(x ^ 0x5A)).ToArray())); };   // of a key pair, the secret part is at the end
        Func<Vault, string, object> field = (v, n) => typeof(Vault).GetField(n, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(v);
        Action<Vault, string> collect = (v, when) => { foreach (var n in new[] { "master", "indexKey", "fileKey", "auditKey" }) add(when + n, (SafeKey)field(v, n)); add(when + "file's key", v.Items[0].Key); var k = (KeyFile)field(v, "keys"); add(when + "log's private key", k.LogPrivate); add(when + "person's shared secret", v.Me.Shared); string p = when.StartsWith("changed") ? New : Pass; k.Opened(k.Find(Who), p, (shared, own) => { add(when + "person's private key", own); return 0; }); using (var stretched = Crypto.Stretch(p, k.Find(Who).Salt, Vault.Iterations)) add(when + "key made from the password", stretched); };
        var plain = Crypto.Random(32); var known = plain.Select(x => (byte)(x ^ 0x5A)).ToArray();
        using (var v = Vault.Create(dir, Who, Pass, out recovery)) { for (int n = 0; n < 40; n++) Study(v, "a" + n, "P1", "text " + n); v.Save(); collect(v, "created: "); }
        using (var v = Vault.Open(dir, Who, Pass))
        {
            collect(v, "opened: "); foreach (var i in v.Items) v.Read(i); v.Set("note:x", "y"); v.AddPerson(Second, Temp, false); v.ChangePassword(New); collect(v, "changed: "); v.Verify(null); v.Save(); v.Backup(At("memory-copy"), null);
            var all = masked.ToList(); all.Add(known); var hits = Scan(all, out looked); Ok("The search finds a key that isn't protected", hits[all.Count - 1] > 0); GC.KeepAlive(plain);
            var found = names.Where((n, i) => hits[i] > 0).ToArray(); Ok("No key can be read in " + (looked >> 20) + " MB of the app's memory while the vault is open", found.Length == 0, string.Join(", ", found));
        }
        var after = Scan(masked, out looked); Ok("Or after it is locked", after.All(h => h == 0), string.Join(", ", names.Where((n, i) => after[i] > 0).ToArray()));
    }

    static void PeopleTests()
    {
        SafeKey own; byte[] open; Crypto.NewPair(out own, out open); Func<byte[], string> text = b => Encoding.ASCII.GetString(b); var sealedTo = Crypto.SealTo(open, Zeros(), Encoding.ASCII.GetBytes("hi"), new byte[] { 1 }); Ok("Opens what was sealed to a key pair", Crypto.OpenWith(own, Zeros(), sealedTo, new byte[] { 1 }, text) == "hi");
        SafeKey own2; byte[] open2; Crypto.NewPair(out own2, out open2); Ok("Another key pair, shared secret or context can't open it", Throws<TamperedException>(() => Crypto.OpenWith(own2, Zeros(), sealedTo, new byte[] { 1 }, text)) && Throws<TamperedException>(() => Crypto.OpenWith(own, null, sealedTo, new byte[] { 1 }, text)) && Throws<TamperedException>(() => Crypto.OpenWith(own, Zeros(), sealedTo, new byte[] { 2 }, text)));
        int missed = 0; for (int n = 0; n < sealedTo.Length; n += 7) { var bad = (byte[])sealedTo.Clone(); bad[n] ^= 1; try { Crypto.OpenWith(own, Zeros(), bad, new byte[] { 1 }, text); missed++; } catch (TamperedException) { } } Ok("Any change to it is refused", missed == 0, missed + " missed");
        string dir = At("people"), key; using (var v = Vault.Create(dir, "  Dr   Test One ", Pass, out key))
        {
            Study(v, "a", "P1", "secret text"); v.Save(); Ok("The first person is the administrator", v.IsAdmin && v.Me.Name == Who); Ok("A name is needed", Throws<ArgumentException>(() => v.AddPerson(" ", Temp, false))); Ok("A name can be used once", Throws<ArgumentException>(() => v.AddPerson("DR TEST ONE", Temp, false))); Ok("A weak temporary password is refused", Throws<ArgumentException>(() => v.AddPerson(Second, "short", false)));
            v.AddPerson(Second, Temp, false); Ok("Both people are listed, the recovery key is not", v.People.Count == 2);
        }
        Ok("Names don't depend on capitals", Opens(dir, "dr test one", Pass)); Ok("One person's password doesn't work for another", !Opens(dir, Second, Pass) && !Opens(dir, Who, Temp)); Ok("An unknown name is refused", !Opens(dir, "Someone Else", Pass));
        using (var v = Vault.Open(dir, Second, Temp)) { Ok("A temporary password has to be changed", v.Me.MustChange); Ok("The same password again is refused", Throws<ArgumentException>(() => v.ChangePassword(Temp))); v.ChangePassword(New); Ok("After that it is their own", !v.Me.MustChange); }
        Ok("The temporary password stops working", !Opens(dir, Second, Temp)); Ok("The other person isn't affected", Opens(dir, Who, Pass));
        using (var v = Vault.Open(dir, Second, New))
        {
            Ok("A standard user can read", Text(v, "a") == "secret text"); var refused = new Action[] { () => v.Delete(v.Items.ToArray()), () => v.AddPerson("X Y", Temp, true), () => v.SetAdmin(v.Me.Key, true), () => v.RemovePerson(v.People[0].Key), () => v.ResetPerson(v.People[0].Key, Temp), () => v.ReplaceRecoveryKey(), () => v.AuditEntries() };
            Ok("A standard user can't delete, manage people, replace the recovery key or read the log", refused.All(a => Throws<UnauthorizedAccessException>(a)) && v.Items.Count == 1); v.Audit("test view", v.Items[0]);
        }
        using (var v = Vault.Open(dir, Who, Pass))
        {
            Ok("The log names each person", Log(v).Any(e => e.Person == Second && e.Action == "test view" && e.Patient == "P1") && Log(v).Any(e => e.Person == Who)); string other = v.People.First(p => p.Name == Second).Key;
            Ok("Nobody can remove or demote themselves", Throws<ArgumentException>(() => v.RemovePerson(v.Me.Key)) && Throws<ArgumentException>(() => v.SetAdmin(v.Me.Key, false))); v.SetAdmin(other, true); Ok("Roles can be changed", v.People.First(p => p.Name == Second).Admin); v.SetAdmin(other, false); v.ResetPerson(other, Temp);
        }
        Ok("A reset password replaces the old one", !Opens(dir, Second, New) && Opens(dir, Second, Temp)); var before = File.ReadAllBytes(Path.Combine(dir, "vault.key")); using (var v = Vault.Open(dir, Who, Pass)) v.RemovePerson(v.People.First(p => p.Name == Second).Key);
        Ok("A removed person can't sign in", !Opens(dir, Second, Temp)); var now = File.ReadAllBytes(Path.Combine(dir, "vault.key")); File.WriteAllBytes(Path.Combine(dir, "vault.key"), before); Ok("Not even with an old copy of vault.key", !Opens(dir, Second, Temp)); File.WriteAllBytes(Path.Combine(dir, "vault.key"), now);
        // Editing the plain part of vault.key
        var k = KeyFile.Load(dir); k.Slots.First(s => !s.Recovery).Name = "Dr Test Two"; k.Write(dir); Ok("A name changed outside the app is refused", !Opens(dir, "Dr Test Two", Pass)); File.WriteAllBytes(Path.Combine(dir, "vault.key"), now); Ok("The vault is unharmed", Opens(dir, Who, Pass));
    }

    static void Each(int count, Action<int> act) { System.Threading.Tasks.Parallel.For(0, count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, act); }

    static string Prepared()
    {
        string dir = At("rekey-base"), key; if (Directory.Exists(dir)) return dir; var big = new byte[(1 << 20) + 5]; new Random(3).NextBytes(big);
        using (var v = Vault.Create(dir, Who, Pass, out key)) { Study(v, "a", "P1", "text a"); Study(v, "b", "P2", "text b"); var i = new Item { Name = "big", StudyUid = "documents" }; v.Add(i, new MemoryStream(big)); v.Set("note:x", "my note"); v.AddPerson(Second, Temp, false); } return dir;
    }

    static string Whole(Vault v) { return (v.Items.Count == 3 ? "" : v.Items.Count + " items ") + string.Join(";", v.Verify(null).ToArray()) + (v.Get("note:x") == "my note" ? "" : " note lost") + (Text(v, "a") == "text a" ? "" : " text lost") + v.Warning + (Log(v).Any(e => e.Action == "Vault created") ? "" : " log lost"); }

    static void RekeyTests()
    {
        string dir = At("rekey"); CopyVault(Prepared(), dir); string keyPath = Path.Combine(dir, "vault.key"); var oldKey = File.ReadAllBytes(keyPath);
        using (var v = Vault.Open(dir, Who, Pass)) { v.ChangePassword(New); Study(v, "after", "P3", "added later"); v.Save(); Ok("Everything can be read right after a password change", v.Verify(null).Count == 0 && Text(v, "a") == "text a"); }
        var newKey = File.ReadAllBytes(keyPath); var index = File.ReadAllBytes(Path.Combine(dir, "index.dat")); File.WriteAllBytes(keyPath, oldKey);
        Ok("The old password with an old copy of vault.key no longer opens the vault", !Opens(dir, Who, Pass)); Ok("Trying that changes nothing", File.ReadAllBytes(Path.Combine(dir, "index.dat")).SequenceEqual(index)); foreach (var n in new[] { "index.dat", "index.dat.bak" }) File.Move(Path.Combine(dir, n), Path.Combine(dir, n + ".x")); Ok("Not even when the index is missing", !Opens(dir, Who, Pass)); foreach (var n in new[] { "index.dat", "index.dat.bak" }) File.Move(Path.Combine(dir, n + ".x"), Path.Combine(dir, n));
        File.WriteAllBytes(keyPath, newKey); Ok("The new password works, the old one doesn't", Opens(dir, Who, New) && !Opens(dir, Who, Pass)); Ok("Other people keep their password", Opens(dir, Second, Temp));
        // A crash at every step of the change
        var steps = new List<string>(); string probe = At("rekey-steps"); CopyVault(Prepared(), probe); using (var v = Vault.Open(probe, Who, Pass)) { Vault.Halt = n => steps.Add(n); v.ChangePassword(New); Vault.Halt = null; } int bad = 0; string first = "";
        Each(steps.Count * 2, c =>
        {
            int s = c / 2, twice = c % 2;
            string d = At("crash-" + s + "-" + twice), why = ""; CopyVault(Prepared(), d); int at = 0; var v = Vault.Open(d, Who, Pass); Vault.Halt = n => { if (at++ == s) throw new Crash(); };
            try { v.ChangePassword(New); why = "no crash"; } catch (Crash) { } finally { Vault.Halt = null; v.Dispose(); }
            string works = s == 0 ? Pass : New; if (twice == 1 && s > 0) { int left = 1; Vault.Halt = n => { if (left-- == 0) throw new Crash(); }; try { Vault.Open(d, Who, works).Dispose(); } catch (Crash) { } finally { Vault.Halt = null; } }   // and again while it is being finished
            try { using (var w = Vault.Open(d, Who, works)) why += Whole(w); using (var w = Vault.Open(d, Who, works)) why += Whole(w); if (Opens(d, Who, s == 0 ? New : Pass)) why += " other password works"; if (KeyFile.Load(d).Slots.Count != 3) why += " slots"; } catch (Exception e) { why += e.GetType().Name + " " + e.Message; }
            if (why != "") lock (steps) { bad++; if (first == "") first = steps[s] + ": " + why; }
        });
        Ok("A crash at any of the " + steps.Count + " steps, once or twice, loses nothing", bad == 0 && steps.Count >= 8, bad + " bad, " + first);
        string full = At("rekey-full"); CopyVault(Prepared(), full); using (var v = Vault.Open(full, Who, Pass)) { Vault.Halt = n => { if (n == "before the index") throw new IOException("There is not enough space on the disk."); }; Ok("A full disk half way closes the vault with an explanation", Throws<IOException>(() => v.ChangePassword(New)) && v.Closed); Vault.Halt = null; } using (var v = Vault.Open(full, Who, New)) Ok("The next sign-in finishes the change", Whole(v) == "", Whole(v));
        using (var v = Vault.Open(full, Who, New)) { Vault.Halt = n => { if (n == "before the key file") throw new IOException("no"); }; string other = v.People.First(p => p.Name == Second).Key; Ok("A change that can't be saved leaves the people as they were", Throws<IOException>(() => v.RemovePerson(other)) && v.People.Count == 2 && !v.Closed); Vault.Halt = null; v.Audit("still works"); } Ok("And everyone can still sign in", Opens(full, Second, Temp) && Opens(full, Who, New));
        string busy = At("rekey-busy"); CopyVault(Prepared(), busy); using (var v = Vault.Open(busy, Who, Pass)) { string f = Path.Combine(busy, "files", v.Items[0].Id + ".bin"); using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)) v.ChangePassword(New); Ok("A file in use doesn't stop the change, and stays readable", Text(v, "a") == "text a" && v.Warning.Contains("in use")); } using (var v = Vault.Open(busy, Who, New)) Ok("It is brought up to date at the next sign-in", Whole(v) == "", Whole(v));
    }

    static void RecoveryTests()
    {
        string dir = At("recovery"), key, key2, x; using (var v = Vault.Create(dir, Who, Pass, out key)) { v.AddPerson(Second, Temp, false); Study(v, "a", "P1", "text a"); v.Save(); }
        Ok("A wrong recovery key is refused", Throws<TamperedException>(() => Vault.Recover(dir, "AAAA-BBBB", Who, New, out x))); Ok("It can't be used to become an administrator", Throws<ArgumentException>(() => Vault.Recover(dir, key, Second, New, out x)) && Throws<ArgumentException>(() => Vault.Recover(dir, key, "Nobody Here", New, out x))); Ok("The new password has to be good", Throws<ArgumentException>(() => Vault.Recover(dir, key, Who, "short", out x)));
        using (var v = Vault.Recover(dir, key, Who, New, out key2)) { Ok("The recovery key sets a new password", v.Me.Name == Who && Text(v, "a") == "text a"); Ok("Its use is logged with the name", Log(v).Any(e => e.Action.Contains("Recovery key used") && e.Action.Contains(Who))); }
        Ok("The new password works and the forgotten one doesn't", Opens(dir, Who, New) && !Opens(dir, Who, Pass)); Ok("A recovery key works once", Throws<TamperedException>(() => Vault.Recover(dir, key, Who, Pass, out x))); using (var v = Vault.Recover(dir, key2, Who, Pass, out x)) Ok("The new recovery key works", v.Items.Count == 1);
    }

    static void LogTests()
    {
        string dir = At("log"), key; using (var v = Vault.Create(dir, Who, Pass, out key))
        {
            for (int n = 0; n < 3; n++) Save("log-in\\a" + n + ".dcm", Samples.Ct(n, Samples.Explicit)); for (int n = 0; n < 2; n++) Save("log-in\\b" + n + ".dcm", Samples.Ct(n, Samples.Explicit, "1.2.826.0.1.3680043.10.998.2", "1.2.826.0.1.3680043.10.998", "20250310", 3, "CHEST CT, PRIOR"));
            Importer.Dicom(v, new[] { At("log-in") }, s => { }, () => false); var log = Log(v); Ok("An import is logged for each patient and study", log.Any(e => e.Action.StartsWith("Imported 3") && e.Patient == Samples.Id && e.Study.Contains("CHEST CT")) && log.Any(e => e.Action.StartsWith("Imported 2") && e.Study.Contains("PRIOR")));
            Importer.Documents(v, new[] { Save("log-doc\\letter.txt", new byte[] { 65 }) }, v.Items[0], s => { }, () => false); Ok("A document is logged with its patient", Log(v).Any(e => e.Action == "Added document letter.txt" && e.Patient == Samples.Id)); int saved, left; Directory.CreateDirectory(At("log-out")); LibraryPanel.ExportTo(v, v.Items.Take(1).ToList(), At("log-out"), false, s => { }, () => false, out saved, out left); Ok("A saved copy is logged with the patient and the folder", Log(v).Any(e => e.Action.Contains("outside the vault, in " + At("log-out")) && e.Patient == Samples.Id)); Ok("Every entry has a time, a person and a Windows account", Log(v).All(e => e.Time.Length == 19 && e.Person == Who && e.Windows.Contains(Environment.UserName)));
        }
        Opens(dir, Who, "wrong password 1"); Opens(dir, "MyPasswordTypedHere", "x y z x y z x y z"); string scrap; try { Vault.Recover(dir, "AAAA", Who, New, out scrap); } catch (TamperedException) { }
        var raw = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(Path.Combine(dir, "failed.dat"))); Ok("Failed sign-ins aren't readable from outside", !raw.Contains("Test One") && !raw.Contains(Environment.UserName));
        using (var v = Vault.Open(dir, Who, Pass)) { var log = Log(v); Ok("Failed sign-ins are in the log after the next sign-in", v.FailedBefore == 3 && log.Any(e => e.Person == Who && e.Action == "FAILED sign-in: wrong password") && log.Any(e => e.Action == "FAILED sign-in: wrong recovery key") && log.Any(e => e.Person == "(unknown name)")); Ok("An unknown name isn't written down, in case it was a password", !v.AuditEntries().Any(e => e.Contains("MyPasswordTypedHere"))); } using (var v = Vault.Open(dir, Who, Pass)) Ok("They are reported once", v.FailedBefore == 0 && v.Warning == "");
        Opens(dir, Who, "wrong password 1"); var fp = Path.Combine(dir, "failed.dat"); var fb = File.ReadAllBytes(fp); fb[fb.Length - 1] ^= 1; File.WriteAllBytes(fp, fb); using (var v = Vault.Open(dir, Who, Pass)) Ok("A changed record of failed sign-ins is noticed", v.Warning.Contains("failed sign-ins"));
        var k = KeyFile.Load(dir); SafeKey own; Crypto.NewPair(out own, out k.LogPublic); k.Write(dir); Opens(dir, Who, "wrong password 1"); using (var v = Vault.Open(dir, Who, Pass)) Ok("Swapping the key that seals them is noticed", v.Warning.Contains("failed sign-ins")); using (var v = Vault.Open(dir, Who, Pass)) Ok("And put right", v.Warning == "", v.Warning);
        // The app is closed by force, and the newest entries are cut off
        string a = Path.Combine(dir, "audit.dat"); long cut; string killed = At("log-killed"); using (var v = Vault.Open(dir, Who, Pass)) { v.Save(); cut = new FileInfo(a).Length; v.Audit("Printed an image", v.Items[0]); v.Audit("Opened study", v.Items[0]); CopyOpen(dir, killed); }
        using (var f = new FileStream(Path.Combine(killed, "audit.dat"), FileMode.Open)) f.SetLength(cut); using (var v = Vault.Open(killed, Who, Pass)) { Ok("Entries cut off after a forced close are noticed", v.Warning.Contains("2 entries are missing"), v.Warning); Ok("The entries before the cut are kept", Log(v).Any(e => e.Action.StartsWith("Imported 3")) && Log(v).Any(e => e.Action.StartsWith("WARNING"))); } using (var v = Vault.Open(killed, Who, Pass)) Ok("The warning is given once and stays in the log", v.Warning == "" && Log(v).Any(e => e.Action.StartsWith("WARNING")), v.Warning);
        File.Delete(Path.Combine(killed, "audit.head")); using (var v = Vault.Open(killed, Who, Pass)) Ok("Removing the log's position is noticed", v.Warning.Contains("activity log"));
        foreach (var n in new[] { "index.dat", "index.dat.bak" }) File.WriteAllBytes(Path.Combine(killed, n), new byte[50]); long all = new FileInfo(Path.Combine(killed, "audit.dat")).Length; File.Delete(Path.Combine(killed, "audit.dat")); using (var v = Vault.Open(killed, Who, Pass)) Ok("Ruining the index doesn't hide a deleted log", v.Warning.Contains("activity log"));
        var csv = LogEntry.Csv(new[] { new LogEntry { Action = "=cmd()", Patient = "a\"b" } }); Ok("A saved log can't run formulas in a spreadsheet", csv.Contains("\"'=cmd()\"") && csv.Contains("\"a\"\"b\"")); Ok("Entries from version 1.0 are still understood", LogEntry.Parse("2026-01-01 00:00:00\twinuser\tUnlocked").Windows == "winuser");
    }

    // Copies a vault that is open, as someone could after closing the app by force
    static void CopyOpen(string a, string b) { Directory.CreateDirectory(Path.Combine(b, "files")); foreach (var f in Directory.GetFiles(a, "*", SearchOption.AllDirectories)) { if (f.EndsWith("vault.lock")) continue; using (var i = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var o = File.Create(Path.Combine(b, f.Substring(a.Length + 1)))) i.CopyTo(o); } }

    static void OutsideTests()
    {
        string dir = At("outside"), older = At("outside-older"), key; Outside.On = true;
        try
        {
            using (var v = Vault.Create(dir, Who, Pass, out key)) v.Save(); CopyVault(dir, older); using (var v = Vault.Open(dir, Who, Pass)) { Ok("Nothing to warn about at first", v.Warning == "", v.Warning); v.Audit("Saved 1 file(s) outside the vault"); }
            string id = Crypto.Hex(KeyFile.Load(dir).VaultId); Ok("Windows' event log knows the log's length", Until(() => Outside.Highest(id) == 3, 5000), Outside.Highest(id).ToString());
            foreach (var n in new[] { "audit.dat", "audit.head", "index.dat", "vault.key" }) File.Copy(Path.Combine(older, n), Path.Combine(dir, n), true); using (var v = Vault.Open(dir, Who, Pass)) Ok("Putting an older copy of the log and index back is noticed", v.Warning.Contains("later activity log entries") && Log(v).Any(e => e.Action.StartsWith("WARNING")), v.Warning); using (var v = Vault.Open(dir, Who, Pass)) Ok("It is reported once", v.Warning == "", v.Warning);
        }
        finally { Outside.On = false; }
    }

    static void BackupTests()
    {
        string dir = At("backup-live"), copy = At("backup-copy"); CopyVault(Prepared(), dir); string fileA;
        using (var v = Vault.Open(dir, Who, Pass))
        {
            Ok("No backup yet", v.BackupAge() == -1); Ok("The first backup copies everything", v.Backup(copy, null) == 3 && v.BackupAge() == 0 && !File.Exists(Path.Combine(copy, "incomplete.txt"))); fileA = v.Items.First(i => i.Name == "a").Id + ".bin"; string there = Path.Combine(copy, "files", fileA), here = Path.Combine(dir, "files", fileA); var good = File.ReadAllBytes(there);
            var bad = (byte[])good.Clone(); bad[bad.Length - 1] ^= 1; File.WriteAllBytes(there, bad); Ok("Damage in a backup is found and repaired by the next one", v.Backup(copy, null) == 1 && File.ReadAllBytes(there).SequenceEqual(good));
            File.WriteAllBytes(here, bad); Ok("A file damaged in the vault never replaces the good copy", v.Backup(copy, null) == 0 && File.ReadAllBytes(there).SequenceEqual(good) && v.BackupProblems.Count == 1 && v.BackupProblems[0].Contains("still has a good copy"), string.Join(";", v.BackupProblems.ToArray())); File.WriteAllBytes(here, good);
            v.Set("backup:last", DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd HH:mm")); Ok("The age of the last backup is known", v.BackupAge() == 9); Ok("The log says where backups went", Log(v).Any(e => e.Action.Contains("Backup finished") && e.Action.Contains(copy)));
            v.ChangePassword(New); Ok("A backup after a password change is accepted and complete", v.Backup(copy, null) == 3 && v.BackupProblems.Count == 0); Ok("No copy of the older index is left behind", !File.Exists(Path.Combine(copy, "index.dat.bak")));
        }
        Ok("The backup opens with the new password only", Opens(copy, Who, New) && !Opens(copy, Who, Pass));
        // A backup after a password change, stopped at every step, once and then again one step earlier
        string live2 = At("backup-live2"), base2 = At("backup-base2"); CopyVault(Prepared(), live2); using (var v = Vault.Open(live2, Who, Pass)) { v.Backup(base2, null); v.ChangePassword(New); }
        var steps = new List<string>(); string probe = At("backup-probe"); CopyVault(base2, probe); using (var v = Vault.Open(live2, Who, New)) { Vault.Halt = n => steps.Add(n); v.Backup(probe, null); Vault.Halt = null; } int wrong = 0; string first = "";
        Each(steps.Count * 2, c =>
        {
            int s = c / 2, again = c % 2;
            string d = At("stopped-" + s + "-" + again), why = ""; CopyVault(base2, d); string mine = At("stopped-live-" + s + "-" + again); CopyVault(live2, mine); using (var v = Vault.Open(mine, Who, New)) for (int run = 0; run <= again; run++) { int at = 0, stop = s; Vault.Halt = n => { if (n == steps[stop] && at++ == (n == "a backed up file" ? stop : 0)) throw new Crash(); }; try { v.Backup(d, null); } catch (Crash) { } finally { Vault.Halt = null; } }
            string test = d + "-open"; CopyVault(d, test); string works = Opens(test, Who, New) ? New : Pass; test = d + "-open2"; CopyVault(d, test);
            try { using (var w = Vault.Open(test, Who, works)) { if (w.Items.Count != 3 || Text(w, "a") != "text a" || w.Verify(null).Count > 0 || w.Get("note:x") != "my note") why += "not complete with " + works; } using (var v = Vault.Open(mine, Who, New)) v.Backup(d, null); using (var w = Vault.Open(d, Who, New)) if (Whole(w) != "") why += " after finishing: " + Whole(w); } catch (Exception e) { why += e.GetType().Name + " " + e.Message; }
            if (why != "") lock (steps) { wrong++; if (first == "") first = steps[s] + " " + again + ": " + why; }
        });
        Ok("A backup stopped at any of " + steps.Count + " steps still opens with everything, and can be finished", wrong == 0 && steps.Count >= 7, wrong + " bad, " + first);
        string back = At("restored"); var was = Directory.GetFiles(copy, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Crypto.Hex(File.ReadAllBytes(f))); Vault.Restore(copy, back, null); Ok("Restoring leaves the backup unchanged", was.Count == Directory.GetFiles(copy, "*", SearchOption.AllDirectories).Length && was.All(f => Crypto.Hex(File.ReadAllBytes(f.Key)) == f.Value));
        using (var v = Vault.Open(back, Who, New)) Ok("The restored vault is complete, and the log says so", v.Restored && v.Verify(null).Count == 0 && v.Items.Count == 3 && Log(v).Any(e => e.Action == "Vault restored from a backup")); using (var v = Vault.Open(back, Who, New)) Ok("After that it is an ordinary vault", !v.Restored && Whole(v) == "", Whole(v));
        Ok("Restoring won't overwrite anything", Throws<IOException>(() => Vault.Restore(copy, dir, null))); Ok("Restoring needs a real backup", Throws<IOException>(() => Vault.Restore(At("restored-nothing"), At("restored2"), null))); int seen = 0; Ok("A restore can be stopped", Throws<OperationCanceledException>(() => Vault.Restore(copy, At("restored3"), (n, all) => Busy.Check(() => ++seen > 2)))); Ok("A stopped restore isn't mistaken for a vault", !Vault.Exists(At("restored3")));
        string key; using (var v = Vault.Create(At("stopped-first"), Who, Pass, out key)) { Study(v, "a", "P", "t"); v.Save(); string to = At("stopped-first-copy"); Ok("A first backup stopped at once can be started again", Throws<OperationCanceledException>(() => v.Backup(to, (n, all) => Busy.Check(() => true))) && v.Backup(to, null) == 1); }
    }

    static void ReleaseTests()
    {
        string dir = At("release"); CopyVault(Prepared(), dir); var v = Vault.Open(dir, Who, Pass); var item = v.Items[0]; int printed = 0; Ok("Printing works while the vault is open, and is logged first", LibraryPanel.Release(null, v, "Printed an image", item, () => { if (Log(v).Last().Action == "Printed an image" && Log(v).Last().Patient == "P1") printed++; }) && printed == 1);
        Ok("A printer that fails is reported and logged", !LibraryPanel.Release(null, v, "Printed an image", item, () => { throw new System.Drawing.Printing.InvalidPrinterException(new System.Drawing.Printing.PrinterSettings()); }) && Log(v).Last().Action.StartsWith("That did not finish"));
        using (new FileStream(Path.Combine(dir, "audit.dat"), FileMode.Open, FileAccess.Read, FileShare.Read)) Ok("Nothing is printed when it can't be logged", !LibraryPanelReleaseQuiet(v, () => printed++) && printed == 1);
        v.Dispose(); Ok("Nothing is printed or saved after the vault locks, even if the print window was already open", !LibraryPanel.Release(null, v, "Printed an image", item, () => printed++) && printed == 1);
    }
    static bool LibraryPanelReleaseQuiet(Vault v, Action act) { try { return LibraryPanel.Release(null, v, "Printed an image", null, act); } catch (IOException) { return false; } }

    // Writes a vault the way version 1.0 did
    static void MakeOld(string dir, string password, string recovery)
    {
        Directory.CreateDirectory(Path.Combine(dir, "files")); var master = SafeKey.Random(); SafeKey index = Crypto.SubKey(master, "index"), files = Crypto.SubKey(master, "files"), audit = Crypto.SubKey(master, "audit");
        Func<string, string, byte[]> wrap = (secret, slot) => { var head = KeyFile.Join(BitConverter.GetBytes(600000), Crypto.Random(32)); return KeyFile.Join(head, Crypto.SealKey(Crypto.Stretch(secret, head.Skip(4).ToArray(), 600000), master, KeyFile.Join(head, Encoding.ASCII.GetBytes(slot)))); };
        File.WriteAllBytes(Path.Combine(dir, "vault.key"), KeyFile.Join(Encoding.ASCII.GetBytes("DCMVAULT1"), wrap(password, "password"), wrap(Crypto.CleanRecoveryKey(recovery), "recovery")));
        var data = Encoding.ASCII.GetBytes("text a"); string id = Guid.NewGuid().ToString("N"); var key = SafeKey.Random(); var body = new byte[data.Length + 16]; var nonce = new byte[12]; nonce[11] = 1; Crypto.Seal(key, nonce, null, data, 0, data.Length, body, 0); File.WriteAllBytes(Path.Combine(dir, "files", id + ".bin"), KeyFile.Join(Encoding.ASCII.GetBytes("DVF1"), Crypto.SealKey(files, key, Encoding.ASCII.GetBytes(id)), body));
        var log = new MemoryStream(); var last = new byte[16]; int n = 0; foreach (var line in new[] { "Vault created", "Unlocked" }) { var box = Crypto.SealBox(audit, Encoding.UTF8.GetBytes("2026-12-01 10:00:00\twinuser\t" + line), KeyFile.Join(BitConverter.GetBytes(n++), last)); log.Write(BitConverter.GetBytes(box.Length), 0, 4); log.Write(box, 0, box.Length); last = box.Skip(box.Length - 16).ToArray(); } File.WriteAllBytes(Path.Combine(dir, "audit.dat"), log.ToArray());
        var m = new MemoryStream(); var w = new BinaryWriter(m, Encoding.UTF8); w.Write(1); w.Write(n); w.Write(last); w.Write(1); string hash; using (var sha = SHA256.Create()) hash = Crypto.Hex(sha.ComputeHash(data));
        foreach (var s in new[] { id, "a", hash, "P1", "MADE-UP", "", "", "1.2.3", "2026-01-02", "", "CT HEAD", "", "", "", "DOC", "", "", "2026-12-01 10:00", "", "" }) w.Write(s); for (int i = 0; i < 5; i++) w.Write(0); w.Write((long)data.Length); w.Write(false); w.Write(1); w.Write("note:x"); w.Write("my note"); w.Flush(); File.WriteAllBytes(Path.Combine(dir, "index.dat"), Crypto.SealBox(index, m.ToArray(), Encoding.ASCII.GetBytes("index")));
    }

    static void UpgradeTests()
    {
        string old = At("old-base"), recovery = Crypto.NewRecoveryKey(), key; MakeOld(old, Pass, recovery); string dir = At("old-a"), other = At("old-b"); CopyVault(old, dir); CopyVault(old, other); Func<Vault, string> check = v => v.Items.Count == 1 && Text(v, "a") == "text a" && v.Get("note:x") == "my note" && v.Verify(null).Count == 0 && Log(v).Any(e => e.Action == "Vault created" && e.Windows == "winuser") ? v.Warning : "incomplete " + v.Warning;
        Ok("A version 1.0 vault is recognized", Vault.NeedsUpgrade(dir)); Ok("A wrong password doesn't upgrade it", Throws<TamperedException>(() => Vault.Upgrade(dir, Who, Pass + "x", out key)) && Vault.NeedsUpgrade(dir)); using (var v = Vault.Upgrade(dir, Who, Pass, out key)) Ok("Upgrading keeps files, notes and the log", check(v) == "" && v.IsAdmin, check(v)); using (var v = Vault.Open(dir, Who, Pass)) Ok("Then it opens with a name", check(v) == "", check(v)); Ok("The old recovery key stops working", Throws<TamperedException>(() => Vault.Recover(dir, recovery, Who, New, out key)));
        File.Copy(Path.Combine(old, "vault.key"), Path.Combine(dir, "vault.key"), true); Ok("An old vault.key can't open the upgraded vault", Throws<TamperedException>(() => Vault.Upgrade(dir, Who, Pass, out key))); using (var v = Vault.Recover(other, recovery, Who, New, out key)) Ok("The recovery key can upgrade it too", check(v) == "", check(v));
        var steps = new List<string>(); int bad = 0; string first = ""; string probe = At("old-probe"); CopyVault(old, probe); Vault.Halt = n => steps.Add(n); using (Vault.Upgrade(probe, Who, Pass, out key)) { } Vault.Halt = null;
        Each(steps.Count, s => { string made; string d = At("old-crash-" + s), why = ""; CopyVault(old, d); int at = 0; Vault.Halt = n => { if (at++ == s) throw new Crash(); }; try { Vault.Upgrade(d, Who, Pass, out made).Dispose(); } catch (Crash) { } finally { Vault.Halt = null; } try { using (var v = Vault.NeedsUpgrade(d) ? Vault.Upgrade(d, Who, Pass, out made) : Vault.Open(d, Who, Pass)) why = check(v); } catch (Exception e) { why = e.GetType().Name + " " + e.Message; } if (why != "") lock (steps) { bad++; if (first == "") first = steps[s] + ": " + why; } });
        Ok("A crash at any of " + steps.Count + " steps of the upgrade loses nothing", bad == 0 && steps.Count >= 6, bad + " bad, " + first);
    }

    // The same through the windows
    static void PeopleUi(string dir)
    {
        During(() => { using (var w = new PeopleWindow(form.Vault)) w.ShowDialog(form); }, f => { Shoot("people", f); f.Close(); return true; });
        During(() => { using (var w = new LogWindow(form.Vault)) w.ShowDialog(form); }, f => { var w = (LogWindow)f; int all = w.List.Items.Count; w.Search.Text = "prior"; int some = w.List.Items.Count; w.Search.Text = ""; Click(w, "Mark as reviewed"); Ok("The log can be searched and marked as reviewed", some > 0 && some < all && form.Vault.Get("log:reviewed").Contains(Who)); Shoot("activity-log", f); f.Close(); return true; });
        var log = Log(form.Vault); Ok("The viewer logged the study, the older study, measurements and the key image", log.Any(e => e.Action == "Opened study" && e.Patient == Samples.Id) && log.Any(e => e.Action.StartsWith("Older study listed") && e.Study.Contains("PRIOR")) && log.Any(e => e.Action.StartsWith("Measurements changed on image") && e.Patient == Samples.Id) && log.Any(e => e.Action.StartsWith("Key image marked") && e.Patient == Samples.Id));
        Ok("Wrong passwords from the lock screen were logged", log.Count(e => e.Action.StartsWith("FAILED")) >= 6, log.Count(e => e.Action.StartsWith("FAILED")).ToString()); Ok("The library reminds about backups", All(form.Page).OfType<Label>().Any(l => l.Text.StartsWith("Not backed up yet")));
        form.Vault.AddPerson(Second, Temp, false); form.Lock(""); var gate = (LockPanel)form.Page; Ok("With two people the last one is suggested", gate.NameBox.Text == Who); gate.NameBox.Text = Second; gate.First.Text = Temp; gate.Go(); Ok("A temporary password opens nothing until a new one is chosen", form.Vault == null && gate.Second != null && gate.NameBox == null); Shoot("choose-own", form);
        gate.First.Text = gate.Second.Text = New; gate.Go(); Ok("Then the vault opens for that person", form.Vault != null && form.Vault.Me.Name == Second && !form.Vault.IsAdmin); if (form.Vault == null) return; Ok("A standard user has no Delete button", !All(form.Page).OfType<Button>().Any(b => b.Text == "Delete")); During(() => Click(form.Page, "Vault settings"), f => { Ok("Or people, log and recovery key in the settings", !All(f).OfType<Button>().Any(b => b.Text.StartsWith("People") || b.Text.StartsWith("Activity") || b.Text.StartsWith("Replace"))); Shoot("settings-standard", f); return Press("Close")(f); });
        form.Lock(""); gate = (LockPanel)form.Page; Click(gate, "Use the recovery key"); Shoot("recovery", form); string back = Path.Combine(work, "ui-restored"), copy = Path.Combine(work, "ui-copy"); using (var v = Vault.Open(dir, Who, Pass)) v.Backup(copy, null); Click(gate, "Back"); gate.RestoreFrom(copy, back); Ok("A backup is restored from the lock screen", gate.Folder == back && gate.Message.Contains("copied and compared"), gate.Message);
        gate.NameBox.Text = Who; gate.First.Text = Pass; During(() => gate.Go(), f => { Ok("The restored files are checked at once", f.Text == "Check finished" && All(f).OfType<TextBox>().First().Text.Contains("complete and unchanged")); return Press("OK")(f); }); Ok("And the restored vault is open", form.Vault != null && form.Vault.Folder == back);
    }
}
