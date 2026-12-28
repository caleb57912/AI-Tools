using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

// One opened file: what is hiding in it, how it looks, and how to write a clean copy
abstract class ScrubFile : IDisposable
{
    // ===================== VARIABLES =====================
    public const string CleanSuffix = "-clean";
    const long LargestInMemory = 500L * 1024 * 1024;
    public const string OpenFilter = "Supported files|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.heic;*.heif;*.avif;*.pdf;*.docx;*.xlsx;*.pptx;*.mp4;*.m4v;*.mov;*.m4a;*.mp3;*.wav;*.flac|All files|*.*";
    const string Supported = "Supported: JPG, PNG, GIF, BMP, TIFF, WebP, HEIC, AVIF, PDF, DOCX, XLSX, PPTX, MP4, MOV, M4A, MP3, WAV and FLAC.";
    // =====================================================

    readonly Dictionary<int, List<Action<Picture>>> edits = new Dictionary<int, List<Action<Picture>>>();
    Picture page;
    int pageNumber = -1;

    // Noted when the file is opened, because the original can be gone by the time the copy is saved
    bool fromInternet;

    public string SourcePath { get; private set; }
    public string Name { get; protected set; }
    public string State = "";

    // Things that will be removed, and things the user has to look at
    public readonly List<string> Found = new List<string>();
    public readonly List<string> Warnings = new List<string>();

    public abstract string CleanExtension { get; }
    public virtual int PageCount => 0;
    protected virtual Picture LoadPage(int number) => throw new NotSupportedException();
    protected abstract void Write(string path, Action<string> progress, CancellationToken cancel);
    protected abstract string FindProblem(string path);

    // Pick the right reader from the file's contents, not its name
    public static ScrubFile Open(string path)
    {
        var start = new byte[16];
        int count;
        using (var stream = File.OpenRead(path)) count = stream.Read(start, 0, start.Length);
        if (count == 0) throw new InvalidDataException("The file is empty.");
        string text = Encoding.GetEncoding(28591).GetString(start);
        string extension = Path.GetExtension(path).ToLowerInvariant();

        ScrubFile file;
        string brand = text.Substring(8, 4);
        if (text.StartsWith("\u00FF\u00D8") || text.StartsWith("\u0089PNG") || text.StartsWith("GIF8") || text.StartsWith("BM") || text.StartsWith("II*\0") || text.StartsWith("MM\0*")) file = new PictureFile(ReadAll(path), false);
        else if (text.StartsWith("RIFF") && brand == "WEBP" || text.Substring(4, 4) == "ftyp" && new[] { "heic", "heix", "hevc", "mif1", "msf1", "avif", "avis" }.Contains(brand)) file = new PictureFile(ReadAll(path), true);
        else if (text.Contains("%PDF")) file = OpenPdf(ReadAll(path));
        else if (text.StartsWith("PK\u0003\u0004")) file = new OfficeFile(ReadAll(path));
        else if (text.StartsWith("\u00D0\u00CF\u0011\u00E0")) throw new InvalidDataException("This is an older or password-protected Office file. Open it in Office, remove any password, save it as .docx, .xlsx or .pptx, then open that here.");
        else if (MediaFile.IsMedia(text, extension)) file = new MediaFile(path, text);
        else if (new[] { ".txt", ".csv", ".md", ".log", ".json" }.Contains(extension)) throw new InvalidDataException("Plain text files have nothing hidden in them. Open it in Notepad and delete anything private.");
        else throw new InvalidDataException("This file type isn't supported. " + Supported);
        file.SourcePath = Path.GetFullPath(path);
        file.Name = Path.GetFileName(path);
        file.fromInternet = InternetMark.IsOn(path);
        file.Release();
        return file;
    }

    // Kept apart so that everything else still works on a Windows version without a PDF reader
    [MethodImpl(MethodImplOptions.NoInlining)]
    static ScrubFile OpenPdf(byte[] source) => new PdfFile(source);

    static byte[] ReadAll(string path)
    {
        if (new FileInfo(path).Length > LargestInMemory) throw new InvalidDataException("This file is too large to open here.");
        return File.ReadAllBytes(path);
    }

    public string SuggestedName => Path.GetFileNameWithoutExtension(Name) + CleanSuffix + CleanExtension;

    // The page being looked at. Only one is kept in memory at a time.
    public virtual Picture GetPage(int number)
    {
        if (page != null && pageNumber == number) return page;
        if (page != null) page.Dispose();
        page = null;
        page = MakePage(number);
        pageNumber = number;
        return page;
    }

    // Marks are remembered as well as drawn, so they can be repeated when the page is written
    public virtual void Edit(int number, Action<Picture> edit)
    {
        // Load the page before remembering the mark, or a freshly loaded page would get it twice
        edit(GetPage(number));
        if (!edits.ContainsKey(number)) edits[number] = new List<Action<Picture>>();
        edits[number].Add(edit);
    }

    protected virtual Picture MakePage(int number)
    {
        var fresh = LoadPage(number);
        if (edits.ContainsKey(number)) foreach (var edit in edits[number]) edit(fresh);
        return fresh;
    }

    // Write to a temporary name, check the result, and only then give it its real name
    public void Save(string path, Action<string> progress, CancellationToken cancel)
    {
        if (SourcePath != null && string.Equals(Path.GetFullPath(path), SourcePath, StringComparison.OrdinalIgnoreCase)) throw new IOException("That is the original file. Pick a different name.");
        string unfinished = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            Write(unfinished, progress, cancel);
            cancel.ThrowIfCancellationRequested();
            progress("Checking " + Name);
            string problem = FindProblem(unfinished);
            if (problem != null) throw new InvalidDataException("The clean copy did not pass its check, so it was not kept. " + problem);
            if (fromInternet) InternetMark.Add(unfinished);
            if (File.Exists(path)) File.Delete(path);
            File.Move(unfinished, path);
        }
        finally { if (File.Exists(unfinished)) File.Delete(unfinished); }
    }

    protected void AddFound(string text) { if (!Found.Contains(text)) Found.Add(text); }
    protected void AddWarning(string text) { if (!Warnings.Contains(text)) Warnings.Add(text); }

    // Let go of the unpacked page, which can take 50 MB or more. It is drawn again, with its marks, when it is needed.
    public virtual void Release()
    {
        if (page != null) page.Dispose();
        page = null;
        pageNumber = -1;
    }

    public virtual void Dispose() => Release();
}

// A fresh screen snip. It has no original file, so erasing it is final straight away.
class SnipFile : ScrubFile
{
    readonly Picture picture;

    public SnipFile(Picture picture, string name)
    {
        this.picture = picture;
        Name = name;
    }

    public override string CleanExtension => ".png";
    public override int PageCount => 1;
    public override Picture GetPage(int number) => picture;
    public override void Edit(int number, Action<Picture> edit) => edit(picture);
    protected override void Write(string path, Action<string> progress, CancellationToken cancel) => File.WriteAllBytes(path, picture.ToPng());
    protected override string FindProblem(string path) => picture.FindPngProblem(File.ReadAllBytes(path));

    // A snip has no original to draw it from again
    public override void Release() { }
    public override void Dispose() => picture.Dispose();
}
