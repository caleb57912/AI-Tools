using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

// Turns PDF pages into pictures with the PDF engine built into Windows, entirely in memory
static class Pdf
{
    static T Wait<T>(IAsyncOperation<T> work)
    {
        while (work.Status == AsyncStatus.Started) Thread.Sleep(2);
        return work.GetResults();
    }

    public static List<Bitmap> Pages(byte[] data, int width, int most)
    {
        var pages = new List<Bitmap>(); Exception failed = null;
        // The Windows engine needs a background thread
        var t = new Thread(() =>
        {
            try
            {
                using (var source = new InMemoryRandomAccessStream())
                {
                    var writer = new DataWriter(source);
                    writer.WriteBytes(data);
                    var store = writer.StoreAsync(); while (store.Status == AsyncStatus.Started) Thread.Sleep(2); store.GetResults();
                    writer.DetachStream(); source.Seek(0);
                    var pdf = Wait(PdfDocument.LoadFromStreamAsync(source));
                    for (uint n = 0; n < pdf.PageCount && n < most; n++)
                        using (var page = pdf.GetPage(n))
                        using (var target = new InMemoryRandomAccessStream())
                        {
                            var render = page.RenderToStreamAsync(target, new PdfPageRenderOptions { DestinationWidth = (uint)width });
                            while (render.Status == AsyncStatus.Started) Thread.Sleep(2); render.GetResults();
                            var reader = new DataReader(target.GetInputStreamAt(0));
                            var load = reader.LoadAsync((uint)target.Size); while (load.Status == AsyncStatus.Started) Thread.Sleep(2); load.GetResults();
                            var bytes = new byte[target.Size]; reader.ReadBytes(bytes);
                            using (var s = new MemoryStream(bytes)) using (var image = Image.FromStream(s)) pages.Add(new Bitmap(image));
                        }
                }
            }
            catch (Exception e) { failed = e; }
        });
        t.SetApartmentState(ApartmentState.MTA); t.IsBackground = true; t.Start(); t.Join();
        if (failed != null) throw new IOException("This PDF can't be shown. It may be damaged or protected with its own password.");
        return pages;
    }
}

static class Report
{
    // DICOM structured reports as readable text
    public static string FromDicom(DicomFile file)
    {
        var text = new StringBuilder(); var d = file.Data;
        Walk(d, text, 0);
        return text.ToString().Trim();
    }

    static string Meaning(Dataset d, uint tag) { var c = d.FirstItem(tag); return c == null ? "" : c.Text(0x00080104); }

    static void Walk(Dataset d, StringBuilder text, int depth)
    {
        string name = Meaning(d, 0x0040A043), type = d.First(0x0040A040), value = "";
        if (type == "TEXT") value = d.Text(0x0040A160);
        else if (type == "CODE") value = Meaning(d, 0x0040A168);
        else if (type == "PNAME") value = DicomText.Name(d.Text(0x0040A123));
        else if (type == "DATE") value = DicomText.Date(d.Text(0x0040A121));
        else if (type == "DATETIME") value = d.Text(0x0040A120);
        else if (type == "NUM") { var m = d.FirstItem(0x0040A300); if (m != null) value = m.Text(0x0040A30A) + " " + Meaning(m, 0x004008EA); }
        else if (type == "IMAGE") value = "(refers to an image)";
        if (name != "" || value != "") text.Append(new string(' ', depth * 3)).Append(name).Append(name != "" && value != "" ? ": " : "").AppendLine(value.Replace("\r\n", "\n").Replace("\n", "\r\n" + new string(' ', depth * 3 + 3)));
        if (depth < 20) foreach (var c in d.Sequence(0x0040A730)) Walk(c, text, depth + 1);
    }

    public static string Tags(DicomFile file)
    {
        var text = new StringBuilder();
        text.AppendLine("Format: " + FrameReader.SyntaxName(file.Syntax) + "  (" + file.Syntax + ")").AppendLine();
        List(file.Meta, text, 0); List(file.Data, text, 0);
        return text.ToString();
    }

    static void List(Dataset d, StringBuilder text, int depth)
    {
        foreach (var e in d.Elements.Values)
        {
            string value = e.Items != null ? e.Items.Count + " item(s)" : e.Fragments != null ? "compressed, " + Math.Max(0, e.Fragments.Count - 1) + " piece(s)"
                : e.VR == "OB" || e.VR == "OW" || e.VR == "UN" || e.VR == "OF" || e.VR == "OD" || e.VR == "OL" ? e.Data.Length.ToString("N0") + " bytes" : d.Text(e.Tag);
            if (value.Length > 300) value = value.Substring(0, 300) + "...";
            text.Append(new string(' ', depth * 3)).Append("(" + (e.Tag >> 16).ToString("X4") + "," + (e.Tag & 0xFFFF).ToString("X4") + ") " + e.VR + "  " + DicomNames.Name(e.Tag).PadRight(Math.Max(2, 38 - depth * 3)) + " ").AppendLine(value.Replace("\r", " ").Replace("\n", " "));
            if (e.Items != null && depth < 20) foreach (var i in e.Items) { List(i, text, depth + 1); text.AppendLine(); }
        }
    }
}

// Shows a stored document without writing an unencrypted copy to the disk
class DocumentWindow : AppWindow
{
    readonly List<Bitmap> pages = new List<Bitmap>(); float zoom = 1;
    readonly Panel area = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Back };

    public DocumentWindow(string title)
    {
        Text = title + " - " + Theme.AppName; Font = Theme.Text; BackColor = Theme.Back; ForeColor = Theme.Ink; Size = new Size(Theme.S(900), Theme.S(760)); StartPosition = FormStartPosition.CenterParent; KeyPreview = true; ShowInTaskbar = false; MinimizeBox = false;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    // Returns null when the type of file has no viewer here
    public static DocumentWindow For(Item item, byte[] data)
    {
        var w = new DocumentWindow(item.Name); string type = Path.GetExtension(item.Name).ToLowerInvariant();
        if (item.IsDicom)
        {
            var file = DicomFile.Read(data);
            var inside = file.Data.Find(0x00420011);
            if (inside != null && file.Data.First(0x00420012).ToLowerInvariant().Contains("pdf")) w.ShowPages(Pdf.Pages(inside.Data, 1600, 300));
            else if (file.Data.Has(0x0040A730)) w.ShowText(Report.FromDicom(file), false);
            else w.ShowText(Report.Tags(file), true);
            return w;
        }
        if (data.Length > 4 && data[0] == '%' && data[1] == 'P' && data[2] == 'D' && data[3] == 'F') w.ShowPages(Pdf.Pages(data, 1600, 300));
        else if (new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" }.Contains(type))
        {
            try { using (var s = new MemoryStream(data)) using (var image = Image.FromStream(s)) { if ((long)image.Width * image.Height > 150000000) throw new IOException("This picture is too large to show here."); w.ShowPages(new List<Bitmap> { new Bitmap(image) }); } }
            catch (ArgumentException) { throw new IOException("This picture is damaged or not really a picture."); }
        }
        else if (new[] { ".txt", ".csv", ".log", ".md", ".xml", ".json", ".hl7", ".ini" }.Contains(type)) using (var r = new StreamReader(new MemoryStream(data), Encoding.Default, true)) w.ShowText(r.ReadToEnd(), false);
        else { w.Dispose(); return null; }
        return w;
    }

    public void ShowText(string text, bool code)
    {
        Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = !code, Dock = DockStyle.Fill, Font = code ? new Font("Consolas", 9.5f) : new Font("Segoe UI", 10.5f), BackColor = Theme.Back, ForeColor = Theme.Ink, BorderStyle = BorderStyle.None, Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"), MaxLength = 0 });
        ((TextBox)Controls[0]).Select(0, 0);
    }

    void ShowPages(List<Bitmap> list)
    {
        pages.AddRange(list);
        foreach (var p in pages) area.Controls.Add(new PictureBox { Image = p, SizeMode = PictureBoxSizeMode.StretchImage, BackColor = Color.White });
        var bar = Theme.Flow(false); bar.Dock = DockStyle.Top; bar.BackColor = Theme.Panel; bar.Padding = new Padding(Theme.S(8), 0, 0, 0);
        bar.Controls.Add(Theme.Button("Zoom in", false, () => { zoom = Math.Min(4, zoom * 1.25f); Place(); })); bar.Controls.Add(Theme.Button("Zoom out", false, () => { zoom = Math.Max(0.25f, zoom / 1.25f); Place(); }));
        var count = Theme.Label(pages.Count == 1 ? "1 page" : pages.Count + " pages", Theme.Small, Theme.Muted, 0); count.Margin = new Padding(Theme.S(8), Theme.S(10), 0, 0); bar.Controls.Add(count);
        Controls.Add(area); Controls.Add(bar);
        area.Resize += (s, e) => Place(); Place();
    }

    void Place()
    {
        area.SuspendLayout(); area.AutoScrollPosition = Point.Empty;
        int width = (int)((area.ClientSize.Width - Theme.S(40)) * zoom), y = Theme.S(12);
        if (width > 10) foreach (Control c in area.Controls) { var image = ((PictureBox)c).Image; c.SetBounds(Math.Max(Theme.S(12), (area.ClientSize.Width - width) / 2), y, width, (int)((long)width * image.Height / image.Width)); y += c.Height + Theme.S(12); }
        area.ResumeLayout();
    }

    protected override void Dispose(bool disposing) { if (disposing) foreach (var p in pages) p.Dispose(); base.Dispose(disposing); }
}
