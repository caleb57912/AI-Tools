using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

// A PDF. Every page is turned into a picture, so text hiding under a black box is gone along with everything else you can't see.
class PdfFile : ScrubFile
{
    // ===================== VARIABLES =====================
    // Windows measures pages at 96 dots per inch
    const double WindowsDotsPerInch = 96;
    // =====================================================

    readonly PdfDocument document;

    public PdfFile(byte[] source)
    {
        try
        {
            var stream = new InMemoryRandomAccessStream();
            var writer = new DataWriter(stream);
            writer.WriteBytes(source);
            Wait(writer.StoreAsync());
            writer.DetachStream();
            var load = PdfDocument.LoadFromStreamAsync(stream);
            Wait(load);
            document = load.GetResults();
        }
        catch (Exception problem) when (problem is COMException || problem is ArgumentException || problem is UnauthorizedAccessException)
        {
            throw new InvalidDataException("The PDF is damaged or has a password. If it has one, open it in your browser and print it to a new PDF, then open that here.");
        }
        AddFound("Text hidden under black boxes, author and software details, comments, attachments, scripts, form data and layers");
        AddFound("Selectable text. Each page becomes a picture that looks the same");
        AddWarning("Look at every page first. The clean copy shows exactly what this preview shows.");
    }

    public override int PageCount => (int)document.PageCount;
    public override string CleanExtension => ".pdf";

    protected override Picture LoadPage(int number)
    {
        using (var page = document.GetPage((uint)number))
        {
            uint wanted = (uint)Math.Round(PageWidth(page) * PdfWriter.DotsPerInch / WindowsDotsPerInch);
            var drawing = Draw(page, wanted);
            try
            {
                // Some computers draw bigger than asked, to match their display. Ask again for less, so the page keeps its real size.
                if (Math.Abs(drawing.Width - (int)wanted) > 1)
                {
                    uint adjusted = (uint)Math.Round((double)wanted * wanted / drawing.Width);
                    drawing.Dispose();
                    drawing = Draw(page, adjusted);
                }
                if (Math.Abs(drawing.Width - (int)wanted) > wanted / 100) throw new InvalidDataException("Windows drew this page at the wrong size.");
                return Picture.FromImage(drawing);
            }
            finally { drawing.Dispose(); }
        }
    }

    // Looked up by name, because the build tools have no copy of the Windows part that defines Size
    static double PageWidth(PdfPage page)
    {
        object size = typeof(PdfPage).GetProperty("Size").GetValue(page);
        return (double)size.GetType().GetProperty("Width").GetValue(size);
    }

    static System.Drawing.Bitmap Draw(PdfPage page, uint width)
    {
        using (var stream = new InMemoryRandomAccessStream())
        {
            Wait(page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = width }));
            var bytes = new byte[stream.Size];
            var reader = new DataReader(stream.GetInputStreamAt(0));
            Wait(reader.LoadAsync((uint)bytes.Length));
            reader.ReadBytes(bytes);
            using (var memory = new MemoryStream(bytes))
            using (var image = new System.Drawing.Bitmap(memory)) return new System.Drawing.Bitmap(image);
        }
    }

    static void Wait(IAsyncInfo work)
    {
        while (work.Status == AsyncStatus.Started) Thread.Sleep(1);
        if (work.Status == AsyncStatus.Error) throw work.ErrorCode;
    }

    protected override void Write(string path, Action<string> progress, CancellationToken cancel) =>
        PdfWriter.Write(path, PageCount, MakePage, page => progress(Name + ": page " + page + " of " + PageCount), cancel);

    protected override string FindProblem(string path) => PdfWriter.FindProblem(File.ReadAllBytes(path), PageCount);
}
