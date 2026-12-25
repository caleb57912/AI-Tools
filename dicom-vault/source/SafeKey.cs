using System;
using System.IO;
using System.Runtime.InteropServices;

// A key that is kept scrambled in memory by Windows, outside the memory that .NET moves around and copies.
// It is only readable in a short-lived copy, at the moment it is used, and that copy is wiped straight after.
// This helps against memory that ends up in a crash report, the page file or another program's hands by accident.
// It can't stop malware that runs as the same Windows user while the vault is open.
sealed unsafe class SafeKey : IDisposable
{
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptProtectMemory(byte* data, int size, int flags);
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptUnprotectMemory(byte* data, int size, int flags);
    const int Block = 16;   // Windows scrambles whole blocks of 16 bytes

    byte* held; public readonly int Size; int Room { get { return (Size + Block - 1) / Block * Block; } }

    SafeKey(int size)
    {
        if (size < 1 || size > 1 << 16) throw new TamperedException();
        Size = size; held = (byte*)Marshal.AllocHGlobal(Room); for (int n = 0; n < Room; n++) held[n] = 0;
    }
    ~SafeKey() { Free(); }
    public void Dispose() { Free(); GC.SuppressFinalize(this); }
    void Free() { lock (this) { if (held == null) return; Crypto.Wipe(held, Room); Marshal.FreeHGlobal((IntPtr)held); held = null; } }

    SafeKey Scramble() { if (!CryptProtectMemory(held, Room, 0)) { Free(); throw new IOException("Windows could not protect a key in memory."); } return this; }

    public static SafeKey From(byte* plain, int size) { var k = new SafeKey(size); for (int n = 0; n < size; n++) k.held[n] = plain[n]; return k.Scramble(); }

    // Takes the key over: the array it came from is wiped
    public static SafeKey From(byte[] plain) { try { fixed (byte* p = plain) return From(p, plain.Length); } finally { Crypto.Wipe(plain); } }

    public static SafeKey Random() { var k = new SafeKey(Crypto.KeySize); Crypto.Random(k.held, k.Size); return k.Scramble(); }

    public SafeKey Copy() { var k = new SafeKey(Size); lock (this) { Open(); for (int n = 0; n < Room; n++) k.held[n] = held[n]; } return k; }

    void Open() { if (held == null) throw new ObjectDisposedException("Key"); }

    // Puts the readable key in the caller's own memory, which the caller wipes. The held copy stays scrambled.
    public void CopyTo(byte* target, int room)
    {
        if (room != Room) throw new ArgumentException("room");
        lock (this) { Open(); for (int n = 0; n < Room; n++) target[n] = held[n]; }
        if (!CryptUnprotectMemory(target, Room, 0)) { Crypto.Wipe(target, Room); throw new IOException("Windows could not read a protected key."); }
    }

    // For the few places that need an array. It can't be moved, so no other copy is left behind, and it is wiped afterwards.
    public T Use<T>(Func<byte[], T> act)
    {
        var plain = new byte[Size]; var pin = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try
        {
            byte* open = stackalloc byte[Room];
            try { CopyTo(open, Room); for (int n = 0; n < Size; n++) plain[n] = open[n]; } finally { Crypto.Wipe(open, Room); }
            return act(plain);
        }
        finally { Crypto.Wipe(plain); pin.Free(); }
    }
    public void Use(Action<byte[]> act) { Use(b => { act(b); return 0; }); }

    public bool Same(SafeKey other)
    {
        if (other.Size != Size) return false;
        return Use(a => other.Use(b => { int differ = 0; for (int n = 0; n < a.Length; n++) differ |= a[n] ^ b[n]; return differ == 0; }));
    }
}

// Memory for lists that hold keys. A normal MemoryStream leaves old copies behind when it grows; this one wipes them.
class WipedStream : MemoryStream
{
    GCHandle pin;
    public override int Capacity
    {
        get { return base.Capacity; }
        set
        {
            var old = GetBuffer(); base.Capacity = value; var now = GetBuffer(); if (now == old) return;
            var next = GCHandle.Alloc(now, GCHandleType.Pinned); Crypto.Wipe(old); if (pin.IsAllocated) pin.Free(); pin = next;
        }
    }
    protected override void Dispose(bool disposing) { if (disposing && pin.IsAllocated) { Crypto.Wipe(GetBuffer()); pin.Free(); } base.Dispose(disposing); }
}
