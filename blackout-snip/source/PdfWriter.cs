using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

// Writes a new PDF that holds one picture per page and nothing else
static class PdfWriter
{
    // ===================== VARIABLES =====================
    // Sharpness of each page. Higher is sharper and makes bigger files
    public const int DotsPerInch = 200;

    // Pages bigger than this are saved as JPEG when that is smaller
    const int LargePage = 1024 * 1024;

    // Words that mark text, details, scripts, attachments or comments in a PDF. None should be in a clean copy.
    static readonly string[] Forbidden = { "/Font", "/Info", "/Metadata", "/Annots", "/JavaScript", "/EmbeddedFile", "/AcroForm", "/OCProperties", "/Author" };
    // =====================================================

    public static void Write(string path, int count, Func<int, Picture> makePage, Action<int> progress, CancellationToken cancel)
    {
        var offsets = new List<long>();
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
            void text(string value) { var bytes = Encoding.ASCII.GetBytes(value); file.Write(bytes, 0, bytes.Length); }
            void begin(int number) { while (offsets.Count < number) offsets.Add(0); offsets[number - 1] = file.Position; text(number + " 0 obj\n"); }

            // Object 1 is the document, 2 is the page list, then three objects for each page
            text("%PDF-1.4\n");
            begin(1);
            text("<</Type/Catalog/Pages 2 0 R>>\nendobj\n");
            begin(2);
            text("<</Type/Pages/Count " + count + "/Kids[" + string.Join(" ", Enumerable.Range(0, count).Select(i => 3 + i * 3 + " 0 R")) + "]>>\nendobj\n");
            for (int i = 0; i < count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress(i + 1);
                using (var page = makePage(i))
                {
                    int first = 3 + i * 3;
                    string width = Points(page.Width, page.DotsAcross), height = Points(page.Height, page.DotsDown);
                    begin(first);
                    text("<</Type/Page/Parent 2 0 R/MediaBox[0 0 " + width + " " + height + "]/Resources<</XObject<</P " + (first + 1) + " 0 R>>>>/Contents " + (first + 2) + " 0 R>>\nendobj\n");

                    // PNG picture data can go straight into a PDF. Use JPEG when a photo would be too big.
                    byte[] data = PictureData(page.ToPng());
                    string filter = "/FlateDecode/DecodeParms<</Predictor 15/Colors 3/Columns " + page.Width + ">>";
                    if (data.Length > LargePage)
                    {
                        byte[] jpeg = page.ToJpeg();
                        if (jpeg.Length < data.Length) { data = jpeg; filter = "/DCTDecode"; }
                    }
                    begin(first + 1);
                    text("<</Type/XObject/Subtype/Image/Width " + page.Width + "/Height " + page.Height + "/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter" + filter + "/Length " + data.Length + ">>\nstream\n");
                    file.Write(data, 0, data.Length);
                    text("\nendstream\nendobj\n");
                    string draw = "q " + width + " 0 0 " + height + " 0 0 cm /P Do Q";
                    begin(first + 2);
                    text("<</Length " + draw.Length + ">>\nstream\n" + draw + "\nendstream\nendobj\n");
                }
            }
            long table = file.Position;
            text("xref\n0 " + (offsets.Count + 1) + "\n0000000000 65535 f \n");
            foreach (long offset in offsets) text(offset.ToString("D10") + " 00000 n \n");
            text("trailer\n<</Size " + (offsets.Count + 1) + "/Root 1 0 R>>\nstartxref\n" + table + "\n%%EOF\n");
        }
    }

    static readonly Encoding Latin = Encoding.GetEncoding(28591);

    static int Find(byte[] file, byte[] word, int from)
    {
        for (int at = Array.IndexOf(file, word[0], from); at >= 0 && at + word.Length <= file.Length; at = Array.IndexOf(file, word[0], at + 1))
            if (!word.Where((letter, i) => file[at + i] != letter).Any()) return at;
        return -1;
    }

    static string Points(int pixels, double dotsPerInch) => (pixels * 72.0 / dotsPerInch).ToString("0.##", CultureInfo.InvariantCulture);

    // Join the picture data sections of a PNG file
    static byte[] PictureData(byte[] png)
    {
        var data = new MemoryStream();
        for (int position = 8; position + 12 <= png.Length;)
        {
            int length = png[position] << 24 | png[position + 1] << 16 | png[position + 2] << 8 | png[position + 3];
            if (Encoding.ASCII.GetString(png, position + 4, 4) == "IDAT") data.Write(png, position + 8, length);
            position += 12 + length;
        }
        return data.ToArray();
    }

    // Read the saved file back, skipping over the picture data, and make sure only pictures are in it
    public static string FindProblem(byte[] file, int count)
    {
        byte[] streamStart = Encoding.ASCII.GetBytes("stream\n");
        var outside = new StringBuilder();
        int position = 0, pictures = 0;
        while (true)
        {
            int start = Find(file, streamStart, position);
            string part = Latin.GetString(file, position, (start < 0 ? file.Length : start) - position);
            if (start < 0) { outside.Append(part); break; }
            outside.Append(part);
            int at = part.LastIndexOf("/Length ", StringComparison.Ordinal);
            int length;
            if (at < 0 || !int.TryParse(part.Substring(at + 8, part.IndexOf(">>", at, StringComparison.Ordinal) - at - 8), out length)) return "It is incomplete.";
            if (part.Contains("/Subtype/Image")) pictures++;
            if (length < 0 || (long)start + 7 + length + "\nendstream".Length > file.Length) return "It is incomplete.";
            position = start + 7 + length + "\nendstream".Length;
        }
        string rest = outside.ToString();
        string bad = Forbidden.FirstOrDefault(word => rest.Contains(word));
        if (bad != null) return "It has an unexpected part named " + bad + ".";
        if (!rest.EndsWith("%%EOF\n")) return "It has leftover data at the end.";
        return pictures == count ? null : "Some pages are missing.";
    }
}
