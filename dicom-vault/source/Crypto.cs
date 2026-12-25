using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// All encryption, hashing and random numbers come from Windows' own cryptography library (CNG). Nothing here is home-made.
static unsafe class Crypto
{
    public const int KeySize = 32, NonceSize = 12, TagSize = 16;

    [StructLayout(LayoutKind.Sequential)]
    struct AuthInfo
    {
        public int cbSize, dwInfoVersion;
        public byte* pbNonce; public int cbNonce;
        public byte* pbAuthData; public int cbAuthData;
        public byte* pbTag; public int cbTag;
        public byte* pbMacContext; public int cbMacContext;
        public int cbAAD; public long cbData; public int dwFlags;
    }

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr alg, string id, string provider, int flags);
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptSetProperty(IntPtr obj, string name, string value, int size, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptGenerateSymmetricKey(IntPtr alg, out IntPtr key, IntPtr obj, int objSize, byte* secret, int secretSize, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDestroyKey(IntPtr key);
    [DllImport("bcrypt.dll")] static extern int BCryptEncrypt(IntPtr key, byte* input, int inputSize, ref AuthInfo info, IntPtr iv, int ivSize, byte* output, int outputSize, out int done, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDecrypt(IntPtr key, byte* input, int inputSize, ref AuthInfo info, IntPtr iv, int ivSize, byte* output, int outputSize, out int done, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr prf, byte* password, int passwordSize, byte* salt, int saltSize, ulong iterations, byte* output, int outputSize, int flags);

    [DllImport("bcrypt.dll")] static extern int BCryptCreateHash(IntPtr alg, out IntPtr hash, IntPtr obj, int objSize, byte* secret, int secretSize, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptHashData(IntPtr hash, byte* data, int size, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptFinishHash(IntPtr hash, byte* output, int size, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDestroyHash(IntPtr hash);
    [DllImport("bcrypt.dll")] static extern int BCryptGenRandom(IntPtr alg, byte* output, int size, int flags);

    [DllImport("bcrypt.dll")] static extern int BCryptGenerateKeyPair(IntPtr alg, out IntPtr key, int bits, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptFinalizeKeyPair(IntPtr key, int flags);
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptExportKey(IntPtr key, IntPtr with, string type, byte* output, int outputSize, out int done, int flags);
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptImportKeyPair(IntPtr alg, IntPtr with, string type, out IntPtr key, byte* input, int inputSize, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptSecretAgreement(IntPtr own, IntPtr other, out IntPtr agreed, int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDestroySecret(IntPtr agreed);
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptDeriveKey(IntPtr agreed, string method, Parts* parts, byte* output, int outputSize, out int done, int flags);

    [StructLayout(LayoutKind.Sequential)] struct Part { public int Size, Type; public void* Data; }
    [StructLayout(LayoutKind.Sequential)] struct Parts { public int Version, Count; public Part* All; }

    static readonly IntPtr Ecdh = Open("ECDH_P384", 0), Aes = Open("AES", 0), Sha512Hmac = Open("SHA512", 8), Sha256Hmac = Open("SHA256", 8);

    static IntPtr Open(string id, int flags)
    {
        IntPtr alg;
        Check(BCryptOpenAlgorithmProvider(out alg, id, null, flags));
        if (id == "AES") Check(BCryptSetProperty(alg, "ChainingMode", "ChainingModeGCM", ("ChainingModeGCM".Length + 1) * 2, 0));
        return alg;
    }

    static void Check(int status)
    {
        if (status != 0) throw new CryptographicException("Windows cryptography error 0x" + status.ToString("X8"));
    }

    public static byte[] Random(int size) { var b = new byte[size]; fixed (byte* p = b) Random(p, size); return b; }
    public static void Random(byte* to, int size) { Check(BCryptGenRandom(IntPtr.Zero, to, size, 2)); }   // 2 = the random numbers Windows itself uses

    public static void Wipe(byte[] data) { if (data != null) Array.Clear(data, 0, data.Length); }
    public static void Wipe(byte* data, int size) { for (int n = 0; n < size; n++) System.Threading.Volatile.Write(ref data[n], 0); }   // never skipped by the compiler

    // AES-256-GCM. Output is written at outAt and is followed by the 16-byte tag.
    public static void Seal(SafeKey key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt)
    {
        Run(true, key, nonce, aad, input, at, size, output, outAt, output, outAt + size);
    }

    // Input is ciphertext followed by its tag. Throws if a single bit was changed.
    public static void Open(SafeKey key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt)
    {
        Run(false, key, nonce, aad, input, at, size, output, outAt, input, at + size);
    }

    static void Run(bool seal, SafeKey key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt, byte[] tag, int tagAt)
    {
        if (nonce.Length != NonceSize) throw new CryptographicException("Bad nonce size.");
        if (size < 0 || at < 0 || outAt < 0 || at > input.Length - size || outAt > output.Length - size || tagAt > tag.Length - TagSize) throw new CryptographicException("Bad buffer size.");
        fixed (byte* n = nonce, i = input, o = output, t = tag) Run(seal, key, n, aad, i + at, size, o + outAt, t + tagAt);
    }

    static void Run(bool seal, SafeKey key, byte* nonce, byte[] aad, byte* input, int size, byte* output, byte* tag)
    {
        if (key == null || key.Size != KeySize) throw new CryptographicException("Bad key size.");
        if (aad == null) aad = new byte[0];
        IntPtr handle; byte* k = stackalloc byte[KeySize];
        try { key.CopyTo(k, KeySize); Check(BCryptGenerateSymmetricKey(Aes, out handle, IntPtr.Zero, 0, k, KeySize, 0)); } finally { Wipe(k, KeySize); }
        try
        {
            fixed (byte* a = aad)
            {
                var info = new AuthInfo();
                info.cbSize = Marshal.SizeOf(typeof(AuthInfo)); info.dwInfoVersion = 1;
                info.pbNonce = nonce; info.cbNonce = NonceSize;
                info.pbAuthData = a; info.cbAuthData = aad.Length;
                info.pbTag = tag; info.cbTag = TagSize;
                int done;
                int status = seal
                    ? BCryptEncrypt(handle, input, size, ref info, IntPtr.Zero, 0, output, size, out done, 0)
                    : BCryptDecrypt(handle, input, size, ref info, IntPtr.Zero, 0, output, size, out done, 0);
                if (status == unchecked((int)0xC000A002)) throw new TamperedException();
                Check(status);
            }
        }
        finally { BCryptDestroyKey(handle); }
    }

    // nonce + ciphertext + tag, with a fresh random nonce
    public static byte[] SealBox(SafeKey key, byte[] plain, byte[] aad) { return SealBox(key, plain, plain.Length, aad); }
    public static byte[] SealBox(SafeKey key, byte[] plain, int size, byte[] aad)
    {
        var nonce = Random(NonceSize);
        var box = new byte[NonceSize + size + TagSize];
        Buffer.BlockCopy(nonce, 0, box, 0, NonceSize);
        Seal(key, nonce, aad, plain, 0, size, box, NonceSize);
        return box;
    }

    public static byte[] OpenBox(SafeKey key, byte[] box, byte[] aad)
    {
        if (box.Length < NonceSize + TagSize) throw new TamperedException();
        var nonce = new byte[NonceSize];
        Buffer.BlockCopy(box, 0, nonce, 0, NonceSize);
        var plain = new byte[box.Length - NonceSize - TagSize];
        Open(key, nonce, aad, box, NonceSize, plain.Length, plain, 0);
        return plain;
    }

    // For contents that hold keys: the readable copy can't be moved while it is used, and is wiped afterwards
    public static T OpenBox<T>(SafeKey key, byte[] box, byte[] aad, Func<byte[], T> use)
    {
        if (box.Length < NonceSize + TagSize) throw new TamperedException();
        var plain = new byte[box.Length - NonceSize - TagSize]; var pin = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try { fixed (byte* b = box, o = plain) Run(false, key, b, aad, b + NonceSize, plain.Length, o, b + NonceSize + plain.Length); return use(plain); }
        finally { Wipe(plain); pin.Free(); }
    }

    // The same for a single key, which is never in .NET's memory at all
    public static byte[] SealKey(SafeKey with, SafeKey key, byte[] aad)
    {
        var box = new byte[NonceSize + KeySize + TagSize]; byte* k = stackalloc byte[KeySize];
        fixed (byte* b = box) { Random(b, NonceSize); try { key.CopyTo(k, KeySize); Run(true, with, b, aad, k, KeySize, b + NonceSize, b + NonceSize + KeySize); } finally { Wipe(k, KeySize); } }
        return box;
    }

    public static SafeKey OpenKey(SafeKey with, byte[] data, int at, byte[] aad)
    {
        if (at < 0 || data.Length - at != NonceSize + KeySize + TagSize) throw new TamperedException();
        byte* k = stackalloc byte[KeySize];
        fixed (byte* b = &data[at]) try { Run(false, with, b, aad, b + NonceSize, KeySize, k, b + NonceSize + KeySize); return SafeKey.From(k, KeySize); } finally { Wipe(k, KeySize); }
    }

    // PBKDF2 with HMAC-SHA-512: makes every password guess slow
    public static SafeKey Stretch(string secret, byte[] salt, int iterations)
    {
        var bytes = Encoding.UTF8.GetBytes(secret.Normalize(NormalizationForm.FormKC));
        byte* k = stackalloc byte[KeySize];
        try
        {
            fixed (byte* p = bytes, s = salt) Check(BCryptDeriveKeyPBKDF2(Sha512Hmac, p, bytes.Length, s, salt.Length, (ulong)iterations, k, KeySize, 0));
            return SafeKey.From(k, KeySize);
        }
        finally { Wipe(bytes); Wipe(k, KeySize); }
    }

    // Separate key for each purpose
    public static SafeKey SubKey(SafeKey master, string purpose)
    {
        byte* m = stackalloc byte[KeySize], k = stackalloc byte[KeySize];
        try { master.CopyTo(m, KeySize); Mac(m, KeySize, Encoding.UTF8.GetBytes("DICOM Vault v1 " + purpose), k); return SafeKey.From(k, KeySize); } finally { Wipe(m, KeySize); Wipe(k, KeySize); }
    }

    // HMAC-SHA-256
    static void Mac(byte* key, int size, byte[] data, byte* output)
    {
        IntPtr h; Check(BCryptCreateHash(Sha256Hmac, out h, IntPtr.Zero, 0, key, size, 0));
        try { fixed (byte* d = data) Check(BCryptHashData(h, d, data.Length, 0)); Check(BCryptFinishHash(h, output, 32, 0)); } finally { BCryptDestroyHash(h); }
    }
    public static byte[] Mac(byte[] key, byte[] data) { var o = new byte[32]; fixed (byte* k = key, p = o) Mac(k, key.Length, data, p); return o; }

    public static SHA256 Sha256() { return new SHA256Cng(); }
    public static string Fingerprint(byte[] data) { using (var sha = Sha256()) return Hex(sha.ComputeHash(data)); }

    // ---- Key pairs (ECDH P-384). Something sealed to the public half can only be opened with the private half. ----

    // This calls Windows directly instead of through .NET, because .NET's version leaves readable copies of the secrets in memory.

    const int PublicSize = 8 + 48 * 2, PrivateSize = 8 + 48 * 3, PrivateRoom = (PrivateSize + 15) / 16 * 16;

    static byte[] PublicOf(IntPtr key) { var open = new byte[PublicSize]; int done; fixed (byte* o = open) Check(BCryptExportKey(key, IntPtr.Zero, "ECCPUBLICBLOB", o, PublicSize, out done, 0)); return open; }

    public static void NewPair(out SafeKey own, out byte[] open)
    {
        IntPtr key; Check(BCryptGenerateKeyPair(Ecdh, out key, 384, 0)); byte* p = stackalloc byte[PrivateRoom];
        try { int done; Check(BCryptFinalizeKeyPair(key, 0)); Check(BCryptExportKey(key, IntPtr.Zero, "ECCPRIVATEBLOB", p, PrivateSize, out done, 0)); own = SafeKey.From(p, PrivateSize); open = PublicOf(key); } finally { Wipe(p, PrivateRoom); BCryptDestroyKey(key); }
    }

    // SHA-256 of the shared secret, what the two key pairs agree on, and the context: context, one-time public key, public key.
    // The shared secret goes in as well, so breaking the key pair alone is not enough. Failed sign-ins are recorded without one.
    static SafeKey Agree(SafeKey own, byte[] other, SafeKey shared, Func<byte[], byte[]> context)
    {
        if (own.Size != PrivateSize || other.Length != PublicSize || (shared != null && shared.Size != KeySize)) throw new TamperedException();
        IntPtr mine = IntPtr.Zero, theirs = IntPtr.Zero, agreed = IntPtr.Zero; byte* p = stackalloc byte[PrivateRoom], k = stackalloc byte[KeySize], first = stackalloc byte[KeySize];
        try
        {
            own.CopyTo(p, PrivateRoom); Check(BCryptImportKeyPair(Ecdh, IntPtr.Zero, "ECCPRIVATEBLOB", out mine, p, PrivateSize, 0)); Wipe(p, PrivateRoom);
            fixed (byte* o = other) Check(BCryptImportKeyPair(Ecdh, IntPtr.Zero, "ECCPUBLICBLOB", out theirs, o, PublicSize, 0));
            Check(BCryptSecretAgreement(mine, theirs, out agreed, 0)); if (shared != null) shared.CopyTo(first, KeySize);
            var about = context(PublicOf(mine)); fixed (byte* c = about) fixed (char* hash = "SHA256")
            {
                Part* all = stackalloc Part[3]; var parts = new Parts { Count = 3, All = all }; int done;
                all[0].Type = 0; all[0].Data = hash; all[0].Size = 14; all[1].Type = 1; all[1].Data = first; all[1].Size = shared == null ? 0 : KeySize; all[2].Type = 2; all[2].Data = c; all[2].Size = about.Length;
                Check(BCryptDeriveKey(agreed, "HASH", &parts, k, KeySize, out done, 0));
            }
            return SafeKey.From(k, KeySize);
        }
        finally { Wipe(p, PrivateRoom); Wipe(k, KeySize); Wipe(first, KeySize); if (agreed != IntPtr.Zero) BCryptDestroySecret(agreed); if (theirs != IntPtr.Zero) BCryptDestroyKey(theirs); if (mine != IntPtr.Zero) BCryptDestroyKey(mine); }
    }

    public static byte[] SealTo(byte[] open, SafeKey shared, byte[] plain, byte[] aad)
    {
        SafeKey once; byte[] onceOpen; NewPair(out once, out onceOpen);
        using (once) using (var key = Agree(once, open, shared, mine => KeyFile.Join(aad, onceOpen, open)))
            return KeyFile.Join(BitConverter.GetBytes(onceOpen.Length), onceOpen, SealBox(key, plain, aad));
    }

    public static T OpenWith<T>(SafeKey own, SafeKey shared, byte[] data, byte[] aad, Func<byte[], T> use)
    {
        int n = data.Length < 4 ? -1 : BitConverter.ToInt32(data, 0); if (n < 8 || n > data.Length - 4) throw new TamperedException();
        byte[] onceOpen = KeyFile.Part(data, 4, n), box = KeyFile.Part(data, 4 + n, data.Length - 4 - n); SafeKey key;
        try { key = Agree(own, onceOpen, shared, mine => KeyFile.Join(aad, onceOpen, mine)); } catch (CryptographicException) { throw new TamperedException(); }
        using (key) return OpenBox(key, box, aad, use);
    }

    public static string Hex(byte[] data)
    {
        var text = new StringBuilder(data.Length * 2);
        foreach (var b in data) text.Append(b.ToString("x2"));
        return text.ToString();
    }

    const string Base32 = "ABCDEFGHJKMNPQRSTVWXYZ0123456789";   // no I, L, O or U, so it is hard to misread

    // 160 random bits, written as 8 groups of 4
    public static string NewRecoveryKey()
    {
        var bytes = Random(20);
        var text = new StringBuilder();
        int bits = 0, value = 0;
        foreach (var b in bytes)
        {
            value = (value << 8) | b; bits += 8;
            while (bits >= 5)
            {
                if (text.Length % 5 == 4) text.Append('-');
                text.Append(Base32[(value >> (bits - 5)) & 31]); bits -= 5;
            }
            value &= (1 << bits) - 1;
        }
        Wipe(bytes);
        return text.ToString();
    }

    public static string CleanRecoveryKey(string typed)
    {
        var text = new StringBuilder();
        foreach (char c in typed.ToUpperInvariant())
        {
            char d = c == 'O' ? '0' : c == 'I' || c == 'L' ? '1' : c;
            if (Base32.IndexOf(d) >= 0) text.Append(d);
        }
        return text.ToString();
    }
}

class TamperedException : Exception
{
    public TamperedException() : base("The data was changed or damaged, or the password is wrong.") { }
    public TamperedException(string message) : base(message) { }
}
