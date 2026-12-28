using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

// Word, Excel and PowerPoint. These files are a zip of small documents, so each one is cleaned or dropped and the zip is rebuilt.
class OfficeFile : ScrubFile
{
    // ===================== VARIABLES =====================
    // Parts that are dropped whole, and what to call them
    static readonly Dictionary<string, string> Dropped = new Dictionary<string, string>
    {
        { @"^docProps/|^package/services/metadata/", "Author, company, dates and other file details" },
        { @"^customXml/", "Custom data stored in the file" },
        { @"/(comments|commentsExtended|commentsIds|commentsExtensible|threadedComment)[^/]*\.xml$|/(comments|threadedComments)/", "Comments" },
        { @"/(people|commentAuthors|authors)\.xml$|/persons/", "Names of people who commented or edited" },
        { @"/revisions/", "History of shared changes" },
        { @"/printerSettings/", "Printer names and settings" },
        { @"/vbaProject|/vbaData|/activeX/", "Macros and controls" },
        { @"/(webextensions|customUI|glossary)/|^customUI/", "Add-ins and saved building blocks" },
        { @"/calcChain\.xml$", null }
    };

    // Parts that are known to be ordinary content. Any other part gets a warning instead of being trusted.
    const string Known = @"^\[Content_Types\]\.xml$|\.rels$|^word/(document\d*|styles|stylesWithEffects|settings|webSettings|fontTable|numbering|footnotes|endnotes|header\d*|footer\d*)\.xml$|(^|/)(theme|media|fonts|charts|diagrams|drawings|ink)/" +
        @"|^xl/(workbook\d*|styles|sharedStrings|metadata)\.xml$|^xl/(ctrlProps|worksheets|chartsheets|tables|richData)/|^ppt/(presentation\d*|presProps|viewProps|tableStyles|changesInfos/.*|revisionInfo)\.xml$|^ppt/(slides|slideLayouts|slideMasters|notesSlides|notesMasters|handoutMasters)/";

    // Parts that are fetched by number, so one that is no longer mentioned is a leftover
    const string Mentioned = "/(image|hyperlink|chart|chartEx|media|video|audio|oleObject|package|diagramData|diagramLayout|diagramQuickStyle|diagramColors|hdphoto|header|footer)$";

    // A slide or sheet that was taken off the main part's list, which some scripts do instead of deleting it
    const string Listed = "/(slide|worksheet|chartsheet)$";

    // The kind each main part is given, because a file with macros or a template needs the plain kind once it is saved as .docx, .xlsx or .pptx
    static readonly Dictionary<string, string> PlainKinds = new Dictionary<string, string>
    {
        { ".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml" },
        { ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml" },
        { ".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml" }
    };

    // How many web addresses to name in a warning
    const int MostSites = 3;

    const string Replacement = "\u2588\u2588\u2588\u2588\u2588";
    static readonly DateTimeOffset FileDate = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    const long LargestUnpacked = 1024L * 1024 * 1024;

    // The text parts take many times their size once they are read, so they get a smaller limit
    const long LargestText = 200L * 1024 * 1024;

    // Real documents nest a few dozen levels
    const int DeepestPart = 1000;
    // =====================================================

    static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace Rels = "http://schemas.openxmlformats.org/package/2006/relationships";

    readonly Dictionary<string, byte[]> parts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, XDocument> documents = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
    bool swapped;
    readonly List<string> sites = new List<string>();
    readonly string extension, main;

    public override string CleanExtension => extension;

    public OfficeFile(byte[] source)
    {
        long total = 0, words = 0;
        try
        {
            using (var zip = new ZipArchive(new MemoryStream(source), ZipArchiveMode.Read))
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith("/")) continue;
                    using (var stream = entry.Open())
                    using (var memory = new MemoryStream())
                    {
                        // Count what really comes out, because a trick file can lie about its size
                        var buffer = new byte[81920];
                        for (int count; (count = stream.Read(buffer, 0, buffer.Length)) > 0; memory.Write(buffer, 0, count))
                            if ((total += count) > LargestUnpacked || IsXml(entry.FullName) && (words += count) > LargestText) throw new InvalidDataException("This file is too large to open here.");
                        parts[entry.FullName.Replace('\\', '/')] = memory.ToArray();
                    }
                }
        }
        catch (Exception problem) when (!(problem is OutOfMemoryException) && total <= LargestUnpacked && words <= LargestText) { throw new InvalidDataException("The file is damaged."); }

        if (!parts.ContainsKey("[Content_Types].xml") || !parts.ContainsKey("_rels/.rels")) throw new InvalidDataException("This zip file isn't a Word, Excel or PowerPoint file. Unzip it and open the files inside.");
        if (parts.ContainsKey("_xmlsignatures/origin.sigs")) AddFound("Digital signature. It stops being valid once a file changes, so it is removed");
        foreach (string name in parts.Keys.Where(IsXml).ToList())
            try
            {
                // Excel writes line breaks in old-style buttons as web code, which isn't valid here
                byte[] data = name.EndsWith(".vml", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8.GetBytes(Regex.Replace(Encoding.UTF8.GetString(parts[name]), @"<br\s*>", "<br/>", RegexOptions.IgnoreCase)) : parts[name];
                using (var stream = new MemoryStream(data))
                {
                    // A trick file can nest so deeply that working on it would close the app
                    using (var reader = XmlReader.Create(stream, Safely())) while (reader.Read()) if (reader.Depth > DeepestPart) throw new InvalidDataException("The file is damaged.");
                    stream.Position = 0;
                    using (var reader = XmlReader.Create(stream, Safely())) documents[name] = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                }
            }
            catch (XmlException) { throw new InvalidDataException("A part inside the file could not be read (" + name + "). Open it in Office, save it again, then open that here."); }

        // The front of the file says which part is the main one. It is nearly always word/document.xml, xl/workbook.xml or ppt/presentation.xml.
        main = documents["_rels/.rels"].Root.Elements(Rels + "Relationship").Where(link => ((string)link.Attribute("Type") ?? "").EndsWith("/officeDocument")).Select(link => Resolve("_rels/.rels", link)).FirstOrDefault(name => name != null && documents.ContainsKey(name));
        var root = main == null ? null : documents[main].Root.Name;
        extension = root == null ? null : root.LocalName == "document" ? ".docx" : root.LocalName == "workbook" ? ".xlsx" : root.LocalName == "presentation" ? ".pptx" : null;
        if (extension == null) throw new InvalidDataException("This isn't a Word, Excel or PowerPoint file that this app can read.");

        // The rare Strict format uses other names for everything, so nothing in it would be recognized
        if (root.Namespace != (extension == ".docx" ? W : extension == ".xlsx" ? X : P)) throw new InvalidDataException("This file uses Office's rare \"Strict\" format, which this app can't clean. In Office choose Save As, pick the ordinary " + extension + " type, then open that here.");
        if (!main.StartsWith(extension == ".docx" ? "word/" : extension == ".xlsx" ? "xl/" : "ppt/", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("This file is put together in an unusual way. Open it in Office, save it under a new name, then open that here.");
        Clean();
    }

    static XmlReaderSettings Safely() => new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = false };

    // Office keeps its folders inside "word", "xl" or "ppt". Other programs can put them at the top.
    static bool IsIn(string name, string folder) => ("/" + name).IndexOf("/" + folder + "/", StringComparison.OrdinalIgnoreCase) >= 0;

    static bool IsXml(string name) => name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".vml", StringComparison.OrdinalIgnoreCase);

    void Clean()
    {
        // Drop whole parts first
        foreach (string name in parts.Keys.ToList())
        {
            var match = name.StartsWith("_xmlsignatures/") ? new KeyValuePair<string, string>("", null) : Dropped.FirstOrDefault(rule => Regex.IsMatch(name, rule.Key, RegexOptions.IgnoreCase) || Regex.IsMatch("/" + name, rule.Key, RegexOptions.IgnoreCase));
            if (match.Key == null) continue;
            if (match.Value != null) AddFound(match.Value);
            RemovePart(name);
        }

        // Notes in the code itself, which no Office program ever shows
        foreach (var document in documents.Values)
            foreach (var note in document.DescendantNodes().Where(node => node is XComment || node is XProcessingInstruction).ToList()) { note.Remove(); AddFound("Notes hidden in the file's code"); }

        // Buttons and boxes whose workings were dropped with the macros. Ordinary checkboxes and lists stay
        foreach (string name in documents.Keys.ToList())
            foreach (var control in documents[name].Descendants().Where(e => e.Name.LocalName == "control" && (e.Name.Namespace == W || e.Name.Namespace == X || e.Name.Namespace == P) && Target(name, (string)e.Attribute(R + "id")) == null).ToList())
            {
                // Take away the wrapping around it too, once nothing is left inside
                var wrap = control.Parent;
                control.Remove();
                while (wrap != null && wrap.Parent != null && new[] { "Choice", "Fallback", "AlternateContent", "controls" }.Contains(wrap.Name.LocalName) && !(wrap.Name.LocalName == "AlternateContent" ? wrap.Elements().Any(e => e.HasElements) : wrap.HasElements))
                {
                    var outer = wrap.Parent;
                    wrap.Remove();
                    wrap = outer;
                }
                AddFound("Macros and controls");
            }

        // Boxes that showed an add-in. Most come with a plain picture of it for older programs, which can take its place
        foreach (string name in documents.Keys.ToList())
            foreach (var addIn in documents[name].Descendants().Where(e => e.Name.LocalName == "webextensionref" && Target(name, (string)e.Attribute(R + "id")) == null).ToList())
            {
                var choice = addIn.Ancestors().FirstOrDefault(e => e.Name.LocalName == "AlternateContent");
                var picture = choice == null ? null : choice.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback" && e.HasElements);
                if (picture != null) choice.ReplaceWith(picture.Nodes());
                else (addIn.Ancestors().FirstOrDefault(e => e.Name.LocalName.EndsWith("Anchor") || e.Name == W + "drawing") ?? choice ?? addIn.Ancestors().FirstOrDefault(e => e.Name.LocalName == "graphicFrame") ?? addIn).Remove();
            }

        // Lines and bars hidden with the chart filter button keep their numbers
        foreach (var hidden in documents.Where(part => IsIn(part.Key, "charts")).SelectMany(part => part.Value.Descendants()).Where(e => Regex.IsMatch(e.Name.LocalName, "^filtered.*Series$")).ToList())
        {
            RemoveWithBox(hidden);
            AddFound("Chart data that was filtered out");
        }

        // Charts carry a full copy of their spreadsheet. The chart still shows without it.
        foreach (string chart in documents.Keys.Where(name => IsIn(name, "charts")).ToList())
            foreach (var link in documents[chart].Descendants().Where(e => e.Name.LocalName == "externalData").ToList())
            {
                string target = Target(chart, (string)link.Attribute(R + "id"));
                if (target != null) RemovePart(target);
                RemoveLink(chart, (string)link.Attribute(R + "id"));
                link.Remove();
                AddFound("Spreadsheets stored behind charts");
            }

        // Sheets nobody can open go first, or their text would count as still in use
        DropUnused();
        if (extension == ".docx") CleanWord();
        if (extension == ".xlsx") CleanExcel();
        if (extension == ".pptx") CleanPowerPoint();
        CropPictures();
        CleanDrawings();
        DropUnused();
        foreach (string name in parts.Keys.Where(name => IsIn(name, "media")).ToList()) CleanMedia(name);
        CleanLinks();

        // Be honest about anything this doesn't know how to check
        foreach (var document in documents.Values) FindPasswords(document.Root);
        foreach (string name in parts.Keys)
            if (IsIn(name, "embeddings")) AddWarning("Another file is embedded inside (" + Path.GetFileName(name) + "). It was not cleaned. Delete it in Office if you don't need it.");
            else if (!Regex.IsMatch(name, Known, RegexOptions.IgnoreCase) && !(documents.ContainsKey(name) && documents[name].Root.Name == X + "worksheet")) AddWarning("Part \"" + name + "\" is not one this tool knows, so it was kept as it is.");
        AddWarning("Read it through before sharing. Text you can still see is kept, and so is anything covered by a shape or picture. To black out parts of a page, save it as a PDF in Office and open that here.");
    }

    // Removing text or a picture leaves its link or image file behind in the zip. Drop links nothing mentions, then parts nothing links to.
    void DropUnused()
    {
        foreach (string name in documents.Keys.Where(name => !name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && documents.ContainsKey(RelsFor(name))).ToList())
        {
            var mentioned = new HashSet<string>(documents[name].Descendants().Attributes().Select(a => a.Value));
            foreach (var link in documents[RelsFor(name)].Root.Elements(Rels + "Relationship").ToList())
                if (!mentioned.Contains((string)link.Attribute("Id") ?? "") && Regex.IsMatch((string)link.Attribute("Type") ?? "", name == main ? Mentioned + "|" + Listed : Mentioned))
                {
                    AddFound(Regex.IsMatch((string)link.Attribute("Type"), Listed) ? "Deleted slides or sheets that were still in the file" : "Leftover pictures, links or parts that the document no longer shows");
                    link.Remove();
                }
            if (!documents[RelsFor(name)].Root.Elements().Any(link => ((string)link.Attribute("Type") ?? "").EndsWith("/diagramData"))) RemoveLinks(name, "/diagramDrawing$");
        }

        // Follow every link from the front of the file
        var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "[Content_Types].xml", "_rels/.rels" };
        var next = new Queue<string>(new[] { "_rels/.rels" });
        while (next.Count > 0)
        {
            string rels = next.Dequeue();
            if (!documents.ContainsKey(rels)) continue;
            foreach (string target in documents[rels].Root.Elements(Rels + "Relationship").Select(link => Resolve(rels, link)).Where(target => target != null && parts.ContainsKey(target)))
                if (reached.Add(target) && reached.Add(RelsFor(target))) next.Enqueue(RelsFor(target));
        }
        foreach (string name in parts.Keys.Where(name => !reached.Contains(name)).ToList())
        {
            RemovePart(name);
            AddFound("Leftover pictures, links or parts that the document no longer shows");
        }
    }

    // ---------- Word ----------
    void CleanWord()
    {
        foreach (string name in documents.Keys.Where(name => Regex.IsMatch(name, @"^word/[^/]+\.xml$", RegexOptions.IgnoreCase)).ToList())
        {
            var root = documents[name].Root;

            // Accept tracked changes: deleted text goes, added text stays
            int changes = 0;
            foreach (var row in root.Descendants(W + "tr").Where(e => e.Elements(W + "trPr").Elements(W + "del").Any()).ToList()) { row.Remove(); changes++; }
            foreach (var cell in root.Descendants(W + "tc").Where(e => e.Elements(W + "tcPr").Elements(W + "cellDel").Any()).ToList())
            {
                foreach (var gone in cell.Descendants().Where(IsText)) gone.Value = "";
                changes++;
            }
            foreach (var table in root.Descendants(W + "tbl").Where(e => !e.Elements().Any(child => child.DescendantsAndSelf(W + "tr").Any())).ToList())
            {
                // Word needs at least one row in a table, and a paragraph at the end of every cell
                var cell = table.Parent;
                table.Remove();
                if (cell.Name == W + "tc" && (cell.Elements().LastOrDefault() == null || cell.Elements().Last().Name != W + "p")) cell.Add(new XElement(W + "p"));
            }
            var deleted = root.Descendants(W + "p").Where(e => e.Elements(W + "pPr").Elements(W + "rPr").Elements().Any(mark => mark.Name == W + "del" || mark.Name == W + "moveFrom")).ToList();
            changes += RemoveAll(root, e => e.Name == W + "del" || e.Name == W + "moveFrom" || e.Name == W + "delText" || e.Name == W + "delInstrText");
            changes += RemoveAll(root, e => e.Name.Namespace == W && (e.Name.LocalName.EndsWith("PrChange") || e.Name.LocalName == "tblPrExChange" || e.Name.LocalName == "tblGridChange" || e.Name.LocalName == "numberingChange"));
            changes += RemoveAll(root, e => e.Name.Namespace == W && Regex.IsMatch(e.Name.LocalName, "^(moveFrom|moveTo|customXml(Ins|Del|MoveFrom|MoveTo))Range(Start|End)$|^cell(Ins|Del|Merge)$"));
            foreach (var added in root.Descendants().Where(e => e.Name == W + "ins" || e.Name == W + "moveTo").Reverse().ToList()) { added.ReplaceWith(added.Nodes()); changes++; }
            foreach (var paragraph in deleted) JoinNext(paragraph);
            if (changes > 0) AddFound("Tracked changes, including deleted text");

            // Comment markers, hidden text and links to custom data
            RemoveAll(root, e => e.Name.Namespace == W && (e.Name.LocalName == "commentRangeStart" || e.Name.LocalName == "commentRangeEnd" || e.Name.LocalName == "commentReference"));
            RemoveAll(root, e => e.Name.LocalName == "dataBinding" || e.Name == W + "printerSettings");
            if (RemoveAll(root, e => (e.Name == W + "r" || e.Name == M + "r") && e.Elements(W + "rPr").Elements(W + "vanish").Any(IsOn)) > 0) AddFound("Hidden text");
            if (name.EndsWith("/styles.xml", StringComparison.OrdinalIgnoreCase) && root.Descendants(W + "vanish").Any(IsOn)) AddWarning("A text style in this document hides its text. Turn on the paragraph mark (\u00B6) in Word to look for hidden text.");

            // Editing session numbers can show which parts were written together
            if (RemoveAttributes(root, a => a.Name.Namespace == W && a.Name.LocalName.StartsWith("rsid") || a.Name.LocalName == "paraId" || a.Name.LocalName == "textId") > 0) AddFound("Editing session numbers");
            if (RemoveAttributes(root, a => a.Name == W + "ed" && a.Parent.Name == W + "permStart") > 0) AddFound("Names of people allowed to edit parts of the document");
            if (name.EndsWith("/settings.xml", StringComparison.OrdinalIgnoreCase))
            {
                RemoveAll(root, e => new[] { "rsids", "attachedTemplate", "trackRevisions", "docVars", "mailMerge", "docId", "activeWritingStyle", "saveThroughXslt" }.Contains(e.Name.LocalName));
                RemoveLinks(name, "attachedTemplate|mailMerge|transform");
            }

            // Forms keep a second copy of an answer behind the text on the page
            if (RemoveAttributes(root, a => a.Name == W + "fullDate" || a.Name == W + "lastValue") > 0) AddFound("Form answers stored behind the text");
            RedactWord(root);

            // A link can give away what its blacked-out text said
            foreach (var link in root.Descendants(W + "hyperlink").Where(e => e.Descendants().Any(IsText) && e.Descendants().Where(IsText).All(text => text.Value.Trim() == "" || text.Value == Replacement)).ToList()) link.ReplaceWith(link.Nodes());

            if (RemoveAll(root, e => e.Name == W + "fldData") > 0) AddFound("Data packed behind fields, such as full citation records");
            RedactFields(root);

            // Fields hold a hidden instruction next to the text they show
            string fields = string.Join(" ", root.Descendants(W + "instrText").Select(e => e.Value).Concat(root.Descendants(W + "fldSimple").Attributes(W + "instr").Select(a => a.Value)));
            if (Regex.IsMatch(fields, @"\b[A-Z]:\\|\\\\|file:", RegexOptions.IgnoreCase)) AddWarning("A hidden field holds a folder or file path. In Word press Alt+F9 to see fields, and Ctrl+Shift+F9 to turn a selected field into plain text.");
            foreach (Match address in Regex.Matches(fields, @"https?://[^\s""]+|mailto:[^\s""]+", RegexOptions.IgnoreCase)) AddSite(address.Value);
            if (root.Descendants().Any(e => e.Name.LocalName == "imagedata" && e.Attributes().Any(a => Regex.IsMatch(a.Name.LocalName, "^crop(left|right|top|bottom)$")))) AddWarning("An older-style picture is cropped, and still holds the part that was cropped off. In Word use Picture Format > Compress Pictures > Delete cropped areas.");
        }

        // Word keeps the first-page and even-page headers and footers of a document after they are switched off
        var sections = documents[main].Descendants(W + "sectPr").ToList();
        int firstPages = sections.Count(section => section.Elements(W + "titlePg").Any(IsOn));
        bool evenPages = documents.Where(part => part.Key.EndsWith("/settings.xml", StringComparison.OrdinalIgnoreCase)).SelectMany(part => part.Value.Descendants(W + "evenAndOddHeaders")).Any(IsOn);
        Func<XElement, string, bool> isFor = (e, pages) => (e.Name == W + "headerReference" || e.Name == W + "footerReference") && (string)e.Attribute(W + "type") == pages;
        if (RemoveAll(documents[main].Root, e => firstPages == 0 && isFor(e, "first") || !evenPages && isFor(e, "even")) > 0) AddFound("Headers and footers that are switched off");
        if (firstPages > 0 && sections.Any(section => !section.Elements(W + "titlePg").Any(IsOn) && section.Elements().Any(e => isFor(e, "first")))) AddWarning("Part of the document has a first-page header or footer that is switched off. It was kept, because another part may use it. Turn on Different First Page in Word to check it.");

        // Word keeps footnotes in a list of their own. Drop the ones whose number went away with the removed text.
        foreach (string kind in new[] { "footnote", "endnote" })
        {
            string list = "word/" + kind + "s.xml";
            if (!documents.ContainsKey(list)) continue;
            var used = new HashSet<string>(documents.Values.SelectMany(document => document.Descendants(W + (kind + "Reference"))).Select(e => (string)e.Attribute(W + "id")));
            if (RemoveAll(documents[list].Root, e => e.Name == W + kind && e.Attribute(W + "type") == null && !used.Contains((string)e.Attribute(W + "id"))) > 0) AddFound("Footnotes of text that was removed");
        }

        // Black set through a named style isn't in the text itself
        if (!documents.ContainsKey("word/styles.xml")) return;
        var dark = documents["word/styles.xml"].Root.Elements(W + "style").Where(style => (string)style.Attribute(W + "type") != "table" && (style.Descendants(W + "shd").Any(shade => IsDark(Background(shade))) || style.Descendants(W + "highlight").Attributes(W + "val").Any(color => color.Value == "black"))).Select(style => (string)style.Attribute(W + "styleId")).ToList();
        if (documents.Values.SelectMany(document => document.Descendants()).Any(e => (e.Name == W + "pStyle" || e.Name == W + "rStyle") && dark.Contains((string)e.Attribute(W + "val")))) AddWarning("Some text gets a black background from a named style. It was kept. Delete it in Word if it was meant to be hidden.");
    }

    // Deleting the end of a paragraph joins what is left of it to the next one, the way Word does
    static void JoinNext(XElement paragraph)
    {
        var settings = paragraph.Element(W + "pPr");
        if (paragraph.Parent == null || settings != null && settings.Element(W + "sectPr") != null) return;
        var next = paragraph.ElementsAfterSelf().FirstOrDefault();
        var left = paragraph.Nodes().Where(node => node != settings).ToList();
        if (next != null && next.Name == W + "p")
        {
            foreach (var node in left) node.Remove();
            if (next.Element(W + "pPr") != null) next.Element(W + "pPr").AddAfterSelf(left);
            else next.AddFirst(left);
            paragraph.Remove();
            return;
        }

        // Nothing to join. An empty one can go, unless it ends a cell or keeps two tables apart.
        var before = paragraph.ElementsBeforeSelf().LastOrDefault();
        bool ends = next == null || next.Name == W + "sectPr", splits = next != null && next.Name == W + "tbl" && before != null && before.Name == W + "tbl";
        if (left.Count == 0 && !splits && (!ends || before != null && before.Name == W + "p")) paragraph.Remove();
    }

    // Text covered by a black highlight or black shading is still there. Replace it.
    void RedactWord(XElement root)
    {
        foreach (var run in root.Descendants().Where(e => e.Name == W + "r" || e.Name == M + "r").ToList())
        {
            var style = run.Element(W + "rPr");
            string ink = style == null ? null : (string)style.Elements(W + "color").Attributes(W + "val").FirstOrDefault();
            bool highlighted = style != null && (string)style.Elements(W + "highlight").Attributes(W + "val").FirstOrDefault() == "black";
            var paragraph = run.Ancestors(W + "p").FirstOrDefault();
            var cell = run.Ancestors(W + "tc").FirstOrDefault();
            var shades = new[] { style, paragraph == null ? null : paragraph.Element(W + "pPr"), cell == null ? null : cell.Element(W + "tcPr") }.Where(e => e != null).Elements(W + "shd").ToList();
            bool shaded = shades.Any(shade => IsDark(Background(shade)));
            if (shades.Any(IsDarkPattern) && run.Descendants().Any(e => IsText(e) && e.Value.Trim() != "")) AddWarning("Some text sits on a dark pattern. It was kept. Delete it in Word if it was meant to be hidden.");
            if (!highlighted && !shaded)
            {
                if (ink != null && Regex.IsMatch(ink, "^F[A-F0-9]F[A-F0-9]F[A-F0-9]$", RegexOptions.IgnoreCase) && run.Descendants().Any(e => IsText(e) && e.Value.Trim() != "")) AddWarning("Some text is white or nearly white, so it may be hard to see. Check for it.");
                continue;
            }

            // Automatic color turns white on black shading, so that text is readable and probably meant to be
            bool dark = ink != null && ink != "auto" ? IsDark(ink) : highlighted;
            if (dark)
            {
                Redact(run.Descendants().Where(IsText));
                if (RemoveAll(run, e => e.Name == W + "ffData") > 0) AddFound("Form answers stored behind the text");
            }
            else if (run.Descendants().Any(e => IsText(e) && e.Value.Trim() != "")) AddWarning("Some light text sits on a black background. It was kept, because it looks readable.");
        }
    }

    // The hidden instruction of a field, such as the address of a link, can say what its blacked-out text said. Keep only the text.
    static void RedactFields(XElement root)
    {
        foreach (var field in root.Descendants(W + "fldSimple").Where(e => IsRedacted(e.Descendants())).ToList()) field.ReplaceWith(field.Nodes());

        // Most fields have no element around them. They run from a start mark to an end mark, and one can sit inside another.
        var open = new Stack<Tuple<List<XElement>, List<XElement>>>();
        var gone = new List<XElement>();
        foreach (var e in root.Descendants())
        {
            string mark = e.Name == W + "fldChar" ? (string)e.Attribute(W + "fldCharType") : null;
            if (mark == "begin") open.Push(Tuple.Create(new List<XElement>(), new List<XElement>()));
            if (open.Count == 0) continue;
            if (mark != null || e.Name == W + "instrText") open.Peek().Item1.Add(e);
            else if (IsText(e)) foreach (var field in open) field.Item2.Add(e);
            if (mark != "end") continue;
            var done = open.Pop();
            if (IsRedacted(done.Item2)) gone.AddRange(done.Item1);
        }
        foreach (var e in gone) e.Remove();
    }

    static bool IsRedacted(IEnumerable<XElement> elements)
    {
        var words = elements.Where(e => IsText(e) && e.Name != W + "instrText" && e.Value.Trim() != "").ToList();
        return words.Count > 0 && words.All(e => e.Value == Replacement);
    }

    // Black can be the background color itself, or a solid pattern drawn over it in the pattern's own color
    static string Background(XElement shade)
    {
        if ((string)shade.Attribute(W + "val") != "solid") return (string)shade.Attribute(W + "fill");
        string color = (string)shade.Attribute(W + "color");
        return color == null || color == "auto" ? "000000" : color;
    }

    // Dots or stripes that cover at least half of the background with a dark color
    static bool IsDarkPattern(XElement shade)
    {
        string color = (string)shade.Attribute(W + "color");
        return Regex.IsMatch((string)shade.Attribute(W + "val") ?? "", "^(pct[5-9][0-9]|dark.+|.+(Stripe|Cross))$") && (color == null || color == "auto" || IsDark(color));
    }

    // ---------- Excel ----------
    void CleanExcel()
    {
        var book = documents[main].Root;
        if (RemoveAll(book, e => e.Name.LocalName == "absPath") > 0) AddFound("Folder path on your computer");
        int names = RemoveAll(book, e => e.Name.LocalName == "fileSharing" || e.Name.LocalName == "documentId" || e.Name.LocalName == "customWorkbookViews");
        foreach (var part in documents.Where(part => part.Key.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)))
        {
            names += RemoveAll(part.Value.Root, e => e.Name == X + "customSheetViews");
            if (RemoveAttributes(part.Value.Root, a => a.Name == "securityDescriptor") + RemoveAll(part.Value.Root, e => e.Name == X + "securityDescriptor") > 0) AddFound("Names of people allowed to edit parts of the document");
            if (RemoveAll(part.Value.Root, e => e.Name == X + "scenarios") > 0) AddFound("Saved scenarios, with names and numbers that don't show on the sheet");
            if (part.Key.StartsWith("xl/pivotCache/", StringComparison.OrdinalIgnoreCase)) names += RemoveAttributes(part.Value.Root, a => a.Name.LocalName == "refreshedBy" || a.Name.LocalName == "refreshedDate");
        }
        if (names > 0) AddFound("User names");
        RemoveAttributes(book, a => a.Name.LocalName == "documentId" || a.Name.LocalName == "codeName");
        var hidden = book.Descendants(X + "sheet").Where(e => e.Attribute("state") != null && (string)e.Attribute("state") != "visible").Select(e => (string)e.Attribute("name")).ToList();
        if (hidden.Count > 0) AddWarning("Hidden sheets are still in the file: " + string.Join(", ", hidden) + ". Unhide them in Excel to check or delete them.");
        if (book.Descendants(X + "definedName").Any(e => IsYes(e.Attribute("hidden")))) AddWarning("There are hidden named ranges. They were kept.");
        if (parts.Keys.Any(name => name.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase))) AddWarning("It links to other workbooks and keeps a copy of their values. Use Data > Edit Links > Break Link in Excel.");
        if (parts.Keys.Any(name => name.StartsWith("xl/pivotCache/", StringComparison.OrdinalIgnoreCase))) AddWarning("A pivot table keeps a full copy of its source data. Paste it as values in Excel if that data is private.");
        if (parts.ContainsKey("xl/connections.xml")) AddWarning("It has data connections, which can show server names. Remove them in Excel under Data > Queries & Connections.");

        // Every kind of sheet can point at printer settings, which were dropped
        foreach (var page in documents.Where(part => part.Key.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)).SelectMany(part => part.Value.Descendants(X + "pageSetup"))) RemoveAttributes(page, a => a.Name == R + "id");

        // Find cell styles that put dark text on a black background
        var covered = new HashSet<string>();
        var readable = new HashSet<string>();
        if (documents.ContainsKey("xl/styles.xml"))
        {
            var styles = documents["xl/styles.xml"].Root;
            var fills = styles.Elements(X + "fills").Elements(X + "fill").Select(e => e.Elements(X + "patternFill").Any(p => (string)p.Attribute("patternType") == "solid" && IsBlack(p.Element(X + "fgColor"), "1"))).ToList();
            var fonts = styles.Elements(X + "fonts").Elements(X + "font").Select(e => e.Element(X + "color") == null || IsBlack(e.Element(X + "color"), "1")).ToList();
            int number = 0;
            foreach (var style in styles.Elements(X + "cellXfs").Elements(X + "xf"))
            {
                int fill = (int?)style.Attribute("fillId") ?? 0, font = (int?)style.Attribute("fontId") ?? 0;
                if (fill < fills.Count && fills[fill] && font < fonts.Count && fonts[font]) covered.Add(number.ToString());
                else if (fill < fills.Count && fills[fill]) readable.Add(number.ToString());
                number++;
            }
        }

        // Cell styles that hide what is in the cell
        var unseen = new HashSet<string>();
        if (documents.ContainsKey("xl/styles.xml"))
        {
            var styles = documents["xl/styles.xml"].Root;
            var blank = new HashSet<string>(styles.Descendants(X + "numFmt").Where(e => Regex.IsMatch((string)e.Attribute("formatCode") ?? "", "^[; ]*;;;")).Select(e => (string)e.Attribute("numFmtId")));
            var white = styles.Elements(X + "fonts").Elements(X + "font").Select(e => e.Element(X + "color")).Select(color => color != null && color.Attribute("tint") == null && (Regex.IsMatch((string)color.Attribute("rgb") ?? "", "^..FFFFFF$", RegexOptions.IgnoreCase) || (string)color.Attribute("theme") == "0")).ToList();
            var formats = styles.Elements(X + "cellXfs").Elements(X + "xf").ToList();
            for (int i = 0; i < formats.Count; i++)
            {
                int font = (int?)formats[i].Attribute("fontId") ?? 0;
                if (blank.Contains((string)formats[i].Attribute("numFmtId") ?? "") || font < white.Count && white[font] && ((int?)formats[i].Attribute("fillId") ?? 0) == 0) unseen.Add(i.ToString());
            }
        }

        var used = new HashSet<string>();
        bool blanked = false;
        foreach (string name in documents.Where(part => part.Value.Root.Name == X + "worksheet").Select(part => part.Key).ToList())
        {
            var sheet = documents[name].Root;
            RemoveAttributes(sheet, a => a.Name.LocalName == "uid");
            var emptied = new HashSet<string>();
            var headings = Headings(name);
            foreach (var cell in sheet.Descendants(X + "c").ToList())
            {
                if (cell.HasElements && readable.Contains((string)cell.Attribute("s") ?? "0")) AddWarning("Some cells have a black background and text in another color. They were kept, because they may be readable. Empty them in Excel if they were meant to be hidden.");
                if (cell.HasElements && unseen.Contains((string)cell.Attribute("s") ?? "0")) AddWarning("Some cells hide their value with white text or a hidden number format. They are still in the file.");
                if (covered.Contains((string)cell.Attribute("s") ?? "0") && cell.HasElements && headings.Contains((string)cell.Attribute("r") ?? ""))
                    AddWarning("A table has headings on a black background. They were kept, because a table's style usually makes them white. Change them in Excel if they were meant to be hidden.");
                else if (covered.Contains((string)cell.Attribute("s") ?? "0") && cell.HasElements)
                {
                    // Cells that share this formula keep their values, but can't keep a formula that is gone
                    var formula = cell.Element(X + "f");
                    if (formula != null && (string)formula.Attribute("t") == "shared" && formula.Attribute("ref") != null)
                        foreach (var copy in sheet.Descendants(X + "f").Where(e => e != formula && (string)e.Attribute("t") == "shared" && (string)e.Attribute("si") == (string)formula.Attribute("si")).ToList()) copy.Remove();
                    emptied.Add((string)cell.Attribute("r") ?? "");
                    blanked = true;
                    cell.RemoveNodes();
                    cell.SetAttributeValue("t", null);
                    AddFound("Values under black cells, which are now empty");
                }
                if ((string)cell.Attribute("t") == "s") used.Add((string)cell.Element(X + "v"));
            }
            if (sheet.Descendants(X + "row").Concat(sheet.Descendants(X + "col")).Any(e => IsYes(e.Attribute("hidden")))) AddWarning("Some rows or columns are hidden. They are still in the file. Unhide them in Excel to check.");

            // The link and pop-up text of an emptied cell
            foreach (var link in sheet.Descendants(X + "hyperlink").Where(e => emptied.Contains(((string)e.Attribute("ref") ?? "").Split(':')[0])).ToList())
            {
                var group = link.Parent;
                link.Remove();
                if (!group.HasElements) group.Remove();
            }

            // The boxes that showed comments
            foreach (var old in sheet.Elements(X + "legacyDrawing").ToList())
            {
                string drawing = Target(name, (string)old.Attribute(R + "id"));
                if (drawing == null || !documents.ContainsKey(drawing) || !documents[drawing].Descendants().Any(e => (string)e.Attribute("ObjectType") == "Note")) continue;

                // Checkboxes and lists share this drawing with the comments
                foreach (var note in documents[drawing].Descendants().Where(e => (string)e.Attribute("ObjectType") == "Note").Select(e => e.Parent).ToList()) note.Remove();
                if (documents[drawing].Descendants().Any(e => e.Attribute("ObjectType") != null)) continue;
                RemoveLink(name, (string)old.Attribute(R + "id"));
                RemovePart(drawing);
                old.Remove();
            }
        }

        if (blanked && parts.Keys.Any(name => Regex.IsMatch(name, "^xl/(charts|tables|pivotTables|slicerCaches)/", RegexOptions.IgnoreCase))) AddWarning("Values under black cells are gone from the cells, but a chart, table or pivot table may still hold a copy. Check each one, or delete it.");

        // Excel keeps cell text in one shared list. Blank every entry no cell uses any more.
        if (!documents.ContainsKey("xl/sharedStrings.xml")) return;
        int index = 0;
        foreach (var entry in documents["xl/sharedStrings.xml"].Root.Elements(X + "si"))
            if (!used.Contains(index++.ToString()) && entry.Value != "") { entry.ReplaceNodes(new XElement(X + "t")); AddFound("Leftover text that no cell uses"); }
    }

    // A lock against editing keeps a scrambled form of its password. Taking it out would unlock the file, so that is left to the user.
    void FindPasswords(XElement root)
    {
        if (root.DescendantsAndSelf().Where(e => Regex.IsMatch(e.Name.LocalName, "^(sheetProtection|workbookProtection|protectedRange|documentProtection|writeProtection)$")).Attributes().Any(a => a.Value != "" && Regex.IsMatch(a.Name.LocalName, "^(hash|password|.*Password|.*[hH]ashValue)$")))
            AddWarning("It is locked against editing with a password. A scrambled form of that password is STILL IN THE FILE, and a short one can be guessed from it. Remove the protection in Office first if you use that password elsewhere.");
    }

    // The cells in the heading row of each table on a sheet, such as A1, B1 and C1
    HashSet<string> Headings(string sheet)
    {
        var cells = new HashSet<string>();
        foreach (var part in documents[sheet].Descendants(X + "tablePart").Select(e => Target(sheet, (string)e.Attribute(R + "id"))).Where(part => part != null && documents.ContainsKey(part)))
        {
            var table = documents[part].Root;
            var place = Regex.Match((string)table.Attribute("ref") ?? "", @"^([A-Z]{1,3})(\d+):([A-Z]{1,3})\d+$");
            if (!place.Success || (string)table.Attribute("headerRowCount") == "0") continue;
            for (int column = Column(place.Groups[1].Value); column <= Column(place.Groups[3].Value); column++)
            {
                string letters = "";
                for (int left = column; left > 0; left = (left - 1) / 26) letters = (char)('A' + (left - 1) % 26) + letters;
                cells.Add(letters + place.Groups[2].Value);
            }
        }
        return cells;
    }

    static int Column(string letters) => letters.Aggregate(0, (value, letter) => value * 26 + letter - 'A' + 1);

    // Black and the near-black shades next to it count. Theme color 1 is the normal black text color, and 8 and 64 are black in the old color list.
    static bool IsBlack(XElement color, string blackTheme)
    {
        if (color == null) return false;
        string rgb = (string)color.Attribute("rgb"), theme = (string)color.Attribute("theme"), indexed = (string)color.Attribute("indexed");
        bool black = theme == blackTheme || IsYes(color.Attribute("auto")) || indexed == "8" || indexed == "0" || indexed == "64";
        double tint = Measure(color, "tint");
        return IsDark(Shift(black ? "000000" : rgb != null && rgb.Length == 8 ? rgb.Substring(2) : null, tint > 0 ? 1 - tint : 1 + tint, Math.Max(tint, 0)));
    }

    // "Black, Lighter 5%" is stored as black plus a change in brightness. This works out the color it ends up as.
    static string Shift(string color, double keep, double add)
    {
        if (color == null || !Regex.IsMatch(color, "^[0-9A-F]{6}$", RegexOptions.IgnoreCase)) return null;
        return string.Concat(new[] { 0, 2, 4 }.Select(i => ((int)Math.Max(0, Math.Min(255, Convert.ToInt32(color.Substring(i, 2), 16) * keep + 255 * add))).ToString("X2")));
    }

    // ---------- PowerPoint ----------
    void CleanPowerPoint()
    {
        var size = documents[main].Root.Element(P + "sldSz");
        double slideWidth = Measure(size, "cx"), slideHeight = Measure(size, "cy");
        foreach (string name in parts.Keys.Where(name => Regex.IsMatch(name, @"^ppt/(tags/|changesInfos/|revisionInfo\.xml$)", RegexOptions.IgnoreCase)).ToList())
        {
            AddFound("Editing history and add-in data");
            RemovePart(name);
        }
        foreach (string name in documents.Keys.Where(name => name.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".rels")).ToList())
        {
            var root = documents[name].Root;
            // Newer comments leave a pointer on the slide
            foreach (var pointer in root.Descendants().Where(e => e.Name.LocalName == "commentRel").ToList()) RemoveWithBox(pointer);
            RemoveAll(root, e => e.Name.LocalName == "custDataLst" || e.Name.LocalName == "modifyVerifier");
            if (Regex.IsMatch(name, "^ppt/slides/", RegexOptions.IgnoreCase) && root.Attribute("show") != null && !IsYes(root.Attribute("show"))) AddWarning("Slide file " + Path.GetFileNameWithoutExtension(name) + " is hidden but still in the file. Delete it in PowerPoint if it's private.");
            if (Regex.IsMatch(name, "^ppt/slides/", RegexOptions.IgnoreCase) && slideWidth > 0 && root.Elements(P + "cSld").Elements(P + "spTree").Elements().Any(shape =>
            {
                var place = shape.Descendants().FirstOrDefault(e => e.Name.LocalName == "xfrm");
                if (place == null || place.Element(A + "off") == null) return false;
                double left = Measure(place.Element(A + "off"), "x"), top = Measure(place.Element(A + "off"), "y");
                return left >= slideWidth || top >= slideHeight || left + Measure(place.Element(A + "ext"), "cx") <= 0 || top + Measure(place.Element(A + "ext"), "cy") <= 0;
            })) AddWarning("Slide file " + Path.GetFileNameWithoutExtension(name) + " has something parked outside the slide, where a slide show doesn't show it. Zoom out in PowerPoint to see it.");
            if (!Regex.IsMatch(name, "^ppt/notesSlides/", RegexOptions.IgnoreCase)) continue;
            foreach (var note in root.Descendants().Where(e => IsText(e) && e.Value.Trim() != "").ToList()) { note.Value = ""; AddFound("Speaker notes"); }
        }
    }

    static double Measure(XElement e, string name)
    {
        double number;
        return e != null && double.TryParse((string)e.Attribute(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number) ? number : 0;
    }

    // ---------- Pictures and shapes in all three ----------
    void CleanDrawings()
    {
        foreach (string name in documents.Keys.Where(name => !name.EndsWith(".rels")).ToList())
        {
            var root = documents[name].Root;
            swapped = IsDarkDesign(name);
            foreach (var shape in root.Descendants().Where(e => (e.Name.LocalName == "cNvPr" || e.Name.LocalName == "docPr") && e.Attribute("id") != null))
            {
                // Descriptions often hold the original file name or folder
                if (((string)shape.Attribute("descr") ?? "") != "") { shape.SetAttributeValue("descr", null); AddFound("Picture descriptions (alt text)"); }
                if (((string)shape.Attribute("title") ?? "") != "") shape.SetAttributeValue("title", null);
                if (shape.Attribute("name") != null) shape.SetAttributeValue("name", "Item " + (string)shape.Attribute("id"));
                if (IsYes(shape.Attribute("hidden"))) AddWarning("A picture or shape is hidden but still in the file.");
            }
            // Word can pack a whole second copy of a drawing, with the original picture, into one setting
            if (RemoveAttributes(root, a => a.Name.NamespaceName == "urn:schemas-microsoft-com:office:office" && a.Name.LocalName == "gfxdata") > 0) AddFound("Hidden second copies of drawings");

            // The older drawing format, and Word tables, keep descriptions of their own
            if (RemoveAttributes(root, a => a.Parent.Name.NamespaceName == "urn:schemas-microsoft-com:vml" && (a.Name == "alt" || a.Name == "title" || a.Name.NamespaceName == "urn:schemas-microsoft-com:office:office" && a.Name.LocalName == "title") && a.Value != "") +
                RemoveAll(root, e => e.Name == W + "tblCaption" || e.Name == W + "tblDescription") > 0) AddFound("Picture descriptions (alt text)");
            foreach (var run in root.Descendants().Where(e => e.Name == A + "r" || e.Name == M + "r").Where(run => run.Elements(A + "rPr").Elements(A + "highlight").Elements().Any(IsBlackColor) ||
                run.Ancestors(A + "tc").Take(1).Elements(A + "tcPr").Elements(A + "solidFill").Elements().Any(IsBlackColor)).ToList())
            {
                // Light text on black was meant to be read
                var ink = run.Elements(A + "rPr").Elements(A + "solidFill").Elements().FirstOrDefault();
                if (ink != null && !IsBlackColor(ink) || ink == null && (swapped || IsStyledCell(run.Ancestors(A + "tc").FirstOrDefault()))) { AddWarning("Some light text sits on a black background. It was kept, because it looks readable."); continue; }
                Redact(run.Elements().Where(IsText));
                RemoveAll(run, e => e.Name.LocalName == "hlinkClick" || e.Name.LocalName == "hlinkMouseOver");
            }

            // Pen strokes and older-style boxes can cover text too
            if (IsIn(name, "ink"))
            {
                if (RemoveAttributes(root, a => a.Name.LocalName == "timeString") > 0) AddFound("Date and time of pen drawings");
                AddWarning("There are pen drawings. If one covers something, what is under it is STILL IN THE FILE. Save it as a PDF in Office and open that here instead.");
            }
            bool oldBox = root.Descendants().Any(e => e.Name.NamespaceName == "urn:schemas-microsoft-com:vml" && !new[] { "f", "false" }.Contains((string)e.Attribute("filled")) && Regex.IsMatch((string)e.Attribute("fillcolor") ?? "", "^(black|#000|#[0-2][0-9a-f][0-2][0-9a-f][0-2][0-9a-f])( |$)", RegexOptions.IgnoreCase));

            // A black shape can sit on top of text or a picture, and only its own size is known here
            if (oldBox || root.Descendants().Where(e => e.Name.LocalName == "spPr").Any(look => look.Elements(A + "solidFill").Elements().Any(IsBlackColor) ||
                !look.Elements().Any(e => e.Name.LocalName.EndsWith("Fill")) && look.Parent.Elements().Where(e => e.Name.LocalName == "style").Elements(A + "fillRef").Where(e => (string)e.Attribute("idx") != "0").Elements().Any(IsBlackColor)))
                AddWarning("There is a black shape. Whatever is under it is STILL IN THE FILE. Save it as a PDF in Office and open that here instead.");
            else if (!Regex.IsMatch(name, "/(charts|theme|slideMasters|slideLayouts|notesMasters|handoutMasters|diagrams)/", RegexOptions.IgnoreCase) && root.Descendants().Where(e => e.Name.LocalName == "spPr").Any(IsCover))
                AddWarning("There is a filled shape with no words in it. If it covers something, that is STILL IN THE FILE. Save it as a PDF in Office and open that here instead.");
        }
    }

    // Office keeps the whole picture when you crop it. Cut the picture itself.
    void CropPictures()
    {
        // Effects and removed backgrounds leave a full copy of the original picture behind. The picture on the page already has the effect.
        foreach (var copy in documents.Values.SelectMany(document => document.Descendants()).Where(e => e.Name.LocalName == "imgProps").ToList())
        {
            RemoveWithBox(copy);
            AddFound("Original pictures kept behind effects or removed backgrounds");
        }

        // Cropping to a circle, or moving a picture inside a shape, hides part of it in ways that can't be cut here
        if (documents.Values.SelectMany(document => document.Descendants(A + "blip")).Any(blip =>
        {
            var fill = blip.Parent;
            var shape = fill.Parent;
            if (fill.Descendants(A + "fillRect").Any(e => e.Attributes().Any(side => side.Value.StartsWith("-")))) return true;
            return shape != null && shape.Name.LocalName == "pic" && shape.Elements().Where(e => e.Name.LocalName == "spPr").Any(look => look.Elements(A + "custGeom").Any() || look.Elements(A + "prstGeom").Any(e => (string)e.Attribute("prst") != "rect"));
        })) AddWarning("A picture is cropped to a shape, and still holds the parts outside it. Save it as a PDF in Office and open that here instead.");
        var places = new List<Tuple<string, XElement, string>>();
        foreach (string name in documents.Keys.Where(name => !name.EndsWith(".rels")).ToList())
            foreach (var blip in documents[name].Descendants(A + "blip"))
            {
                string picture = Target(name, (string)blip.Attribute(R + "embed"));
                if (picture != null) places.Add(Tuple.Create(picture, blip.Parent.Element(A + "srcRect"), name));
            }
        foreach (var group in places.GroupBy(place => place.Item1, StringComparer.OrdinalIgnoreCase))
        {
            var cuts = group.Select(place => place.Item2).Where(cut => cut != null && new[] { "l", "t", "r", "b" }.Any(side => Side(cut, side) > 0)).ToList();
            if (cuts.Count == 0) continue;
            var sides = new[] { "l", "t", "r", "b" }.Select(side => Side(cuts[0], side)).ToArray();
            if (group.Count() > 1 || sides.Any(side => side < 0) || !IsPicture(parts[group.Key])) { AddWarning("A cropped picture still holds the part that was cropped off. In Office use Picture Format > Compress Pictures > Delete cropped areas."); continue; }
            parts[group.Key] = Rebuild(parts[group.Key], size =>
            {
                var kept = Rectangle.FromLTRB((int)Math.Ceiling(size.Width * sides[0]), (int)Math.Ceiling(size.Height * sides[1]), (int)Math.Floor(size.Width * (1 - sides[2])), (int)Math.Floor(size.Height * (1 - sides[3])));
                if (kept.Width < 1 || kept.Height < 1) throw new InvalidDataException("A picture in this file is cropped down to nothing. Delete it in Office, then open the file again.");
                return kept;
            });
            // Office shows the SVG version of a picture when there is one, and that one can't be cut. Keep only the version that was.
            foreach (var version in cuts[0].Parent.Elements(A + "blip").Descendants().Where(e => e.Name.LocalName == "svgBlip").ToList()) RemoveWithBox(version);
            cuts[0].RemoveAttributes();
            AddFound("Cropped-off parts of pictures");
        }
    }

    static double Side(XElement cut, string side)
    {
        string value = (string)cut.Attribute(side) ?? "0";
        double number;
        if (!double.TryParse(value.TrimEnd('%'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number)) return 0;
        return value.EndsWith("%") ? number / 100 : number / 100000;
    }

    static bool IsPicture(byte[] data) => data.Length > 8 && (data[0] == 0xFF && data[1] == 0xD8 || data[0] == 0x89 && data[1] == 0x50);

    void CleanMedia(string name)
    {
        byte[] data = parts[name];
        if (!IsPicture(data)) { AddWarning("\"" + Path.GetFileName(name) + "\" inside this file is not a PNG or JPG, so its details were not removed."); return; }
        using (var check = new PictureFile(data, false, false)) foreach (string found in check.Found.Where(text => !text.StartsWith("See-through"))) AddFound("In a picture: " + found);
        parts[name] = Rebuild(data, size => new Rectangle(Point.Empty, size));
    }

    // Keep the picture's own format, because its name in the file says which one it is.
    // Don't turn sideways photos, because Office ignores that tag and the document does the turning.
    static byte[] Rebuild(byte[] data, Func<Size, Rectangle> area)
    {
        // A logo with see-through edges would get a white box around it otherwise
        byte[] seeThrough = data[0] == 0x89 ? Picture.RebuildSeeThrough(data, area) : null;
        if (seeThrough != null) return seeThrough;
        SizeF dots;
        using (var original = Image.FromStream(new MemoryStream(data))) dots = new SizeF(original.HorizontalResolution, original.VerticalResolution);
        using (var file = new PictureFile(data, false, false))
        {
            file.Edit(0, picture => picture.Crop(area(picture.Bounds.Size)));
            return data[0] == 0xFF ? file.GetPage(0).ToJpeg(dots) : file.GetPage(0).ToPng(dots);
        }
    }

    // ---------- Shared helpers ----------
    static bool IsText(XElement e) => e.Name == W + "t" || e.Name == W + "instrText" || e.Name == A + "t" || e.Name == M + "t";
    static bool IsYes(XAttribute value) => value != null && (value.Value == "1" || value.Value == "true");
    static bool IsOn(XElement e) => !new[] { "0", "false", "off" }.Contains((string)e.Attribute(W + "val") ?? "1");
    static bool IsDark(string color) => color != null && Regex.IsMatch(color, "^[0-2][0-9A-F][0-2][0-9A-F][0-2][0-9A-F]$", RegexOptions.IgnoreCase);

    // The headings of a slide table usually get white text from the table's style, which isn't written on the text itself
    static bool IsStyledCell(XElement cell)
    {
        var table = cell == null ? null : cell.Ancestors(A + "tbl").FirstOrDefault();
        var look = table == null ? null : table.Element(A + "tblPr");
        if (look == null || look.Element(A + "tableStyleId") == null) return false;
        var row = cell.Parent;
        return IsYes(look.Attribute("firstRow")) && row == table.Elements(A + "tr").First() || IsYes(look.Attribute("lastRow")) && row == table.Elements(A + "tr").Last() ||
            IsYes(look.Attribute("firstCol")) && cell == row.Elements(A + "tc").First() || IsYes(look.Attribute("lastCol")) && cell == row.Elements(A + "tc").Last();
    }

    // Dark slide designs swap the theme's black and white. The slide's master says so, and a slide or layout can change it back.
    bool IsDarkDesign(string part)
    {
        for (int i = 0; i < 3 && part != null && documents.ContainsKey(part) && part.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase); i++)
        {
            var map = documents[part].Descendants().FirstOrDefault(e => e.Name == P + "clrMap" || e.Name == A + "overrideClrMapping");
            if (map != null) return (string)map.Attribute("tx1") == "lt1";
            XDocument rels;
            if (!documents.TryGetValue(RelsFor(part), out rels)) return false;
            string from = RelsFor(part);
            part = rels.Root.Elements(Rels + "Relationship").Where(link => Regex.IsMatch((string)link.Attribute("Type") ?? "", "/(slideLayout|slideMaster)$")).Select(link => Resolve(from, link)).FirstOrDefault();
        }
        return false;
    }

    // A box in any other color can hide things just as well. Shapes with words of their own are left out, because they are usually just that.
    static bool IsCover(XElement look)
    {
        var shape = look.Parent;
        if (shape == null || shape.Name.LocalName == "pic" || shape.Descendants().Any(e => IsText(e) && e.Value.Trim() != "")) return false;
        if (look.Elements(A + "noFill").Any()) return false;
        return look.Elements().Any(e => e.Name.Namespace == A && e.Name.LocalName.EndsWith("Fill")) || shape.Elements().Where(e => e.Name.LocalName == "style").Elements(A + "fillRef").Any(e => (string)e.Attribute("idx") != "0");
    }

    // Black in shapes and slide text: a color number, the theme's text color, or Windows' own black
    bool IsBlackColor(XElement color)
    {
        if (color.Elements().Any(e => e.Name.LocalName == "tint" || e.Name.LocalName == "alpha")) return false;
        string value = (string)color.Attribute("val");
        if (color.Name == A + "schemeClr") value = value == "dk1" || value == (swapped ? "bg1" : "tx1") ? "000000" : null;
        else if (color.Name == A + "sysClr") value = (string)color.Attribute("lastClr");
        else if (value == "black") value = "000000";
        return IsDark(Shift(value, color.Element(A + "lumMod") == null ? 1 : Measure(color.Element(A + "lumMod"), "val") / 100000, Measure(color.Element(A + "lumOff"), "val") / 100000));
    }

    void Redact(IEnumerable<XElement> texts)
    {
        foreach (var text in texts.Where(e => e.Value.Trim() != "" && e.Value != Replacement).ToList()) { text.Value = Replacement; AddFound("Text hidden under black highlighting, now replaced with blocks"); }
    }

    // Newer features sit in a box inside a list of boxes. Take those away too once they are empty.
    static void RemoveWithBox(XElement element)
    {
        var box = element.Parent;
        element.Remove();
        if (box.HasElements || box.Name.LocalName != "ext") return;
        var boxes = box.Parent;
        box.Remove();
        if (boxes != null && !boxes.HasElements) boxes.Remove();
    }

    static int RemoveAll(XElement root, Func<XElement, bool> match)
    {
        var found = root.Descendants().Where(match).ToList();
        foreach (var element in found) if (element.Parent != null) element.Remove();
        return found.Count;
    }

    static int RemoveAttributes(XElement root, Func<XAttribute, bool> match)
    {
        var found = root.DescendantsAndSelf().Attributes().Where(match).ToList();
        foreach (var attribute in found) attribute.Remove();
        return found.Count;
    }

    // Each part lists what it uses in a matching .rels file
    static string RelsFor(string part) { int slash = part.LastIndexOf('/'); return part.Substring(0, slash + 1) + "_rels/" + part.Substring(slash + 1) + ".rels"; }

    string Resolve(string rels, XElement link)
    {
        string target = (string)link.Attribute("Target") ?? "";
        if ((string)link.Attribute("TargetMode") == "External" || target.StartsWith("#")) return null;
        string folder = rels.Substring(0, rels.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase));
        string name = new Uri(new Uri("http://x/" + folder), target).AbsolutePath.TrimStart('/');

        // A name with a space can be stored as it is or in coded form
        return parts.ContainsKey(name) ? name : Uri.UnescapeDataString(name);
    }

    string Target(string part, string id)
    {
        XDocument rels;
        if (id == null || !documents.TryGetValue(RelsFor(part), out rels)) return null;
        var link = rels.Root.Elements(Rels + "Relationship").FirstOrDefault(e => (string)e.Attribute("Id") == id);
        string target = link == null ? null : Resolve(RelsFor(part), link);
        return target != null && parts.ContainsKey(target) ? target : null;
    }

    void RemoveLink(string part, string id)
    {
        XDocument rels;
        if (documents.TryGetValue(RelsFor(part), out rels)) rels.Root.Elements(Rels + "Relationship").Where(e => (string)e.Attribute("Id") == id).ToList().ForEach(e => e.Remove());
    }

    void RemoveLinks(string part, string type)
    {
        XDocument rels;
        if (documents.TryGetValue(RelsFor(part), out rels)) rels.Root.Elements(Rels + "Relationship").Where(e => Regex.IsMatch((string)e.Attribute("Type") ?? "", type, RegexOptions.IgnoreCase)).ToList().ForEach(e => e.Remove());
    }

    void RemovePart(string name)
    {
        removed.Add(name);
        parts.Remove(name);
        documents.Remove(name);
        if (name.IndexOf("_rels/", StringComparison.OrdinalIgnoreCase) < 0) { parts.Remove(RelsFor(name)); documents.Remove(RelsFor(name)); }
    }

    // Drop links and type entries that point at parts which are gone, then look at links that leave the file
    void CleanLinks()
    {
        foreach (string rels in documents.Keys.Where(name => name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var mentioned = new HashSet<string>(documents.Where(part => string.Equals(RelsFor(part.Key), rels, StringComparison.OrdinalIgnoreCase)).SelectMany(part => part.Value.Descendants().Attributes()).Select(a => a.Value));
            foreach (var link in documents[rels].Root.Elements(Rels + "Relationship").ToList())
            {
                // Office shows an empty box for a picture that was already lost, but calls the file damaged if the link itself is gone
                string target = Resolve(rels, link);
                if (target != null && !parts.ContainsKey(target) && (removed.Contains(target) || !mentioned.Contains((string)link.Attribute("Id") ?? ""))) link.Remove();
                if (target == null && Regex.IsMatch((string)link.Attribute("Target") ?? "", @"^file:|^[a-z]:\\|^\\\\", RegexOptions.IgnoreCase)) AddWarning("It links to a file on a computer or network: " + (string)link.Attribute("Target"));
                else if (target == null && !((string)link.Attribute("Type") ?? "").EndsWith("/hyperlink") && Regex.IsMatch((string)link.Attribute("Target") ?? "", "^https?:", RegexOptions.IgnoreCase)) AddWarning("It loads something from the internet each time it is opened, which can tell the owner that you or someone else opened it: " + (string)link.Attribute("Target"));
                else if (target == null && Regex.IsMatch((string)link.Attribute("Target") ?? "", "^(?!#)(?![a-z][a-z0-9+.-]*:).", RegexOptions.IgnoreCase)) AddWarning("It links to a file on a computer or network: " + (string)link.Attribute("Target"));
                else if (target == null) AddSite((string)link.Attribute("Target") ?? "");
            }
        }
        if (sites.Count > 0) AddWarning("Links are kept, and the full address behind one can be private. They go to " + string.Join(", ", sites.Take(MostSites)) + (sites.Count > MostSites ? " and " + (sites.Count - MostSites) + " more" : "") + ".");
        foreach (var entry in documents["[Content_Types].xml"].Root.Elements().Where(e => e.Attribute("PartName") != null).ToList())
        {
            string name = (string)entry.Attribute("PartName");
            if (!parts.ContainsKey(name.TrimStart('/'))) entry.Remove();
            else if (string.Equals(name.TrimStart('/'), main, StringComparison.OrdinalIgnoreCase)) entry.SetAttributeValue("ContentType", PlainKinds[extension]);
        }
        foreach (var entry in documents["[Content_Types].xml"].Root.Elements().Where(e => e.Attribute("Extension") != null).ToList())
            if (!parts.Keys.Any(name => name.EndsWith("." + (string)entry.Attribute("Extension"), StringComparison.OrdinalIgnoreCase))) entry.Remove();
    }

    // Remember where a link goes, without the rest of its address
    void AddSite(string address)
    {
        Uri link;
        if (!Uri.TryCreate(address, UriKind.Absolute, out link)) return;
        string site = link.Scheme == "mailto" ? "an email address" : link.Host;
        if (site != "" && !sites.Contains(site)) sites.Add(site);
    }

    protected override void Write(string path, Action<string> progress, CancellationToken cancel)
    {
        progress("Saving " + Name);
        using (var file = new FileStream(path, FileMode.Create))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            foreach (string name in parts.Keys.OrderBy(name => name != "[Content_Types].xml"))
            {
                cancel.ThrowIfCancellationRequested();
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = FileDate;
                using (var stream = entry.Open())
                    if (documents.ContainsKey(name)) using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) })) documents[name].Save(writer);
                    else stream.Write(parts[name], 0, parts[name].Length);
            }
    }

    // Open the clean copy as if it were a new file. Nothing removable should turn up a second time.
    protected override string FindProblem(string path)
    {
        using (var again = new OfficeFile(File.ReadAllBytes(path)))
        {
            return again.Found.Count == 0 ? null : "It still has: " + string.Join(", ", again.Found) + ".";
        }
    }
}
