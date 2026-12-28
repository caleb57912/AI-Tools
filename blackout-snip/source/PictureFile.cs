using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// A photo or picture. The clean copy is built from its visible pixels only, so metadata, layers and leftovers can't come along.
class PictureFile : ScrubFile
{
    // ===================== VARIABLES =====================
    // Metadata tags worth naming. Everything else is removed too, but only counted.
    static readonly Dictionary<int, string> KnownTags = new Dictionary<int, string>
    {
        { 0x0002, "GPS location" }, { 0x0004, "GPS location" }, { 0x8825, "GPS location" }, { 0x010F, "Camera or phone maker" }, { 0x0110, "Camera or phone model" },
        { 0xA431, "Camera serial number" }, { 0x9003, "Date the photo was taken" }, { 0x0132, "Date changed" }, { 0x0131, "Editing software" },
        { 0x013B, "Author" }, { 0x9C9D, "Author" }, { 0x8298, "Copyright" }, { 0x010E, "Description" }, { 0x9286, "Comment" }, { 0x9C9C, "Comment" },
        { 0x501B, "Preview thumbnail, which can show the picture before it was edited" }
    };
    const int OrientationTag = 0x0112, SharpnessTag = 0x011A;

    // What each value of the "turn me" tag means. 0 is not used
    static readonly RotateFlipType[] Turns = { RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };

    // PNG sections that hold notes, and the ones that are only about how to show the picture or are named by another check
    static readonly string[] TextSections = { "tEXt", "zTXt", "iTXt" };
    static readonly string[] PlainSections = { "IHDR", "PLTE", "tRNS", "bKGD", "iCCP", "cICP", "sRGB", "gAMA", "cHRM", "pHYs", "sBIT", "hIST", "IDAT", "IEND", "acTL", "fcTL", "fdAT", "eXIf", "tIME", "caBX" };
    const string Damaged = "The picture is damaged or uses a format Windows can't read.";
    // =====================================================

    readonly byte[] source;
    readonly bool useWindowsReader, isJpeg, turnUpright;
    int frames = 1;

    public PictureFile(byte[] source, bool useWindowsReader, bool turnUpright = true)
    {
        this.turnUpright = turnUpright;
        this.source = source;
        this.useWindowsReader = useWindowsReader;
        string text = Encoding.GetEncoding(28591).GetString(source);
        isJpeg = source[0] == 0xFF || text.Substring(4, 4) == "ftyp";
        try { Inspect(text); }
        catch (Exception problem) when (problem is ArgumentException || problem is ExternalException || problem is InvalidOperationException || problem is OutOfMemoryException) { throw new InvalidDataException(Damaged); }
    }

    void Inspect(string text)
    {
        string details = WithoutPixels(text);
        if (!useWindowsReader)
        {
            using (var stream = new MemoryStream(source))
            using (var image = OpenImage(stream))
            {
                foreach (int tag in image.PropertyIdList) if (KnownTags.ContainsKey(tag)) AddFound(KnownTags[tag]);
                int count = image.PropertyIdList.Count(tag => KnownTags.ContainsKey(tag) || !IsFormatTag(tag));
                if (count > 0) AddFound(count + (count == 1 ? " metadata tag in total" : " metadata tags in total"));
                if (image.RawFormat.Guid == ImageFormat.Tiff.Guid) frames = image.GetFrameCount(FrameDimension.Page);
                if (image.FrameDimensionsList.Contains(FrameDimension.Time.Guid) && image.GetFrameCount(FrameDimension.Time) > 1) AddWarning("This is an animation. Only the first frame is kept.");
                if (Image.IsAlphaPixelFormat(image.PixelFormat)) AddFound("See-through areas, which can hide data. They become white");
            }
        }
        else if (details.IndexOf("exif", StringComparison.OrdinalIgnoreCase) >= 0) AddFound("Photo details, which can include GPS location, phone model and dates");
        if (useWindowsReader && (text.StartsWith("RIFF") ? WebpSections(source).Any(section => section.Item1 == "ANIM") : new[] { "avis", "msf1", "hevc" }.Contains(text.Substring(8, 4)))) AddWarning("This is an animation. Only the first frame is kept.");
        if (source[0] == 0x89) ListSections(PngSections(text).Select(section => section.Item1).Distinct().ToList());
        if (text.Contains("http://ns.adobe.com/xap/")) AddFound("Adobe metadata, which can include edit history");
        if (details.Contains("Photoshop 3.0") || details.Contains("8BIM")) AddFound("Photoshop data");
        if (details.Contains("MPF\0")) AddFound("A second copy of the picture, such as a preview or depth map");
        if (details.Contains("c2pa")) AddFound("Content credentials (where the picture came from)");
        if (HasLeftovers(text)) AddFound("Extra data after the end of the picture, such as a part that was cropped off");

        // Read the first page now, so a damaged file is reported when it is opened
        GetPage(0);
    }

    public override int PageCount => frames;
    public override string CleanExtension => frames > 1 ? ".pdf" : isJpeg ? ".jpg" : ".png";

    // Windows also lists plain format settings as tags, such as size, sharpness, color balance and compression. Those say nothing about you.
    static bool IsFormatTag(int tag) => tag >= 0x00FE && tag <= 0x0103 || tag == 0x0106 || tag >= 0x0111 && tag <= 0x011D || tag == 0x0128 || tag == 0x013E || tag == 0x013F || tag == 0x0153 || tag == 0x0301 || tag == 0x0303 || tag >= 0x5000 && tag <= 0x5FFF;

    static Image OpenImage(Stream stream)
    {
        // Convert to standard colors, because the original color profile is not kept
        try { return new Bitmap(stream, true); }
        catch (ArgumentException) { throw new InvalidDataException(Damaged); }
    }

    protected override Picture LoadPage(int number)
    {
        if (useWindowsReader) return WindowsPictures.Load(source, Turns[WebpTurn(source)]);
        using (var stream = new MemoryStream(source))
        using (var image = OpenImage(stream))
        {
            if (frames > 1) image.SelectActiveFrame(FrameDimension.Page, number);

            // How sharply a page was scanned, which decides its size in the PDF
            float across = image.HorizontalResolution, down = image.VerticalResolution;
            bool sized = image.PropertyIdList.Contains(SharpnessTag) && across >= 50 && across <= 2400 && down >= 50 && down <= 2400, sideways = false;

            // Phones save photos sideways with a "turn me" tag. Turn the pixels, since the tag is removed.
            if (turnUpright && image.PropertyIdList.Contains(OrientationTag))
            {
                int turn = image.GetPropertyItem(OrientationTag).Value[0];
                if (turn == 0 && image.GetPropertyItem(OrientationTag).Value.Length > 1) turn = image.GetPropertyItem(OrientationTag).Value[1];
                if (turn >= 1 && turn <= 8) { image.RotateFlip(Turns[turn]); sideways = turn >= 5; }
            }
            if (sideways) { float other = across; across = down; down = other; }

            // Faxes have about twice as many dots across as down. Stretch them, or the page looks squashed.
            bool stretched = sized && turnUpright && source[0] == source[1] && (source[0] == 0x49 || source[0] == 0x4D) && Math.Max(across, down) > Math.Min(across, down) * 1.02f;
            float most = Math.Max(across, down);
            var picture = stretched ? Picture.FromImage(image, new Size((int)Math.Round(image.Width * most / across), (int)Math.Round(image.Height * most / down))) : Picture.FromImage(image);
            if (stretched) across = down = most;
            if (sized) { picture.DotsAcross = across; picture.DotsDown = down; }
            return picture;
        }
    }

    // Look for data after the end marker, which is what the Snipping Tool bug left behind
    bool HasLeftovers(string text)
    {
        if (source[0] == 0x89)
        {
            var last = PngSections(text).LastOrDefault();
            return last != null && last.Item1 == "IEND" && last.Item2 + last.Item3 < source.Length;
        }
        if (source[0] != 0xFF) return false;
        int end = Picture.JpegEnd(source);
        return end < 0 ? !text.TrimEnd('\0').EndsWith("\u00FF\u00D9") : text.IndexOfAny(NotZero, end) >= 0;
    }

    static readonly char[] NotZero = Enumerable.Range(1, 255).Select(value => (char)value).ToArray();

    // Windows only names a few of the details a PNG can hold, so go by its sections
    void ListSections(List<string> sections)
    {
        if (sections.Contains("eXIf")) AddFound("Photo details, which can include GPS location, phone model and dates");
        if (sections.Any(name => TextSections.Contains(name))) AddFound("Text notes, such as the author, the software or the words an AI picture was made from");
        if (sections.Contains("tIME")) AddFound("Date changed");
        if (sections.Contains("acTL")) AddWarning("This is an animation. Only the first frame is kept.");
        if (sections.Any(name => !PlainSections.Contains(name) && !TextSections.Contains(name))) AddFound("Other details stored next to the picture");
    }

    // Name, start and full length of each PNG section, up to the end marker
    static List<Tuple<string, int, int>> PngSections(string text)
    {
        var sections = new List<Tuple<string, int, int>>();
        for (int position = 8; position + 12 <= text.Length;)
        {
            long length = ((long)text[position] << 24 | (long)text[position + 1] << 16 | (long)text[position + 2] << 8 | text[position + 3]) + 12;
            if (position + length > text.Length) break;
            string name = text.Substring(position + 4, 4);
            sections.Add(Tuple.Create(name, position, (int)length));
            position += (int)length;
            if (name == "IEND") break;
        }
        return sections;
    }

    // The file without its picture data, which can match a short word by pure chance
    string WithoutPixels(string text)
    {
        if (source[0] == 0x89) return string.Concat(PngSections(text).Where(section => section.Item1 != "IDAT").Select(section => text.Substring(section.Item2, section.Item3)));
        if (source[0] == 0xFF)
        {
            int position = 2;
            while (position + 4 <= source.Length && source[position] == 0xFF && source[position + 1] != 0xDA) position += 2 + (source[position + 2] << 8 | source[position + 3]);
            return text.Substring(0, Math.Min(position, text.Length));
        }
        if (text.StartsWith("RIFF")) return string.Concat(WebpSections(source).Where(section => !new[] { "VP8 ", "VP8L", "ALPH", "ANMF" }.Contains(section.Item1)).Select(section => section.Item1 + text.Substring(section.Item2, section.Item3)));
        int pixels = text.Substring(4, 4) == "ftyp" ? text.IndexOf("mdat", StringComparison.Ordinal) : -1;
        return pixels < 0 ? text : text.Substring(0, pixels);
    }

    // Name, start and length of the data in each WebP section
    static List<Tuple<string, int, int>> WebpSections(byte[] file)
    {
        var sections = new List<Tuple<string, int, int>>();
        for (long position = 12; position + 8 <= file.Length;)
        {
            long length = BitConverter.ToUInt32(file, (int)position + 4);
            if (position + 8 + length > file.Length) break;
            sections.Add(Tuple.Create(Encoding.ASCII.GetString(file, (int)position, 4), (int)position + 8, (int)length));
            position += 8 + length + length % 2;
        }
        return sections;
    }

    // The "turn me" value in a WebP file, which Windows leaves for the app to apply. Returns 1 when there is none.
    public static int WebpTurn(byte[] file)
    {
        if (file[0] != 'R') return 1;
        var section = WebpSections(file).FirstOrDefault(item => item.Item1 == "EXIF");
        if (section == null) return 1;
        int start = section.Item2, end = start + section.Item3;
        if (end - start > 6 && Encoding.ASCII.GetString(file, start, 4) == "Exif") start += 6;
        if (end - start < 14) return 1;
        bool small = file[start] == 'I';
        Func<int, int, long> number = (at, size) => at < start || at + size > end ? 0 : Enumerable.Range(0, size).Aggregate(0L, (value, i) => value << 8 | file[at + (small ? size - 1 - i : i)]);
        long table = start + number(start + 4, 4);
        if (table > end) return 1;
        for (int i = 0; i < number((int)table, 2); i++)
        {
            int entry = (int)table + 2 + i * 12;
            if (number(entry, 2) != OrientationTag) continue;
            long turn = number(entry + 8, 2);
            return turn >= 1 && turn <= 8 ? (int)turn : 1;
        }
        return 1;
    }

    protected override void Write(string path, Action<string> progress, CancellationToken cancel)
    {
        if (frames > 1)
        {
            PdfWriter.Write(path, frames, MakePage, page => progress(Name + ": page " + page + " of " + frames), cancel);
            return;
        }
        progress("Saving " + Name);
        var page = GetPage(0);
        File.WriteAllBytes(path, isJpeg ? page.ToJpeg() : page.ToPng());
    }

    protected override string FindProblem(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        return frames > 1 ? PdfWriter.FindProblem(file, frames) : isJpeg ? GetPage(0).FindJpegProblem(file) : GetPage(0).FindPngProblem(file);
    }
}
