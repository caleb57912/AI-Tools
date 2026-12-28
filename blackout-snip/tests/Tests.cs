using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Checks that nothing removed survives in a clean copy. All files and pictures are made up.
static class Tests
{
    // ===================== VARIABLES =====================
    // In the sample files, SECRET marks what must be gone and KEEP what must stay
    const string Secret = "SECRET", Keep = "KEEP";
    // =====================================================

    static int failed, skipped;

    [STAThread]
    static int Main(string[] args)
    {
        string folder = args.Length > 0 ? args[0] : "samples";
        Samples(folder);
        BadFiles();
        Marks();
        OfficeCases(folder);
        MediaCases(folder);
        PictureCases(folder);
        if (args.Contains("--clipboard")) CopyAndPaste();
        string pictures = args.SkipWhile(arg => arg != "--pictures").Skip(1).FirstOrDefault();
        if (pictures != null) Window(Path.Combine(folder, "../demo"), pictures);
        Console.WriteLine((failed == 0 ? "PASS: everything passed" : "FAIL: " + failed + " failed") + (skipped > 0 ? ", " + skipped + " skipped on this computer" : ""));
        return failed;
    }

    // Clean every sample, then search the result, and everything zipped inside it, for the secrets
    static void Samples(string folder)
    {
        string output = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        try
        {
            foreach (string path in Directory.GetFiles(folder).OrderBy(name => name))
            {
                string name = Path.GetFileName(path);
                byte[] before = File.ReadAllBytes(path);
                try
                {
                    using (var file = ScrubFile.Open(path))
                    {
                        string clean = Path.Combine(output, file.SuggestedName);
                        file.Save(clean, text => { }, CancellationToken.None);
                        string text = AllText(File.ReadAllBytes(clean));
                        Check(name + ": secrets are gone", !text.Contains(Secret));
                        if (file is OfficeFile) Check(name + ": visible text is kept", text.Contains(Keep));
                        Check(name + ": the original is unchanged", before.SequenceEqual(File.ReadAllBytes(path)));
                        Check(name + ": something was reported", file.Found.Count > 0 || file.Warnings.Count > 0);
                        using (var again = ScrubFile.Open(clean)) Check(name + ": the clean copy opens", again.PageCount == file.PageCount);
                        Console.WriteLine("      found: " + string.Join("; ", file.Found));
                        Console.WriteLine("      check: " + string.Join("; ", file.Warnings));
                        bool refused = false;
                        try { file.Save(path, text2 => { }, CancellationToken.None); } catch (IOException) { refused = true; }
                        Check(name + ": won't save over the original", refused);
                        var stop = new CancellationTokenSource();
                        stop.Cancel();
                        string cancelled = Path.Combine(output, "cancelled");
                        try { file.Save(cancelled, text3 => { }, stop.Token); } catch (OperationCanceledException) { }
                        Check(name + ": cancelling leaves nothing behind", !Directory.GetFiles(output, "cancelled*").Any());
                    }
                }
                catch (Exception problem) when (problem is TypeLoadException || problem is FileNotFoundException || problem is InvalidDataException && problem.Message.Contains("Microsoft Store")) { skipped++; Console.WriteLine("SKIP  " + name + ": " + problem.Message); }
                catch (Exception problem) { Check(name + ": " + problem, false); }
            }
            string photo = Path.Combine(output, "photo-clean.jpg");
            using (var image = new Bitmap(photo)) Check("photo.jpg: a sideways photo is turned upright", image.Width == 100 && image.Height == 200 && image.GetPixel(50, 20).R > 200 && image.GetPixel(50, 180).B > 200);
            if (File.Exists(Path.Combine(output, "letter-clean.docx")))
            using (var zip = ZipFile.OpenRead(Path.Combine(output, "letter-clean.docx")))
            using (var stream = zip.Entries.First(entry => entry.FullName.StartsWith("word/media/")).Open())
            using (var image = new Bitmap(stream)) Check("letter.docx: the cropped-off half of the picture is gone", image.Width == 100 && image.GetPixel(95, 50).B < 80);
            if (File.Exists(Path.Combine(output, "covered-clean.pdf")))
                using (var before = ScrubFile.Open(Path.Combine(folder, "covered.pdf")))
                using (var after = ScrubFile.Open(Path.Combine(output, "covered-clean.pdf")))
                {
                    Check("covered.pdf: pages keep their size", Math.Abs(before.GetPage(0).Width - after.GetPage(0).Width) <= 3 && after.GetPage(1).Width > after.GetPage(1).Height);
                    int width = after.GetPage(0).Width, height = after.GetPage(0).Height;
                    Check("covered.pdf: the black box and the visible text are drawn", Pixel(after.GetPage(0), width * 200 / 612, height * 180 / 792) == 0 && Enumerable.Range(width * 72 / 612, width / 5).Any(x => (Pixel(after.GetPage(0), x, height * 85 / 792) & 0xFF) < 100));
                }
            if (Environment.GetEnvironmentVariable("KEEP_OUTPUT") != null) foreach (string clean in Directory.GetFiles(output)) File.Copy(clean, Path.Combine(Environment.GetEnvironmentVariable("KEEP_OUTPUT"), Path.GetFileName(clean)), true);
        }
        finally { Directory.Delete(output, true); }
    }

    // Damaged, empty and unsupported files must give a clear message instead of a crash or a false PASS
    static void BadFiles()
    {
        string file = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N") + ".bin");
        var cases = new Dictionary<string, byte[]>
        {
            { "an empty file", new byte[0] }, { "one byte", new byte[] { 1 } }, { "random text", Encoding.ASCII.GetBytes("hello there, this is not a picture") },
            { "a cut-off JPG", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16 } }, { "a cut-off PNG", new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0 } }, { "a damaged zip", Encoding.ASCII.GetBytes("PK\u0003\u0004 broken") },
            { "an old Office file", new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 } }, { "a cut-off video", Encoding.ASCII.GetBytes("\0\0\0\u0010ftypqt  \0\0\0\0\0\u0001\0\0moov") }, { "an MP3 with no sound", Encoding.ASCII.GetBytes("ID3\u0004\0\0\0\0\0\u0002aa") }
        };
        foreach (var item in cases)
        {
            string result = "opened";
            File.WriteAllBytes(file, item.Value);
            try { ScrubFile.Open(file).Dispose(); } catch (InvalidDataException) { result = ""; } catch (Exception problem) { result = problem.GetType().Name + " " + problem.Message; }
            Check("Clear message for " + item.Key + " " + result, result == "");
        }
        File.Delete(file);
    }

    // ---------- Harder files, made by changing the samples ----------
    class Result { public string Text = "", Problem = "", Warnings = "", Found = ""; public byte[] Data = new byte[0]; }

    // Clean one made-up file and hand back everything there is to know about the result
    static Result Clean(string extension, byte[] data)
    {
        string path = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N") + extension), clean = path + "-clean";
        var result = new Result();
        try
        {
            File.WriteAllBytes(path, data);
            using (var file = ScrubFile.Open(path))
            {
                result.Warnings = string.Join("; ", file.Warnings);
                result.Found = string.Join("; ", file.Found);
                file.Save(clean, text => { }, CancellationToken.None);
            }
            result.Data = File.ReadAllBytes(clean);
            result.Text = AllText(result.Data);
        }
        catch (InvalidDataException problem) { result.Problem = problem.Message; }
        finally { File.Delete(path); File.Delete(clean); }
        return result;
    }

    // Change the text of parts inside a zip, and add new parts
    static byte[] EditZip(byte[] data, Dictionary<string, Func<string, string>> changes, Dictionary<string, byte[]> added = null)
    {
        var result = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(data)))
        using (var to = new ZipArchive(result, ZipArchiveMode.Create, true))
        {
            foreach (var entry in from.Entries)
            {
                var memory = new MemoryStream();
                using (var stream = entry.Open()) stream.CopyTo(memory);
                byte[] part = memory.ToArray();
                if (changes.ContainsKey(entry.FullName))
                {
                    string before = Encoding.UTF8.GetString(part), after = changes[entry.FullName](before);
                    if (before == after) throw new Exception("The test did not change " + entry.FullName);
                    part = Encoding.UTF8.GetBytes(after);
                }
                using (var stream = to.CreateEntry(entry.FullName).Open()) stream.Write(part, 0, part.Length);
            }
            if (added != null) foreach (var part in added) using (var stream = to.CreateEntry(part.Key).Open()) stream.Write(part.Value, 0, part.Value.Length);
        }
        return result.ToArray();
    }

    // Give parts of a zip another name. Takes pairs of old and new beginnings.
    static byte[] Rename(byte[] data, params string[] names)
    {
        var result = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(data)))
        using (var to = new ZipArchive(result, ZipArchiveMode.Create, true))
            foreach (var entry in from.Entries)
            {
                string name = entry.FullName;
                for (int i = 0; i < names.Length; i += 2) if (name.StartsWith(names[i] + ".")) { name = names[i + 1] + name.Substring(names[i].Length); break; }
                using (var input = entry.Open()) using (var output = to.CreateEntry(name).Open()) input.CopyTo(output);
            }
        return result.ToArray();
    }

    static string Before(string text, string mark, string added) { int at = text.LastIndexOf(mark, StringComparison.Ordinal); return text.Substring(0, at) + added + text.Substring(at); }
    static string ExcelNotes(byte[] zip) { using (var archive = new ZipArchive(new MemoryStream(zip))) return archive.Entries.First(entry => entry.FullName.EndsWith(".vml")).FullName; }
    static byte[] Part(byte[] zip, string name) { using (var archive = new ZipArchive(new MemoryStream(zip))) using (var stream = archive.GetEntry(name).Open()) { var memory = new MemoryStream(); stream.CopyTo(memory); return memory.ToArray(); } }
    static string PartText(byte[] zip, string name) => Encoding.UTF8.GetString(Part(zip, name));

    static void OfficeCases(string folder)
    {
        const string Links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Blip = "<a:blip xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"" + Links + "\" r:embed=\"{0}\"/>";
        byte[] word = File.ReadAllBytes(Path.Combine(folder, "letter.docx")), excel = File.ReadAllBytes(Path.Combine(folder, "budget.xlsx")), slides = File.ReadAllBytes(Path.Combine(folder, "slides.pptx"));
        byte[] picture = File.ReadAllBytes(Path.Combine(folder, "see-through.png"));
        Func<string, string, string, string> relation = (id, kind, target) => "<Relationship Id=\"" + id + "\" Type=\"" + Links + "/" + kind + "\" Target=\"" + target + "\"" + (kind == "hyperlink" ? " TargetMode=\"External\"" : "") + "/>";
        Func<string, Func<string, string>> body = added => text => Before(text, "<w:sectPr", added);
        Func<string, Func<string, string>> relations = added => text => Before(text, "</Relationships>", added);

        // Word: things that stay in the zip after the text that used them is removed
        var result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<!-- SECRET note --><w:p><w:del w:id=\"95\" w:author=\"x\"><w:r><w:drawing>" + string.Format(Blip, "rId99") + "</w:drawing></w:r></w:del></w:p>" +
                "<w:p><w:hyperlink xmlns:r=\"" + Links + "\" r:id=\"rId98\" w:tooltip=\"SECRET tip\"><w:r><w:rPr><w:highlight w:val=\"black\"/></w:rPr><w:t>SECRET link</w:t></w:r></w:hyperlink></w:p>" +
                "<w:p><w:hyperlink xmlns:r=\"" + Links + "\" r:id=\"rId97\"><w:r><w:t>KEEP link</w:t></w:r></w:hyperlink></w:p><w:p><w:r><w:drawing>" + string.Format(Blip, "rId96") + "</w:drawing></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "image", "media/deleted.png") + relation("rId98", "hyperlink", "https://SECRET.example/") + relation("rId97", "hyperlink", "https://keep.example/page") + relation("rId96", "image", "media/logo.png")) },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Default Extension=\"png\" ContentType=\"image/png\"/>").Replace("wordprocessingml.document.main+xml", "x").Replace("application/vnd.openxmlformats-officedocument.x", "application/vnd.ms-word.document.macroEnabled.main+xml") }
        }, new Dictionary<string, byte[]> { { "word/media/deleted.png", picture }, { "word/media/orphan.png", picture }, { "word/media/logo.png", picture }, { "word/vbaProject.bin", Encoding.ASCII.GetBytes("SECRET macro") } }));
        Check("Word: it can be cleaned " + result.Problem, result.Problem == "");
        if (result.Problem == "")
        {
            Check("Word: code notes and links under black are gone", !result.Text.Contains(Secret));
            Check("Word: a picture deleted with Track Changes is gone", !result.Text.Contains("deleted.png"));
            Check("Word: a picture nothing uses is gone", !result.Text.Contains("orphan.png"));
            Check("Word: a readable link is kept, and its site is named", result.Text.Contains("keep.example/page") && result.Warnings.Contains("keep.example."));
            Check("Word: a file with macros is saved as a plain document", PartText(result.Data, "[Content_Types].xml").Contains("wordprocessingml.document.main+xml") && !result.Text.Contains("macroEnabled"));
            using (var logo = new Bitmap(new MemoryStream(Part(result.Data, "word/media/logo.png")))) Check("Word: a see-through picture stays see-through, with nothing under it", logo.GetPixel(5, 5).ToArgb() == 0 && logo.GetPixel(50, 50).R > 200);
        }
        string strict = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>> { { "word/document.xml", text => text.Replace("http://schemas.openxmlformats.org/wordprocessingml/2006/main", "http://purl.oclc.org/ooxml/wordprocessingml/main") } })).Problem;
        Check("Word: the Strict format is refused, not passed", strict.Contains("Strict"));
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/styles.xml", text => Before(text, "</w:styles>", "<w:style w:type=\"character\" w:styleId=\"Blackened\"><w:name w:val=\"Blackened\"/><w:rPr><w:shd w:val=\"clear\" w:fill=\"000000\"/></w:rPr></w:style>") },
            { "word/document.xml", body("<w:p><w:r><w:rPr><w:rStyle w:val=\"Blackened\"/></w:rPr><w:t>words</w:t></w:r><w:r><w:instrText> INCLUDETEXT \"C:\\\\Users\\\\someone\\\\a.docx\" </w:instrText></w:r></w:p>") }
        }));
        Check("Word: black from a named style, and a path in a hidden field, are pointed out", result.Warnings.Contains("named style") && result.Warnings.Contains("hidden field"));
        Check("Word: ordinary files don't get those warnings", !Clean(".docx", word).Warnings.Contains("named style"));

        // Word: black made with a pattern instead of a color, and an equation
        Func<string, string, string> shade = (look, words) => "<w:p><w:r><w:rPr><w:color w:val=\"000000\"/><w:shd " + look + "/></w:rPr><w:t>" + words + "</w:t></w:r></w:p>";
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body(shade("w:val=\"solid\" w:color=\"000000\" w:fill=\"auto\"", "SECRET solid") + shade("w:val=\"solid\" w:color=\"auto\" w:fill=\"FFFFFF\"", "SECRET automatic") + shade("w:val=\"solid\" w:color=\"FFFF00\" w:fill=\"000000\"", "KEEP yellow") + shade("w:val=\"pct75\" w:color=\"auto\" w:fill=\"auto\"", "KEEP pattern") +
                "<w:p><m:oMath xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:r><w:rPr><w:highlight w:val=\"black\"/></w:rPr><m:t>SECRET sum</m:t></m:r><m:r><w:rPr><w:vanish/></w:rPr><m:t>SECRET hidden sum</m:t></m:r><m:r><m:t>KEEP sum</m:t></m:r></m:oMath></w:p>") }
        }));
        Check("Word: text on a solid black pattern and in a blacked-out or hidden equation is gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret));
        Check("Word: text on other colors and patterns is kept, and a dark pattern is pointed out", new[] { "KEEP yellow", "KEEP pattern", "KEEP sum" }.All(result.Text.Contains) && result.Warnings.Contains("dark pattern") && !Clean(".docx", word).Warnings.Contains("dark pattern"));

        // Word: form answers, which are stored a second time behind the text
        string black = "<w:rPr><w:highlight w:val=\"black\"/></w:rPr>";
        Func<string, string> list = look => "<w:p><w:r>" + look + "<w:fldChar w:fldCharType=\"begin\"><w:ffData><w:name w:val=\"" + (look == "" ? "KEEP" : "SECRET") + " field\"/><w:ddList><w:result w:val=\"1\"/></w:ddList></w:ffData></w:fldChar></w:r><w:r>" + look + "<w:fldChar w:fldCharType=\"end\"/></w:r></w:p>";
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:permStart w:id=\"1\" w:ed=\"SECRET@example.com\"/><w:permEnd w:id=\"1\"/><w:p><w:sdt><w:sdtPr><w:date w:fullDate=\"SECRET-05-12T00:00:00Z\"><w:dateFormat w:val=\"KEEP format\"/></w:date></w:sdtPr><w:sdtContent><w:r>" + black + "<w:t>SECRET date</w:t></w:r></w:sdtContent></w:sdt></w:p>" +
                "<w:p><w:sdt><w:sdtPr><w:dropDownList w:lastValue=\"SECRET choice\"/></w:sdtPr><w:sdtContent><w:r><w:t>KEEP choice</w:t></w:r></w:sdtContent></w:sdt></w:p>" + list(black) + list("")) }
        }));
        Check("Word: form answers behind blacked-out text are gone, and other fields are kept " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Found.Contains("Form answers") && result.Found.Contains("allowed to edit") && new[] { "KEEP format", "KEEP choice", "KEEP field" }.All(result.Text.Contains));

        // Word: fields, which hold an instruction behind the text, a packed copy of a drawing, and details kept in an unusual place
        Func<string, string, string, string> field = (code, look, words) => "<w:r><w:fldChar w:fldCharType=\"begin\"><w:fldData>SECRETDATA</w:fldData></w:fldChar></w:r><w:r><w:instrText> " + code + " </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r>" + look + "<w:t>" + words + "</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r>";
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p>" + field("HYPERLINK \"mailto:SECRET@example.com\"", black, "SECRET mail") + field("HYPERLINK \"mailto:keep@example.com\"", "", "KEEP mail") + "<w:fldSimple w:instr=\" DOCPROPERTY SECRET \"><w:r>" + black + "<w:t>SECRET value</w:t></w:r></w:fldSimple><w:fldSimple w:instr=\" PAGE \"><w:r><w:t>7</w:t></w:r></w:fldSimple></w:p>" +
                "<w:p><w:r><w:pict><v:shape xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" id=\"KEEPshape\" o:gfxdata=\"SECRETZIP\"/></w:pict></w:r></w:p>") },
            { "_rels/.rels", relations("<Relationship Id=\"rId99\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"package/services/metadata/core-properties/a.psmdcp\"/>") },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Default Extension=\"psmdcp\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>") }
        }, new Dictionary<string, byte[]> { { "package/services/metadata/core-properties/a.psmdcp", Encoding.ASCII.GetBytes("<x>SECRET Person</x>") } }));
        Check("Word: instructions behind blacked-out fields, packed copies and details in an unusual place are gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("psmdcp"));
        Check("Word: other fields are kept, and an email address in one is pointed out", new[] { "keep@example.com", "KEEP mail", " PAGE ", "KEEPshape" }.All(result.Text.Contains) && result.Warnings.Contains("an email address"));

        // Word: a photo and comments in folders at the top, where some other programs put them
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:drawing>" + string.Format(Blip, "rId99") + "</w:drawing></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "image", "../media/photo.jpg") + relation("rId98", "comments", "../comments.xml")) }
        }, new Dictionary<string, byte[]> { { "media/photo.jpg", File.ReadAllBytes(Path.Combine(folder, "photo.jpg")) }, { "comments.xml", Encoding.ASCII.GetBytes("<x>SECRET comment</x>") } }));
        Check("Word: a photo in a folder at the top loses its details too " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Text.Contains("media/photo.jpg") && !result.Warnings.Contains("not one this tool knows"));

        // Word: headers for the first page and even pages, which stay in the file after they are switched off
        Func<string, byte[]> header = words => Encoding.ASCII.GetBytes("<w:hdr xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:p><w:r><w:t>" + words + "</w:t></w:r></w:p></w:hdr>");
        Func<string, byte[]> headed = setting => EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", text => { int at = text.IndexOf('>', text.LastIndexOf("<w:sectPr", StringComparison.Ordinal)) + 1; return text.Substring(0, at) + "<w:headerReference xmlns:r=\"" + Links + "\" w:type=\"first\" r:id=\"rId99\"/><w:footerReference xmlns:r=\"" + Links + "\" w:type=\"even\" r:id=\"rId98\"/><w:headerReference xmlns:r=\"" + Links + "\" w:type=\"default\" r:id=\"rId97\"/>" + setting + text.Substring(at); } },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "header", "header91.xml") + relation("rId98", "footer", "footer92.xml") + relation("rId97", "header", "header93.xml")) }
        }, new Dictionary<string, byte[]> { { "word/header91.xml", header("SECRET first") }, { "word/footer92.xml", header("SECRET even") }, { "word/header93.xml", header("KEEP header") } });
        result = Clean(".docx", headed(""));
        Check("Word: headers and footers that are switched off are gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Text.Contains("KEEP header") && result.Found.Contains("switched off"));
        Check("Word: a first-page header that is in use stays", Clean(".docx", headed("<w:titlePg/>")).Text.Contains("SECRET first"));

        // Word: the dots per inch of a picture, which decide the size of a repeating background
        Func<System.Drawing.Imaging.ImageFormat, System.Drawing.Imaging.PixelFormat, byte[]> sharp = (format, kind) => { using (var image = new Bitmap(30, 30, kind)) using (var stream = new MemoryStream()) { image.SetResolution(300, 300); image.Save(stream, format); return stream.ToArray(); } };
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:drawing>" + string.Format(Blip, "rId97") + string.Format(Blip, "rId98") + string.Format(Blip, "rId99") + "</w:drawing></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId97", "image", "media/sharp1.jpg") + relation("rId98", "image", "media/sharp2.png") + relation("rId99", "image", "media/sharp3.png")) }
        }, new Dictionary<string, byte[]> { { "word/media/sharp1.jpg", sharp(System.Drawing.Imaging.ImageFormat.Jpeg, System.Drawing.Imaging.PixelFormat.Format24bppRgb) }, { "word/media/sharp2.png", sharp(System.Drawing.Imaging.ImageFormat.Png, System.Drawing.Imaging.PixelFormat.Format24bppRgb) }, { "word/media/sharp3.png", sharp(System.Drawing.Imaging.ImageFormat.Png, System.Drawing.Imaging.PixelFormat.Format32bppArgb) } }));
        bool able;
        using (var image = new Bitmap(new MemoryStream(sharp(System.Drawing.Imaging.ImageFormat.Png, System.Drawing.Imaging.PixelFormat.Format24bppRgb)))) able = image.HorizontalResolution > 200;
        if (!able) { skipped++; Console.WriteLine("SKIP  Word: this system doesn't save dots per inch"); }
        else Check("Word: pictures keep their dots per inch " + result.Problem, result.Problem == "" && new[] { "sharp1.jpg", "sharp2.png", "sharp3.png" }.All(name => { using (var image = new Bitmap(new MemoryStream(Part(result.Data, "word/media/" + name)))) return Math.Abs(image.HorizontalResolution - 300) < 1; }));

        // Word: a sideways photo with its right half cropped off, a cropped drawing, and a footnote of hidden text
        string crop = "<pic:blipFill xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">{0}<a:srcRect xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" r=\"50000\"/></pic:blipFill>";
        string drawing = string.Format(Blip, "rId98").Replace("/>", "><a:extLst><a:ext uri=\"x\"><v:svgBlip xmlns:v=\"http://schemas.microsoft.com/office/drawing/2016/SVG/main\" r:embed=\"rId97\"/></a:ext></a:extLst></a:blip>");
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:drawing>" + string.Format(crop, string.Format(Blip, "rId99").Replace("/>", "><a:extLst><a:ext uri=\"y\"><e:imgProps xmlns:e=\"http://schemas.microsoft.com/office/drawing/2010/main\"><e:imgLayer r:embed=\"rId94\"/></e:imgProps></a:ext></a:extLst></a:blip>")) + "</w:drawing></w:r><w:r><w:drawing>" + string.Format(crop, drawing) + "</w:drawing></w:r><w:r><w:rPr><w:vanish/></w:rPr><w:footnoteReference w:id=\"5\"/></w:r><w:r><w:footnoteReference w:id=\"6\"/></w:r><w:hyperlink xmlns:r=\"" + Links + "\" r:id=\"rId93\"><w:r><w:t>plan</w:t></w:r></w:hyperlink></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "image", "media/sideways.jpg") + relation("rId98", "image", "media/drawing.png") + relation("rId97", "image", "media/drawing.svg") + relation("rId94", "hdphoto", "media/original.wdp") + relation("rId93", "hyperlink", "Clients/plan.docx") + relation("rId95", "footnotes", "footnotes.xml")) },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Default Extension=\"svg\" ContentType=\"image/svg+xml\"/>") }
        }, new Dictionary<string, byte[]> { { "word/media/sideways.jpg", File.ReadAllBytes(Path.Combine(folder, "photo.jpg")) }, { "word/media/drawing.png", picture }, { "word/media/original.wdp", Encoding.ASCII.GetBytes("SECRET original") }, { "word/media/drawing.svg", Encoding.ASCII.GetBytes("<svg>SECRET</svg>") },
            { "word/footnotes.xml", Encoding.ASCII.GetBytes("<w:footnotes xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:footnote w:type=\"separator\" w:id=\"-1\"/><w:footnote w:id=\"5\"><w:p><w:r><w:t>SECRET note</w:t></w:r></w:p></w:footnote><w:footnote w:id=\"6\"><w:p><w:r><w:t>KEEP note</w:t></w:r></w:p></w:footnote></w:footnotes>") } }));
        Check("Word: the footnote of hidden text is gone, and others stay " + result.Problem, result.Problem == "" && !result.Text.Contains("SECRET note") && result.Text.Contains("KEEP note") && result.Text.Contains("separator"));
        Check("Word: the original kept behind a picture effect is gone, and a link to a nearby file is pointed out", result.Problem == "" && !result.Text.Contains("original.wdp") && !result.Text.Contains("imgProps") && result.Warnings.Contains("Clients/plan.docx"));
        Check("Word: the full version of a cropped drawing is gone", result.Problem == "" && !result.Text.Contains("drawing.svg") && !result.Text.Contains("svgBlip"));
        if (result.Problem == "") using (var sideways = new Bitmap(new MemoryStream(Part(result.Data, "word/media/sideways.jpg")))) Check("Word: a sideways photo isn't turned, and the right half is cut off", sideways.Width == 100 && sideways.Height == 100 && sideways.GetPixel(50, 50).R > 200);

        // Word: whole paragraphs and a whole table deleted with Track Changes, ink, an older-style black box, and a main part with another name
        string gone = "<w:rPr><w:del w:id=\"96\" w:author=\"x\"/></w:rPr>", cut = "<w:del w:id=\"97\" w:author=\"x\"><w:r><w:delText>SECRET</w:delText></w:r></w:del>";
        byte[] renamed = EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:t>KEEP first</w:t></w:r></w:p><w:p><w:pPr>" + gone + "</w:pPr>" + cut + "</w:p><w:p><w:pPr>" + gone + "</w:pPr><w:r><w:t>KEEP joined </w:t></w:r>" + cut + "</w:p><w:p><w:pPr/><w:r><w:t>KEEP last</w:t></w:r></w:p>" +
                "<w:tbl><w:tblPr><w:tblCaption w:val=\"SECRET caption\"/></w:tblPr><w:tr><w:tc><w:p><w:r><w:t>KEEP row</w:t></w:r></w:p></w:tc></w:tr><w:tr><w:tblPrEx><w:tblPrExChange w:id=\"94\" w:author=\"SECRET Person\"/></w:tblPrEx><w:tc><w:p/></w:tc></w:tr></w:tbl><w:tbl><w:tr><w:trPr><w:del w:id=\"98\" w:author=\"x\"/></w:trPr><w:tc><w:p>" + cut + "</w:p></w:tc></w:tr></w:tbl><w:p><w:r><w:pict><v:rect xmlns:v=\"urn:schemas-microsoft-com:vml\" fillcolor=\"black [3213]\" alt=\"SECRET folder\"/></w:pict></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "customXml", "ink/ink1.xml")) }
        }, new Dictionary<string, byte[]> { { "word/ink/ink1.xml", Encoding.ASCII.GetBytes("<ink xmlns=\"http://www.w3.org/2003/InkML\"><timestamp timeString=\"SECRET time\"/></ink>") } });
        renamed = Rename(renamed, "word/document", "word/document2", "word/_rels/document", "word/_rels/document2");
        renamed = EditZip(renamed, new Dictionary<string, Func<string, string>> { { "_rels/.rels", text => text.Replace("word/document.xml", "word/document2.xml") }, { "[Content_Types].xml", text => text.Replace("/word/document.xml", "/word/document2.xml") } });
        result = Clean(".docx", renamed);
        Check("Word: a main part with another name can be cleaned " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret));
        if (result.Problem == "")
        {
            var page = System.Xml.Linq.XDocument.Parse(PartText(result.Data, "word/document2.xml"));
            var lines = page.Descendants().Where(e => e.Name.LocalName == "p").Select(e => e.Value).ToList();
            Check("Word: deleted paragraphs are gone, and what is left of one joins the next", lines.IndexOf("KEEP joined KEEP last") == lines.IndexOf("KEEP first") + 1);
            Check("Word: a deleted table is gone, and the other one stays", page.Descendants().Count(e => e.Name.LocalName == "tbl") == 1 && result.Text.Contains("KEEP row"));
            Check("Word: pen drawings and older-style black boxes are pointed out", result.Warnings.Contains("pen drawings") && result.Warnings.Contains("black shape"));
        }
        string nested = string.Concat(Enumerable.Repeat("<w:ins>", 5000)) + string.Concat(Enumerable.Repeat("</w:ins>", 5000));
        Check("Office: a trick file with endless nesting is refused", Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>> { { "word/document.xml", body(nested) } })).Problem.Contains("damaged"));
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:drawing>" + string.Format(Blip, "rId99") + "</w:drawing></w:r><w:r><w:drawing><s:wsp xmlns:s=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><s:spPr><a:solidFill xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:srgbClr val=\"FFFFFF\"/></a:solidFill></s:spPr></s:wsp></w:drawing></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "image", "media/my%20logo.png")) },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Default Extension=\"png\" ContentType=\"image/png\"/>") }
        }, new Dictionary<string, byte[]> { { "word/media/my%20logo.png", picture } }));
        Check("Word: a picture with a coded name stays " + result.Problem, result.Text.Contains("my%20logo.png"));
        // Office writes links like this when it loses a picture
        var lost = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>
        {
            { "word/document.xml", body("<w:p><w:r><w:drawing>" + string.Format(Blip, "rId99") + "</w:drawing></w:r></w:p>") },
            { "word/_rels/document.xml.rels", relations(relation("rId99", "image", "../NULL") + relation("rId98", "image", "media/unused.png")) }
        }));
        string links = PartText(lost.Data, "word/_rels/document.xml.rels");
        Check("Word: the link of a picture that was already lost stays " + lost.Problem, lost.Problem == "" && links.Contains("rId99") && !links.Contains("rId98"));
        Check("Word: a white box is pointed out", result.Warnings.Contains("filled shape"));
        Check("Office: a trick file that unpacks to too much text is refused", Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>>(), new Dictionary<string, byte[]> { { "word/big.xml", new byte[201 * 1024 * 1024] } })).Problem.Contains("too large"));

        // Excel: hidden the way LibreOffice writes it, and an old-style button with a line break
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { "xl/worksheets/sheet1.xml", text => System.Text.RegularExpressions.Regex.Replace(text, "hidden=\"1\"", "hidden=\"true\"") } },
            new Dictionary<string, byte[]> { { "xl/drawings/old.vml", Encoding.ASCII.GetBytes("<xml><div>one<br>two</div></xml>") } }));
        Check("Excel: rows hidden by LibreOffice are pointed out, and old-style buttons open " + result.Problem, result.Problem == "" && result.Warnings.Contains("rows or columns are hidden"));

        // Excel: a covered cell with a link and a shared formula
        string sheet = "xl/worksheets/sheet1.xml";
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>>
        {
            { sheet, text => Before(System.Text.RegularExpressions.Regex.Replace(text, "<c r=\"A2\"( s=\"\\d+\")[^>]*>.*?</c>", "<c r=\"A2\"$1><f t=\"shared\" ref=\"A2:B2\" si=\"0\">\"SECRET\"</f><v>1</v></c><c r=\"B2\"><f t=\"shared\" si=\"0\"/><v>7</v></c>"), "<pageMargins", "<hyperlinks><hyperlink ref=\"A2\" location=\"Extra!A1\" display=\"SECRET display\"/></hyperlinks>") }
        }));
        Check("Excel: a covered formula and link are gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !PartText(result.Data, sheet).Contains("hyperlink"));
        Check("Excel: a cell that shared the formula keeps its value", result.Problem == "" && PartText(result.Data, sheet).Contains("<v>7</v>") && !PartText(result.Data, sheet).Contains("shared"));
        Check("Excel: a chart that may hold covered values is pointed out", result.Warnings.Contains("chart, table or pivot"));
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>>
        {
            { "xl/styles.xml", text => text.Replace("<numFmts count=\"0\"/>", "").Replace("<numFmts count=\"0\" />", "").Replace("<fonts", "<numFmts count=\"1\"><numFmt numFmtId=\"170\" formatCode=\";;;\"/></numFmts><fonts").Replace("</cellXfs>", "<xf numFmtId=\"170\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellXfs>") },
            { sheet, text => { int count = System.Text.RegularExpressions.Regex.Matches(PartText(excel, "xl/styles.xml").Split(new[] { "<cellXfs" }, StringSplitOptions.None)[1].Split(new[] { "</cellXfs>" }, StringSplitOptions.None)[0], "<xf ").Count; return Before(text, "</sheetData>", "<row r=\"9\"><c r=\"A9\" s=\"" + count + "\"><v>5</v></c></row>"); } }
        }));
        Check("Excel: values hidden by their number format are pointed out", result.Warnings.Contains("hidden number format"));

        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { "xl/styles.xml", text => System.Text.RegularExpressions.Regex.Replace(text, "<color [^>]*/>", "<color auto=\"1\"/>") } }));
        Check("Excel: a black cell with automatic text color is emptied", result.Problem == "" && !result.Text.Contains(Secret));
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { "xl/styles.xml", text => System.Text.RegularExpressions.Regex.Replace(text, "<color [^>]*/>", "<color rgb=\"FF99CCFF\"/>") } }));
        Check("Excel: a black cell with light text is kept and pointed out", result.Text.Contains("SECRET covered") && result.Warnings.Contains("black background and text"));

        // Excel: shades right next to black, and a saved scenario
        Func<string, string, string> tinted = (text, tint) => System.Text.RegularExpressions.Regex.Replace(text, "<(fgColor|color) [^>]*/>", "<$1 theme=\"1\" tint=\"" + tint + "\"/>");
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { "xl/styles.xml", text => tinted(text, "0.14999847407452621") }, { sheet, text => text.Replace("</sheetData>", "</sheetData><protectedRanges><protectedRange name=\"a\" sqref=\"A1\" securityDescriptor=\"SECRET-S-1-5\"/></protectedRanges><scenarios><scenario name=\"SECRET plan\" user=\"SECRET Person\"><inputCells r=\"A1\" val=\"5\"/></scenario></scenarios>") } }));
        Check("Excel: a cell in a shade next to black is emptied, and a scenario is gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Found.Contains("Saved scenarios"));
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { "xl/styles.xml", text => tinted(text, "0.5") } }));
        Check("Excel: a grey cell is kept", result.Text.Contains("SECRET covered"));

        // Excel and Word: the scrambled password of a lock against editing
        Func<string, string> locked = added => Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>> { { sheet, text => text.Replace("</sheetData>", "</sheetData><sheetProtection sheet=\"1\"" + added + "/>") } })).Warnings;
        Check("Excel: a scrambled password is pointed out, and a lock without one isn't", locked(" password=\"CC1A\"").Contains("scrambled form") && !locked("").Contains("scrambled form"));
        result = Clean(".docx", EditZip(word, new Dictionary<string, Func<string, string>> { { "word/settings.xml", text => Before(text, "</w:settings>", "<w:documentProtection w:edit=\"readOnly\" w:enforcement=\"1\" w:hash=\"abc=\" w:salt=\"def=\"/>") } }));
        Check("Word: a scrambled password is pointed out " + result.Problem, result.Problem == "" && result.Warnings.Contains("scrambled form"));

        // Excel: sheets in a folder of another name, which other programs can use
        byte[] moved = Rename(excel, "xl/worksheets/sheet1", "xl/pages/sheet1", "xl/worksheets/sheet2", "xl/pages/sheet2", "xl/worksheets/_rels/sheet1", "xl/pages/_rels/sheet1");
        moved = EditZip(moved, new Dictionary<string, Func<string, string>> { { "xl/_rels/workbook.xml.rels", text => text.Replace("worksheets/", "pages/") }, { "[Content_Types].xml", text => text.Replace("/xl/worksheets/", "/xl/pages/") } });
        result = Clean(".xlsx", moved);
        Check("Excel: sheets in another folder keep their words, and black cells are emptied " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Text.Contains(Keep) && result.Text.Contains("xl/pages/") && !result.Text.Contains("xl/worksheets/") && !result.Warnings.Contains("not one this tool knows"));

        // Excel: headings of a table, checkboxes next to a comment, a filtered chart line and the names of people who shared the file
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>>
        {
            { sheet, text => Before(text, "</worksheet>", "<tableParts xmlns:r=\"" + Links + "\" count=\"1\"><tablePart r:id=\"rId99\"/></tableParts>") },
            { "xl/worksheets/_rels/sheet1.xml.rels", relations(relation("rId99", "table", "../tables/table1.xml")) },
            { "xl/workbook.xml", text => Before(text, "</workbook>", "<customWorkbookViews><customWorkbookView name=\"Sam Sample - Personal View\"/></customWorkbookViews>") },
            { "xl/charts/chart1.xml", text => text.Replace("</plotArea>", "<extLst><ext uri=\"x\"><f:filteredBarSeries xmlns:f=\"http://schemas.microsoft.com/office/drawing/2012/chart\">SAM NUMBERS</f:filteredBarSeries></ext></extLst></plotArea>").Replace("</c:plotArea>", "<c:extLst><c:ext uri=\"x\"><f:filteredBarSeries xmlns:f=\"http://schemas.microsoft.com/office/drawing/2012/chart\">SAM NUMBERS</f:filteredBarSeries></c:ext></c:extLst></c:plotArea>") },
            { ExcelNotes(excel), text => Before(text, "</xml>", "<v:shape xmlns:v=\"urn:schemas-microsoft-com:vml\" id=\"box\"><x:ClientData xmlns:x=\"urn:schemas-microsoft-com:office:excel\" ObjectType=\"Checkbox\"/></v:shape>") }
        }, new Dictionary<string, byte[]> { { "xl/tables/table1.xml", Encoding.ASCII.GetBytes("<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" ref=\"A2:A3\"/>") } }));
        Check("Excel: table headings on black are kept and pointed out " + result.Problem, result.Text.Contains("SECRET covered") && result.Warnings.Contains("headings on a black"));
        Check("Excel: a checkbox stays when the comment next to it goes", result.Text.Contains("\"Checkbox\"") && !result.Text.Contains("\"Note\""));
        Check("Excel: filtered chart data and names of shared views are gone", result.Problem == "" && !result.Text.Contains("SAM NUMBERS") && !result.Text.Contains("Personal View"));

        // PowerPoint: black and readable highlights, and something outside the slide
        Func<string, string, string> run = (ink, words) => "<a:r><a:rPr>" + ink + "<a:highlight><a:srgbClr val=\"000000\"/></a:highlight><a:hlinkClick xmlns:r=\"" + Links + "\" r:id=\"rId98\" tooltip=\"" + words + "\"/></a:rPr><a:t>" + words + "</a:t></a:r>";
        result = Clean(".pptx", EditZip(slides, new Dictionary<string, Func<string, string>>
        {
            { "ppt/slides/slide1.xml", text => Before(Before(text, "</p:sld>", "<p:extLst><p:ext uri=\"x\"><c:commentRel xmlns:c=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\" xmlns:r=\"" + Links + "\" r:id=\"rId97\"/></p:ext></p:extLst>"), "</p:spTree>", "<p:sp><p:nvSpPr><p:cNvPr id=\"90\" name=\"x\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"-5000000\" y=\"0\"/><a:ext cx=\"1000\" cy=\"1000\"/></a:xfrm></p:spPr><p:txBody><a:bodyPr/><a:p>" + run("", "SECRET words") + run("", "SECRET shade").Replace("<a:srgbClr val=\"000000\"/>", "<a:schemeClr val=\"tx1\"><a:lumMod val=\"85000\"/><a:lumOff val=\"15000\"/></a:schemeClr>") + run("", "KEEP grey").Replace("<a:srgbClr val=\"000000\"/>", "<a:schemeClr val=\"tx1\"><a:lumMod val=\"50000\"/><a:lumOff val=\"50000\"/></a:schemeClr>") + run("<a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill>", "KEEP white") + "<m:r xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><a:rPr><a:highlight><a:srgbClr val=\"000000\"/></a:highlight></a:rPr><m:t>SECRET sum</m:t></m:r>" + "</a:p></p:txBody></p:sp>" +
                "<p:graphicFrame><a:tbl><a:tblPr firstRow=\"1\"><a:tableStyleId>x</a:tableStyleId></a:tblPr><a:tr><a:tc><a:txBody><a:p><a:r><a:t>KEEP heading</a:t></a:r></a:p></a:txBody><a:tcPr><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:tcPr></a:tc></a:tr><a:tr><a:tc><a:txBody><a:p><a:r><a:t>SECRET cell</a:t></a:r></a:p></a:txBody><a:tcPr><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:tcPr></a:tc><a:tc><a:txBody><a:p><a:r><a:t>KEEP cell</a:t></a:r></a:p></a:txBody><a:tcPr/></a:tc></a:tr></a:tbl></p:graphicFrame>") },
            { "ppt/slides/_rels/slide1.xml.rels", relations(relation("rId98", "hyperlink", "https://keep.example/")) }
        }));
        Check("PowerPoint: text under black is gone, light text on black is kept " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Text.Contains("KEEP white") && result.Text.Contains("KEEP grey") && result.Text.Contains("KEEP cell") && result.Text.Contains("KEEP heading"));
        Check("PowerPoint: the pointer to a removed comment is gone", result.Problem == "" && !PartText(result.Data, "ppt/slides/slide1.xml").Contains("commentRel"));
        Check("PowerPoint: something outside the slide is pointed out", result.Warnings.Contains("outside the slide"));
        // PowerPoint: a slide that a script took off the list without deleting it
        result = Clean(".pptx", EditZip(slides, new Dictionary<string, Func<string, string>>
        {
            { "ppt/_rels/presentation.xml.rels", relations(relation("rId99", "slide", "slides/slide99.xml")) },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Override PartName=\"/ppt/slides/slide99.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>") }
        }, new Dictionary<string, byte[]> { { "ppt/slides/slide99.xml", Encoding.ASCII.GetBytes("<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"><p:cSld name=\"SECRET slide\"/></p:sld>") } }));
        Check("PowerPoint: a slide that is no longer listed is gone, and the others stay " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("slide99") && result.Text.Contains("ppt/slides/slide1.xml") && result.Found.Contains("Deleted slides"));
        Check("PowerPoint: ordinary files have none", !Clean(".pptx", slides).Found.Contains("Deleted slides") && !Clean(".xlsx", excel).Found.Contains("Deleted slides"));

        // Excel: the same for a sheet, whose words are kept in a list that all sheets share
        result = Clean(".xlsx", EditZip(excel, new Dictionary<string, Func<string, string>>
        {
            { "xl/worksheets/sheet1.xml", text => Before(text, "</sheetData>", "<row r=\"90\"><c r=\"A90\" t=\"s\"><v>1</v></c></row>") },
            { "xl/_rels/workbook.xml.rels", relations(relation("rId98", "sharedStrings", "sharedStrings.xml") + relation("rId99", "worksheet", "worksheets/sheet99.xml")) },
            { "[Content_Types].xml", text => Before(text, "</Types>", "<Override PartName=\"/xl/worksheets/sheet99.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>") }
        }, new Dictionary<string, byte[]>
        {
            { "xl/sharedStrings.xml", Encoding.ASCII.GetBytes("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>SECRET shared</t></si><si><t>KEEP shared</t></si></sst>") },
            { "xl/worksheets/sheet99.xml", Encoding.ASCII.GetBytes("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row></sheetData></worksheet>") }
        }));
        Check("Excel: a sheet that is no longer listed is gone, with its text " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("sheet99") && result.Text.Contains("KEEP shared") && result.Found.Contains("Deleted slides"));

        // PowerPoint: add-ins on the slide, a picture moved sideways inside its crop, and an equation in the speaker notes
        string addIn = "<p:graphicFrame><a:graphic><a:graphicData><we:webextensionref xmlns:we=\"http://schemas.microsoft.com/office/webextensions/webextension/2010/11\" xmlns:r=\"" + Links + "\" r:id=\"rId96\"/></a:graphicData></a:graphic></p:graphicFrame>";
        result = Clean(".pptx", EditZip(slides, new Dictionary<string, Func<string, string>>
        {
            { "ppt/slides/slide1.xml", text => Before(text, "</p:spTree>", addIn + "<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Choice Requires=\"we\">" + addIn + "</mc:Choice><mc:Fallback><p:pic><p:nvPicPr><p:cNvPr id=\"91\" name=\"x\"/></p:nvPicPr><p:blipFill>" + string.Format(Blip, "rId95") + "<a:srcRect l=\"20000\" r=\"-20000\"/></p:blipFill></p:pic></mc:Fallback></mc:AlternateContent>") },
            { "ppt/slides/_rels/slide1.xml.rels", relations("<Relationship Id=\"rId96\" Type=\"http://schemas.microsoft.com/office/2011/relationships/webextension\" Target=\"../webextensions/webextension1.xml\"/>" + relation("rId95", "image", "../media/slid.png")) },
            { "ppt/notesSlides/notesSlide1.xml", text => Before(text, "</a:p>", "<m:r xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:t>SECRET sum</m:t></m:r>") }
        }, new Dictionary<string, byte[]> { { "ppt/webextensions/webextension1.xml", Encoding.ASCII.GetBytes("<x>SECRET add-in</x>") }, { "ppt/media/slid.png", picture } }));
        Check("PowerPoint: an add-in and an equation in the notes are gone, and nothing points to them " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("webextension"));
        Check("PowerPoint: the add-in's picture takes its place, and its shifted crop is pointed out", PartText(result.Data, "ppt/slides/slide1.xml").Contains("rId95") && result.Text.Contains("slid.png") && !PartText(result.Data, "ppt/slides/slide1.xml").Contains("AlternateContent") && result.Warnings.Contains("cropped picture still holds"));
        string master = "ppt/slideMasters/slideMaster1.xml", box = "<p:sp><p:nvSpPr><p:cNvPr id=\"90\" name=\"x\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/><a:p>" + run("<a:solidFill><a:schemeClr val=\"{0}\"/></a:solidFill>", "SECRET {0}").Replace("srgbClr val=\"000000\"", "schemeClr val=\"bg1\"").Replace("</a:srgbClr>", "</a:schemeClr>") + "</a:p></p:txBody></p:sp>";
        result = Clean(".pptx", EditZip(slides, new Dictionary<string, Func<string, string>>
        {
            { master, text => text.Replace("bg1=\"lt1\"", "bg1=\"dk1\"").Replace("tx1=\"dk1\"", "tx1=\"lt1\"") },
            { "ppt/slides/slide1.xml", text => Before(text, "</p:spTree>", string.Format(box, "bg1") + string.Format(box, "tx1")) },
            { "ppt/slides/_rels/slide1.xml.rels", relations(relation("rId98", "hyperlink", "https://keep.example/")) }
        }));
        Check("PowerPoint: black and white are told apart on dark designs " + result.Problem, result.Problem == "" && !result.Text.Contains("SECRET bg1") && result.Text.Contains("SECRET tx1"));
        Check("PowerPoint: an ordinary slide isn't", !Clean(".pptx", slides).Warnings.Contains("outside the slide"));
    }

    static void MediaCases(string folder)
    {
        byte[] secret = Encoding.ASCII.GetBytes("LYRICSBEGIN SECRET words LYRICS200"), oldTag = Encoding.ASCII.GetBytes("TAGSECRET song".PadRight(128, '\0'));

        // MP3: data in the middle and at the end, where no tag reader looks
        byte[] sound = Clean(".mp3", File.ReadAllBytes(Path.Combine(folder, "song.mp3"))).Data;
        Check("MP3: cleaning twice changes nothing", Clean(".mp3", sound).Data.SequenceEqual(sound));
        int middle = Enumerable.Range(sound.Length / 2, 2000).First(i => sound[i] == sound[0] && sound[i + 1] == sound[1] && (sound[i + 2] & 0x0C) == (sound[2] & 0x0C) && Clean(".mp3", sound.Take(i).ToArray()).Data.Length == i);
        var result = Clean(".mp3", sound.Take(middle).Concat(secret).Concat(sound.Skip(middle)).Concat(secret).Concat(oldTag).ToArray());
        Check("MP3: data between and after the sound is gone, and the sound is unchanged " + result.Problem, result.Data.SequenceEqual(sound));

        // FLAC: MP3-style tags around it
        byte[] flac = Clean(".flac", File.ReadAllBytes(Path.Combine(folder, "song.flac"))).Data, front = Encoding.ASCII.GetBytes("ID3\u0004\0\0\0\0\0\u0006SECRET");
        result = Clean(".flac", front.Concat(flac).Concat(oldTag).ToArray());
        Check("FLAC: tags before and after it are gone, and the sound is unchanged " + result.Problem, result.Data.SequenceEqual(flac));

        // WAV: a few stray bytes at the end
        byte[] wav = Clean(".wav", File.ReadAllBytes(Path.Combine(folder, "voice.wav"))).Data;
        result = Clean(".wav", wav.Concat(Encoding.ASCII.GetBytes("SECRET")).ToArray());
        Check("WAV: stray bytes at the end are gone and reported", result.Data.SequenceEqual(wav) && result.Found.Contains("Leftover"));

        byte[] unfinished = (byte[])wav.Clone();
        BitConverter.GetBytes(0).CopyTo(unfinished, IndexOf(unfinished, "data") + 4);
        Check("WAV: an unfinished recording is refused, not saved without sound", Clean(".wav", unfinished).Problem.Contains("not finished"));

        // Video: the main folder of clip.mov is the last thing in the file, so it can grow
        byte[] video = File.ReadAllBytes(Path.Combine(folder, "clip.mov"));
        int movie = IndexOf(video, "moov") - 4;
        Check("Video: the camera or software name in the format is gone", !Clean(".mov", video).Text.Contains("libx264\0"));
        byte[] switchedOff = (byte[])video.Clone();
        switchedOff[Encoding.GetEncoding(28591).GetString(switchedOff).IndexOf("tkhd", StringComparison.Ordinal) + 7] = 0;
        Check("Video: a track that players skip is pointed out", Clean(".mov", switchedOff).Warnings.Contains("switched off") && !Clean(".mov", video).Warnings.Contains("switched off"));
        byte[] located = video.Concat(Box("gps ", Encoding.ASCII.GetBytes("SECRET place"))).ToArray();
        BigEndian(located, movie, located.Length - movie);
        result = Clean(".mov", located);
        Check("Video: a location part this tool doesn't know is gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && result.Found.Contains("gps"));
        // Songs: a tag that lies about its size, and two recordings joined into one
        Check("MP3: a trick tag with no size is refused", Clean(".mp3", sound.Concat(Encoding.ASCII.GetBytes("APETAGEX")).Concat(new byte[24]).ToArray()).Problem.Contains("damaged"));
        byte[] frame = new byte[] { 0xFF, 0xFB, 0x94, 0xC4 }.Concat(new byte[380]).ToArray(), other = Enumerable.Range(0, 20).SelectMany(i => frame).ToArray();
        Check("MP3: a second recording in another format is kept", Clean(".mp3", sound.Concat(other).ToArray()).Data.SequenceEqual(sound.Concat(other)));
        byte[] trimmed = (byte[])video.Clone();
        int edits = IndexOf(trimmed, "elst") + 4, length = Encoding.GetEncoding(28591).GetString(trimmed).IndexOf("mdhd", StringComparison.Ordinal) + 4;
        BigEndian(trimmed, length + 16, 30 * (int)Big(trimmed, length + 12));
        result = Clean(".mov", trimmed);
        Check("Video: a part that was only hidden by trimming is pointed out", edits > 4 && result.Warnings.Contains("29 seconds") && !Clean(".mov", video).Warnings.Contains("trimmed"));

        // Location records that dashcams mix into the video data, and that drones write as subtitles
        byte[] sample = Encoding.ASCII.GetBytes("SECRET location track"), place = Encoding.ASCII.GetBytes("SECRET 12.34567,1.234");
        int data = IndexOf(video, "mdat") - 4, end = data + (int)Big(video, data);
        byte[] dashcam = video.Take(end).Concat(Encoding.ASCII.GetBytes("freeGPS SECRET")).Concat(video.Skip(end)).ToArray();
        BigEndian(dashcam, data, end + 14 - data);
        result = Clean(".mov", dashcam);
        Check("Video: dashcam records in the video data are gone " + result.Problem, result.Problem == "" && !result.Text.Contains("freeGPS") && result.Found.Contains("between the sound"));
        Check("Video: ordinary video has no such records", !Clean(".mov", video).Found.Contains("between the sound"));
        byte[] titles = (byte[])video.Clone();
        Encoding.ASCII.GetBytes("sbtl").CopyTo(titles, IndexOf(titles, "mhlrmeta") + 4);
        Encoding.ASCII.GetBytes("SECRET GPS at 3.14159").CopyTo(titles, Encoding.GetEncoding(28591).GetString(titles).IndexOf("SECRET location track", StringComparison.Ordinal));
        Check("Video: subtitles that only mention GPS are kept", Clean(".mov", titles).Text.Contains("SECRET GPS at"));
        sample.CopyTo(titles, Encoding.GetEncoding(28591).GetString(titles).IndexOf("SECRET GPS at", StringComparison.Ordinal));
        result = Clean(".mov", titles);
        Check("Video: subtitles are kept and pointed out", result.Text.Contains("SECRET location track") && result.Warnings.Contains("text track"));
        place.CopyTo(titles, Encoding.GetEncoding(28591).GetString(titles).IndexOf("SECRET location track", StringComparison.Ordinal));
        result = Clean(".mov", titles);
        Check("Video: subtitles that hold a location are gone " + result.Problem, place.Length == sample.Length && result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("12.34567"));

        // Songs from the iTunes Store keep the buyer's name inside the description of the sound
        byte[] bought = (byte[])video.Clone();
        int part = IndexOf(bought, "chan");
        Encoding.ASCII.GetBytes("pinfSECRET").CopyTo(bought, part);
        result = Clean(".mov", bought);
        Check("Video: a name inside the sound format is gone " + result.Problem, result.Problem == "" && !result.Text.Contains("pinf") && result.Found.Contains("pinf") && result.Text.Contains("esds"));

        // A recording that is saved again in another program while it is open here
        string changing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".wav"), cleaned = changing + "-clean.wav", refusal = "";
        try
        {
            File.Copy(Path.Combine(folder, "voice.wav"), changing);
            using (var file = ScrubFile.Open(changing))
            {
                using (var stream = new FileStream(changing, FileMode.Append)) stream.Write(new byte[100], 0, 100);
                try { file.Save(cleaned, text => { }, CancellationToken.None); } catch (InvalidDataException problem) { refusal = problem.Message; }
            }
            Check("WAV: a file that changed after it was opened is refused", refusal.Contains("changed since you opened it") && !File.Exists(cleaned));
        }
        finally { File.Delete(changing); File.Delete(cleaned); }

        // timecode.mov has a track with the name of the clip and the time of day
        result = Clean(".mov", File.ReadAllBytes(Path.Combine(folder, "timecode.mov")));
        Check("Video: the timecode track is gone " + result.Problem, result.Problem == "" && !result.Text.Contains(Secret) && !result.Text.Contains("mhlrtmcd") && result.Found.Contains("Timecode"));

        // clip.mov has a note from its encoder in the first frame, stored the way Tesla dashcams store location
        Check("Video: notes inside the frames are gone", Encoding.ASCII.GetString(video).Contains("x264 - core") && !Clean(".mov", video).Text.Contains("x264 - core"));
        byte[] deep = new byte[0];
        for (int i = 0; i < 300; i++) deep = Box("minf", deep);
        Check("Video: a trick file with endless folders is refused", Clean(".mov", Box("moov", deep)).Problem.Contains("damaged"));
        byte[] pieces = video.Concat(Box("moof", new byte[0])).ToArray();
        Check("Video: a data track that can't be blanked safely is refused", Clean(".mov", pieces).Problem.Contains("invisible data track"));
    }

    static void PictureCases(string folder)
    {
        // A small picture saved over a bigger one, which leaves a second end marker
        byte[] photo;
        using (var picture = Sample("first secret", 1)) photo = picture.ToJpeg();
        using (var file = new PictureFile(photo, false)) Check("JPG: a clean picture has no leftovers", !file.Found.Any(text => text.Contains("after the end")));
        using (var file = new PictureFile(photo.Concat(photo.Skip(500)).ToArray(), false)) Check("JPG: leftovers of a bigger picture are reported", file.Found.Any(text => text.Contains("after the end")));
        // A fax, with twice as many dots across as down
        byte[] fax;
        using (var image = new Bitmap(204, 98, System.Drawing.Imaging.PixelFormat.Format24bppRgb)) using (var stream = new MemoryStream()) { image.SetResolution(204, 98); image.Save(stream, System.Drawing.Imaging.ImageFormat.Tiff); fax = stream.ToArray(); }
        bool kept;
        using (var image = new Bitmap(new MemoryStream(fax))) kept = Math.Abs(image.HorizontalResolution - 204) < 1 && Math.Abs(image.VerticalResolution - 98) < 1;
        if (!kept) { skipped++; Console.WriteLine("SKIP  TIFF: this system doesn't save dots per inch"); }
        else using (var file = new PictureFile(fax, false)) Check("TIFF: a fax page isn't squashed", file.GetPage(0).Width == 204 && file.GetPage(0).Height == 204);
        Check("WebP: the sideways tag is read", PictureFile.WebpTurn(File.ReadAllBytes(Path.Combine(folder, "web.webp"))) == 6);
        Check("WebP: a cut-off file doesn't crash that", PictureFile.WebpTurn(File.ReadAllBytes(Path.Combine(folder, "web.webp")).Take(40).ToArray()) == 1);

        // A wide-color photo has to look the same without its profile. Its red of 200 is 216 in standard colors.
        try
        {
            byte[] wide = File.ReadAllBytes(Path.Combine(folder, "wide-color.png"));
            using (var file = new PictureFile(wide, false))
            using (var windows = WideColors(wide))
                Check("Colors: a wide-color picture is converted, by both readers (" + (Pixel(file.GetPage(0), 5, 5) >> 16) + ", " + (Pixel(windows, 5, 5) >> 16) + ")", Math.Abs((Pixel(file.GetPage(0), 5, 5) >> 16) - 216) <= 3 && Math.Abs((Pixel(windows, 5, 5) >> 16) - 216) <= 3);
        }
        catch (Exception problem) when (problem is TypeLoadException || problem is FileNotFoundException) { skipped++; Console.WriteLine("SKIP  Colors: " + problem.Message); }

        // Details in a PNG that Windows doesn't name
        byte[] plain;
        using (var picture = Sample("page", 0)) plain = picture.ToPng();
        Func<string, string> details = name => { using (var file = new PictureFile(name == "" ? plain : WithSection(plain, name), false)) return string.Join(", ", file.Found.Concat(file.Warnings)); };
        Check("PNG: a plain picture has no details " + details(""), details("") == "");
        Check("PNG: photo details, text notes and unknown sections are named", details("eXIf").Contains("GPS") && details("tEXt").Contains("Text notes") && details("iTXt").Contains("Text notes") && details("prVt").Contains("Other details"));

        // The mark Windows puts on files from the internet
        string marked = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N") + ".png"), copy = marked + "-clean.png";
        File.Copy(Path.Combine(folder, "cropped.png"), marked);
        InternetMark.Add(marked);
        if (!InternetMark.IsOn(marked)) { skipped++; Console.WriteLine("SKIP  Internet mark: this drive or system doesn't have it"); }
        else
        {
            using (var file = ScrubFile.Open(marked))
            {
                file.Save(copy, text => { }, CancellationToken.None);
                Check("Internet mark: the clean copy keeps it", InternetMark.IsOn(copy));
                File.Delete(marked);
                file.Save(copy, text => { }, CancellationToken.None);
                Check("Internet mark: the clean copy keeps it after the original is deleted", InternetMark.IsOn(copy));
            }
            using (var file = ScrubFile.Open(Path.Combine(folder, "cropped.png"))) file.Save(copy, text => { }, CancellationToken.None);
            Check("Internet mark: other files don't get one", !InternetMark.IsOn(copy));
        }
        File.Delete(marked);
        File.Delete(copy);

        // The PDF writer and its own check
        string path = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N") + ".pdf");
        PdfWriter.Write(path, 2, page => Sample("page", page), page => { }, CancellationToken.None);
        byte[] pdf = File.ReadAllBytes(path);
        File.Delete(path);
        PdfWriter.Write(path, 1, page => { var picture = Sample("page", page); picture.DotsAcross = 300; picture.DotsDown = 100; return picture; }, page => { }, CancellationToken.None);
        Check("PDF: a scanned page keeps its real size", Encoding.ASCII.GetString(File.ReadAllBytes(path)).Contains("MediaBox[0 0 72 144]"));
        File.Delete(path);
        Check("PDF check: a clean file passes", PdfWriter.FindProblem(pdf, 2) == null);
        Check("PDF check: a missing page is caught", PdfWriter.FindProblem(pdf, 3) != null);
        Check("PDF check: author details are caught", PdfWriter.FindProblem(Encoding.ASCII.GetBytes("/Author(x)").Concat(pdf).ToArray(), 2) != null);
        Check("PDF check: leftover data is caught", PdfWriter.FindProblem(pdf.Concat(new byte[] { 1 }).ToArray(), 2) != null);
        Check("PDF check: a cut-off file is caught", PdfWriter.FindProblem(pdf.Take(pdf.Length / 2).ToArray(), 2) != null);
    }

    // Kept apart so the other tests still run where this reader is missing
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static Picture WideColors(byte[] picture) => WindowsPictures.Load(picture, RotateFlipType.RotateNoneFlipNone);

    static int IndexOf(byte[] data, string word) => Encoding.GetEncoding(28591).GetString(data).LastIndexOf(word, StringComparison.Ordinal);
    static long Big(byte[] data, int at) => (long)data[at] << 24 | (long)data[at + 1] << 16 | (long)data[at + 2] << 8 | data[at + 3];
    static void BigEndian(byte[] data, int at, int value) { for (int i = 0; i < 4; i++) data[at + i] = (byte)(value >> 24 - i * 8); }
    static byte[] Box(string name, byte[] data) { var box = new byte[8].Concat(data).ToArray(); BigEndian(box, 0, box.Length); Encoding.ASCII.GetBytes(name).CopyTo(box, 4); return box; }

    // The file's text in the encodings used by these formats, plus everything inside if it is a zip
    static string AllText(byte[] data)
    {
        var text = new StringBuilder(Encoding.GetEncoding(28591).GetString(data));
        text.Append(Encoding.Unicode.GetString(data)).Append(Encoding.BigEndianUnicode.GetString(data));
        if (data.Length > 4 && data[0] == 'P' && data[1] == 'K')
            using (var zip = new ZipArchive(new MemoryStream(data)))
                foreach (var entry in zip.Entries)
                    using (var stream = entry.Open())
                    using (var memory = new MemoryStream()) { stream.CopyTo(memory); text.Append(entry.FullName).Append(AllText(memory.ToArray())); }
        return text.ToString();
    }

    static void Marks()
    {
        string file = Path.Combine(Path.GetTempPath(), "blackout-snip-test-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            // The strongest proof: two different secrets must give exactly the same file once erased
            using (Picture one = Sample("first secret", 1), two = Sample("other words!", 2))
            {
                Check("Different secrets start as different files", !one.ToPng().SequenceEqual(two.ToPng()));
                foreach (var picture in new[] { one, two }) picture.EraseBox(new Rectangle(40, 40, 220, 60));
                Check("Box: files are identical whatever was underneath", one.ToPng().SequenceEqual(two.ToPng()));
                Check("Box: only the marked area changed", Pixel(one, 40, 40) == 0 && Pixel(one, 259, 99) == 0 && Pixel(one, 39, 40) != 0 && Pixel(one, 260, 99) != 0);
            }
            using (Picture one = Sample("first secret", 1), two = Sample("other words!", 2))
            {
                var stroke = new List<PointF> { new PointF(40, 70), new PointF(260, 70) };
                foreach (var picture in new[] { one, two }) picture.EraseStroke(stroke, 45);
                Check("Brush: files are identical whatever was underneath", one.ToPng().SequenceEqual(two.ToPng()));
            }
            using (Picture one = Sample("first secret", 1), two = Sample("other words!", 2))
            {
                // Save the full picture first, then crop over the same file, which is how the Snipping Tool bug happened
                File.WriteAllBytes(file, one.ToPng());
                long fullSize = new FileInfo(file).Length;
                foreach (var picture in new[] { one, two }) picture.Crop(new Rectangle(0, 110, 300, 60));
                File.WriteAllBytes(file, one.ToPng());
                Check("Crop: the saved file shrinks and has no leftovers", new FileInfo(file).Length < fullSize && one.FindPngProblem(File.ReadAllBytes(file)) == null);
                Check("Crop: files are identical whatever was cut off", File.ReadAllBytes(file).SequenceEqual(two.ToPng()));

                // The check has to catch bad files too
                byte[] clean = one.ToPng();
                Check("Check catches leftover data after the picture", one.FindPngProblem(clean.Concat(new byte[] { 1 }).ToArray()) != null);
                Check("Check catches a hidden section", one.FindPngProblem(WithSection(clean, "tEXt")) != null);
                Check("Check catches a cut-off file", one.FindPngProblem(clean.Take(clean.Length - 5).ToArray()) != null);
                Check("Check catches an empty file", one.FindPngProblem(new byte[0]) != null);
                one.EraseBox(new Rectangle(0, 0, 5, 5));
                Check("Check catches a different picture", one.FindPngProblem(clean) != null);
            }

            // A crop on a file that hasn't been shown yet must happen only once
            using (var fresh = new PictureFile(Sample("first secret", 1).ToPng(), false))
            {
                fresh.Edit(0, picture => picture.Crop(new Rectangle(0, 0, 150, 200)));
                Check("Crop: happens only once", fresh.GetPage(0).Width == 150);
            }

            // Letting go of the memory must not lose a mark
            using (var fresh = new PictureFile(Sample("first secret", 1).ToPng(), false))
            {
                fresh.Edit(0, picture => picture.EraseBox(new Rectangle(40, 40, 220, 60)));
                fresh.Release();
                Check("Marks are still there after the picture is put away", Pixel(fresh.GetPage(0), 100, 70) == 0);
            }

            // Odd input must not crash or change anything it shouldn't
            using (var picture = Sample("first secret", 1))
            {
                byte[] before = picture.ToPng();
                picture.EraseBox(Rectangle.Empty);
                picture.EraseBox(new Rectangle(-50, -50, 20, 20));
                picture.EraseStroke(new List<PointF>(), 10);
                picture.Crop(new Rectangle(900, 900, 10, 10));
                Check("Marks outside the picture change nothing", before.SequenceEqual(picture.ToPng()));
                picture.EraseBox(new Rectangle(-10, -10, 9999, 9999));
                picture.EraseBox(new Rectangle(-10, -10, 9999, 9999));
                Check("Erasing everything, twice, leaves only black", Enumerable.Range(0, picture.Width).All(x => Pixel(picture, x, x % picture.Height) == 0));
            }
        }
        finally { File.Delete(file); }
    }

    // Same proof for the clipboard. This replaces whatever was copied before, so it only runs when asked.
    static void CopyAndPaste()
    {
        using (var picture = Sample("first secret", 1))
        {
            picture.EraseBox(new Rectangle(40, 40, 220, 60));
            using (var copy = picture.MakeCopy())
            {
                Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap, copy), true, 5, 100);
                using (var pasted = new Bitmap(Clipboard.GetImage())) Check("Clipboard: pasting gives exactly the erased picture", picture.Matches(pasted));
            }
            Clipboard.Clear();
        }
    }

    // Use the real window off screen: open samples, drag the mouse, change page, and save pictures of it to look at
    static void Window(string folder, string output)
    {
        // Keep work on the window's own thread, as the real app does
        WindowsFormsSynchronizationContext.AutoInstall = false;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.EnableVisualStyles();
        using (var form = new MainForm { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false })
        {
            // Full size, even if this computer's screen is small
            form.MinimumSize = new Size(Theme.Scale(1100), Theme.Scale(800));
            form.Show();
            Photograph(form, Path.Combine(output, "window-empty.png"));
            foreach (string name in new[] { "Report.docx", "Beach photo.jpg", "Marked letter.png", "Invoice.pdf" })
            {
                Wait((System.Threading.Tasks.Task)Call(form, "AddFiles", new object[] { new[] { Path.GetFullPath(Path.Combine(folder, name)) } }));
                Photograph(form, Path.Combine(output, "window-" + name.Replace(' ', '-') + ".png"));
            }
            var list = (ListBox)Field(form, "list");
            var canvas = (Canvas)Field(form, "canvas");
            Check("Window: every file opened", list.Items.Count == 4);

            // The setting that shows writing under a weak black marker
            var faint = (CheckBox)Field(form, "faintBox");
            list.SelectedIndex = 2;
            faint.Checked = true;
            Photograph(form, Path.Combine(output, "window-faint.png"));
            faint.Checked = false;
            list.SelectedIndex = 3;
            Button back = (Button)Field(form, "backButton"), next = (Button)Field(form, "nextButton");
            Console.WriteLine("      window " + form.Size + ", buttons " + back.Bounds + " " + next.Bounds + " in " + next.Parent.Bounds + ", scale " + Theme.Scale(100) + "%");
            Check("Window: page buttons are in view", next.Visible && form.RectangleToScreen(form.ClientRectangle).Contains(next.RectangleToScreen(next.ClientRectangle)));

            // Drag a black box across the middle of the page
            int before = Pixel(canvas.Picture, canvas.Picture.Width / 2, canvas.Picture.Height / 2 + 40);
            Point from = new Point(canvas.Width / 2 - 70, canvas.Height / 2 - 14), to = new Point(canvas.Width / 2 + 90, canvas.Height / 2 + 14);
            Call(canvas, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
            Call(canvas, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, to.X, to.Y, 0));
            Call(canvas, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, to.X, to.Y, 0));
            Check("Window: dragging erases", before != 0 && Pixel(canvas.Picture, canvas.Picture.Width / 2, canvas.Picture.Height / 2 + 40) == 0);
            Photograph(form, Path.Combine(output, "window-marked.png"));
            next.PerformClick();
            Check("Window: next page is a different page", canvas.Picture.Width > canvas.Picture.Height);
            back.PerformClick();
            Check("Window: the mark is still there after coming back", Pixel(canvas.Picture, canvas.Picture.Width / 2, canvas.Picture.Height / 2) == 0);
            int faraway = canvas.Picture.Width;
            Call(canvas, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, from.X, from.Y, 120));
            Check("Window: zooming doesn't change the page", canvas.Picture.Width == faraway);

            // A click that slips a little is not a crop, even on a page that is shown much smaller than it is
            canvas.Tool = Tool.Crop;
            Call(canvas, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
            Call(canvas, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, from.X + 2, from.Y + 2, 0));
            Check("Window: a click with the crop tool changes nothing", canvas.Picture.Width == faraway);
            canvas.Tool = Tool.Box;

            // Save it the way the Save button does, then look for the mark in the saved file
            string saved = Path.Combine(output, "Invoice-clean.pdf");
            File.Delete(saved);
            var row = list.SelectedItem;
            var targets = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(row.GetType(), typeof(string)));
            targets.GetType().GetMethod("Add").Invoke(targets, new[] { row, saved });
            Wait((System.Threading.Tasks.Task)Call(form, "Save", targets));
            Photograph(form, Path.Combine(output, "window-saved.png"));
            using (var clean = ScrubFile.Open(saved)) Check("Window: the saved file has the mark", Pixel(clean.GetPage(0), clean.GetPage(0).Width / 2, clean.GetPage(0).Height / 2) == 0);
        }
        try { using (var screen = Picture.FromScreen(new Rectangle(0, 0, 50, 50))) Check("Screen: it can be captured", screen.Width == 50); }
        catch (System.ComponentModel.Win32Exception problem) { skipped++; Console.WriteLine("SKIP  Screen: it can't be captured while Windows is locked (" + problem.Message + ")"); }
    }

    static object Field(object owner, string name) => owner.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(owner);
    static object Call(object owner, string name, params object[] values) => owner.GetType().GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(owner, values);

    static void Wait(System.Threading.Tasks.Task work)
    {
        while (!work.IsCompleted) { Application.DoEvents(); Thread.Sleep(10); }
        Application.DoEvents();
        work.GetAwaiter().GetResult();
    }

    static void Photograph(Form form, string path)
    {
        Application.DoEvents();
        using (var picture = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(picture, new Rectangle(Point.Empty, form.Size));
            picture.Save(path);
        }
    }

    // A made-up screenshot whose private part (the box from 40,40 to 260,100) changes with the secret
    static Picture Sample(string secret, int seed)
    {
        var picture = new Picture(300, 200);
        var random = new Random(seed);
        using (var graphics = Graphics.FromImage(picture.Image))
        using (var font = new Font("Arial", 14))
        {
            graphics.Clear(Color.SteelBlue);
            graphics.SetClip(new Rectangle(40, 40, 220, 60));
            for (int i = 0; i < 400; i++) using (var brush = new SolidBrush(Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)))) graphics.FillRectangle(brush, random.Next(40, 260), random.Next(40, 100), 9, 9);
            graphics.DrawString(secret, font, Brushes.White, 45, 55);
            graphics.ResetClip();
            graphics.DrawString("public text", font, Brushes.White, 45, 130);
        }
        return picture;
    }

    static int Pixel(Picture picture, int x, int y)
    {
        using (var copy = picture.MakeCopy()) return copy.GetPixel(x, y).ToArgb() & 0xFFFFFF;
    }

    // Slip an extra section in just after the PNG header
    static byte[] WithSection(byte[] png, string name)
    {
        // Every section ends with a checksum of its name and data
        byte[] named = Encoding.ASCII.GetBytes(name).Concat(new byte[] { 65 }).ToArray();
        uint sum = 0xFFFFFFFF;
        foreach (byte value in named) { sum ^= value; for (int bit = 0; bit < 8; bit++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1; }
        sum = ~sum;
        var section = new byte[] { 0, 0, 0, 1 }.Concat(named).Concat(new[] { (byte)(sum >> 24), (byte)(sum >> 16), (byte)(sum >> 8), (byte)sum });
        return png.Take(33).Concat(section).Concat(png.Skip(33)).ToArray();
    }

    static void Check(string name, bool passed)
    {
        Console.WriteLine((passed ? "PASS  " : "FAIL  ") + name);
        if (!passed) failed++;
    }
}
