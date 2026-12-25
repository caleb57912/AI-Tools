using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// All encryption goes through Windows' own cryptography library (CNG). Nothing here is home-made.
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

    static readonly IntPtr Aes = Open("AES", 0), Sha512Hmac = Open("SHA512", 8);
    static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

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

    public static byte[] Random(int size) { var b = new byte[size]; Rng.GetBytes(b); return b; }

    public static void Wipe(byte[] data) { if (data != null) Array.Clear(data, 0, data.Length); }

    // AES-256-GCM. Output is written at outAt and is followed by the 16-byte tag.
    public static void Seal(byte[] key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt)
    {
        Run(true, key, nonce, aad, input, at, size, output, outAt, output, outAt + size);
    }

    // Input is ciphertext followed by its tag. Throws if a single bit was changed.
    public static void Open(byte[] key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt)
    {
        Run(false, key, nonce, aad, input, at, size, output, outAt, input, at + size);
    }

    static void Run(bool seal, byte[] key, byte[] nonce, byte[] aad, byte[] input, int at, int size, byte[] output, int outAt, byte[] tag, int tagAt)
    {
        if (key == null || key.Length != KeySize || nonce.Length != NonceSize) throw new CryptographicException("Bad key or nonce size.");
        if (size < 0 || at < 0 || outAt < 0 || at > input.Length - size || outAt > output.Length - size || tagAt > tag.Length - TagSize) throw new CryptographicException("Bad buffer size.");
        if (aad == null) aad = new byte[0];
        IntPtr handle;
        fixed (byte* k = key) Check(BCryptGenerateSymmetricKey(Aes, out handle, IntPtr.Zero, 0, k, KeySize, 0));
        try
        {
            fixed (byte* n = nonce, a = aad, i = input, o = output, t = tag)
            {
                var info = new AuthInfo();
                info.cbSize = Marshal.SizeOf(typeof(AuthInfo)); info.dwInfoVersion = 1;
                info.pbNonce = n; info.cbNonce = NonceSize;
                info.pbAuthData = a; info.cbAuthData = aad.Length;
                info.pbTag = t + tagAt; info.cbTag = TagSize;
                int done;
                int status = seal
                    ? BCryptEncrypt(handle, i + at, size, ref info, IntPtr.Zero, 0, o + outAt, size, out done, 0)
                    : BCryptDecrypt(handle, i + at, size, ref info, IntPtr.Zero, 0, o + outAt, size, out done, 0);
                if (status == unchecked((int)0xC000A002)) throw new TamperedException();
                Check(status);
            }
        }
        finally { BCryptDestroyKey(handle); }
    }

    // nonce + ciphertext + tag, with a fresh random nonce
    public static byte[] SealBox(byte[] key, byte[] plain, byte[] aad)
    {
        var nonce = Random(NonceSize);
        var box = new byte[NonceSize + plain.Length + TagSize];
        Buffer.BlockCopy(nonce, 0, box, 0, NonceSize);
        Seal(key, nonce, aad, plain, 0, plain.Length, box, NonceSize);
        return box;
    }

    public static byte[] OpenBox(byte[] key, byte[] box, byte[] aad)
    {
        if (box.Length < NonceSize + TagSize) throw new TamperedException();
        var nonce = new byte[NonceSize];
        Buffer.BlockCopy(box, 0, nonce, 0, NonceSize);
        var plain = new byte[box.Length - NonceSize - TagSize];
        Open(key, nonce, aad, box, NonceSize, plain.Length, plain, 0);
        return plain;
    }

    // PBKDF2 with HMAC-SHA-512: makes every password guess slow
    public static byte[] Stretch(string secret, byte[] salt, int iterations)
    {
        var bytes = Encoding.UTF8.GetBytes(secret.Normalize(NormalizationForm.FormKC));
        var key = new byte[KeySize];
        try
        {
            fixed (byte* p = bytes, s = salt, k = key) Check(BCryptDeriveKeyPBKDF2(Sha512Hmac, p, bytes.Length, s, salt.Length, (ulong)iterations, k, KeySize, 0));
            return key;
        }
        finally { Wipe(bytes); }
    }

    // Separate key for each purpose
    public static byte[] SubKey(byte[] master, string purpose)
    {
        using (var mac = new HMACSHA256(master)) return mac.ComputeHash(Encoding.UTF8.GetBytes("DICOM Vault v1 " + purpose));
    }

    // ---- Key pairs (ECDH P-384). Something sealed to the public half can only be opened with the private half. ----

    public static void NewPair(out byte[] own, out byte[] open)
    {
        using (var k = CngKey.Create(CngAlgorithm.ECDiffieHellmanP384, null, new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport })) { own = k.Export(CngKeyBlobFormat.EccPrivateBlob); open = k.Export(CngKeyBlobFormat.EccPublicBlob); }
    }

    // The shared secret goes in as well, so breaking the key pair alone is not enough
    static byte[] Agree(CngKey own, byte[] other, byte[] shared, byte[] context)
    {
        using (var them = CngKey.Import(other, CngKeyBlobFormat.EccPublicBlob))
        using (var dh = new ECDiffieHellmanCng(own) { KeyDerivationFunction = ECDiffieHellmanKeyDerivationFunction.Hash, HashAlgorithm = CngAlgorithm.Sha256, SecretPrepend = shared, SecretAppend = context }) return dh.DeriveKeyMaterial(them);
    }

    public static byte[] SealTo(byte[] open, byte[] shared, byte[] plain, byte[] aad)
    {
        byte[] once, onceOpen; NewPair(out once, out onceOpen);
        using (var k = CngKey.Import(once, CngKeyBlobFormat.EccPrivateBlob))
        {
            var key = Agree(k, open, shared, KeyFile.Join(aad, onceOpen, open));
            try { return KeyFile.Join(BitConverter.GetBytes(onceOpen.Length), onceOpen, SealBox(key, plain, aad)); } finally { Wipe(key); Wipe(once); }
        }
    }

    public static byte[] OpenWith(byte[] own, byte[] shared, byte[] data, byte[] aad)
    {
        int n = data.Length < 4 ? -1 : BitConverter.ToInt32(data, 0); if (n < 8 || n > data.Length - 4) throw new TamperedException();
        var onceOpen = new byte[n]; Buffer.BlockCopy(data, 4, onceOpen, 0, n); var box = new byte[data.Length - 4 - n]; Buffer.BlockCopy(data, 4 + n, box, 0, box.Length); byte[] key;
        try { using (var k = CngKey.Import(own, CngKeyBlobFormat.EccPrivateBlob)) key = Agree(k, onceOpen, shared, KeyFile.Join(aad, onceOpen, k.Export(CngKeyBlobFormat.EccPublicBlob))); }
        catch (TamperedException) { throw; } catch (Exception e) { if (!(e is CryptographicException || e is ArgumentException)) throw; throw new TamperedException(); }
        try { return OpenBox(key, box, aad); } finally { Wipe(key); }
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
