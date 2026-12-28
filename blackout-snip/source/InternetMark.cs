using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

// Windows marks files that came from email or the web, and Office opens those in Protected View.
// A clean copy is a new file, so the mark has to be put on it again.
static class InternetMark
{
    // ===================== VARIABLES =====================
    // Only the zone is written. The original mark can also hold the private address the file came from.
    const string Mark = "[ZoneTransfer]\r\nZoneId=3\r\n";
    // =====================================================

    public static bool IsOn(string path)
    {
        using (var stream = Open(path, FileAccess.Read, 3))
        {
            if (stream == null) return false;
            using (var reader = new StreamReader(stream)) return Regex.IsMatch(reader.ReadToEnd(), @"^\s*ZoneId\s*=\s*[34]\b", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        }
    }

    // Some drives, such as many USB sticks, can't hold the mark. The copy is still saved there.
    public static void Add(string path)
    {
        using (var stream = Open(path, FileAccess.Write, 2))
            if (stream != null) stream.Write(Encoding.ASCII.GetBytes(Mark), 0, Mark.Length);
    }

    // .NET refuses names with a colon in them, so ask Windows directly. 3 opens a file that exists, 2 makes a new one.
    static FileStream Open(string path, FileAccess access, uint how)
    {
        const uint Read = 0x80000000, Write = 0x40000000, ShareRead = 1;
        try
        {
            string full = Path.GetFullPath(path), name = full.StartsWith(@"\\") ? full : @"\\?\" + full;
            var handle = CreateFile(name + ":Zone.Identifier", access == FileAccess.Read ? Read : Write, ShareRead, IntPtr.Zero, how, 0, IntPtr.Zero);
            return handle.IsInvalid ? null : new FileStream(handle, access);
        }
        catch (TypeLoadException) { return null; } // Not on Windows, as when the tests run elsewhere
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
}
