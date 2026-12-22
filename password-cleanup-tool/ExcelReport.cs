using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Xml;

// Writes the change list as an Excel file without needing Excel installed
static class ExcelReport
{
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string Package = "http://schemas.openxmlformats.org/package/2006/";
    const string TypePrefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";

    // Save the list, with passwords only when asked; every cell is plain text, so nothing runs as a formula
    public static void Save(AuditResult result, string path, bool includePasswords)
    {
        var sheet = new StringBuilder("<worksheet xmlns=\"" + Main + "\">")
            .Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
        var titles = new List<string> { "Group", "Reason", "Site", "Username" };
        if (includePasswords) titles.Add("Password");
        for (int i = 0; i < titles.Count; i++)
            sheet.AppendFormat("<col min=\"{0}\" max=\"{0}\" width=\"{1}\" customWidth=\"1\"/>", i + 1, Settings.ReportWidths[i]);
        sheet.Append("</cols><sheetData>");
        AddRow(sheet, 1, titles.Select(t => TextCell(t, 1)));
        int row = 2;
        foreach (var item in result.Items)
        {
            var cells = new List<string> { "<c><v>" + item.Group + "</v></c>", ReasonCell(item), TextCell(item.Site, 2), TextCell(item.Usernames, 2) };
            if (includePasswords) cells.Add(TextCell(item.Password, 2));
            AddRow(sheet, row++, cells);
        }
        sheet.Append("</sheetData></worksheet>");

        using (var file = File.Create(path))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            AddPart(zip, "[Content_Types].xml", "<Types xmlns=\"" + Package + "content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"" + TypePrefix + "sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"" + TypePrefix + "worksheet+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"" + TypePrefix + "styles+xml\"/></Types>");
            AddPart(zip, "_rels/.rels", "<Relationships xmlns=\"" + Package + "relationships\"><Relationship Id=\"rId1\" Type=\"" + Relationships + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            AddPart(zip, "xl/workbook.xml", "<workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Relationships + "\"><sheets><sheet name=\"Passwords to change\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            AddPart(zip, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"" + Package + "relationships\"><Relationship Id=\"rId1\" Type=\"" + Relationships + "/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"" + Relationships + "/styles\" Target=\"styles.xml\"/></Relationships>");
            AddPart(zip, "xl/styles.xml", "<styleSheet xmlns=\"" + Main + "\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
                + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
                + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>"
                + "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
            AddPart(zip, "xl/worksheets/sheet1.xml", sheet.ToString());
        }
    }

    // Color only the word Compromised, leaving any reuse note in black
    static string ReasonCell(ChangeItem item)
    {
        if (!item.Compromised) return TextCell(item.Reason, 2);
        var word = Settings.CompromisedLabel;
        return "<c s=\"2\" t=\"inlineStr\"><is><r><rPr><b/><sz val=\"11\"/><color rgb=\"" + Settings.CompromisedColor + "\"/><rFont val=\"Calibri\"/></rPr>" + TextNode(word) + "</r>"
            + (item.Reason == word ? "" : "<r><rPr><sz val=\"11\"/><rFont val=\"Calibri\"/></rPr>" + TextNode(item.Reason.Substring(word.Length)) + "</r>") + "</is></c>";
    }

    static string TextCell(string text, int style) => "<c s=\"" + style + "\" t=\"inlineStr\"><is>" + TextNode(text) + "</is></c>";

    // Drop control characters that Excel files cannot hold
    static string TextNode(string text)
    {
        var clean = new string(text.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
        return "<t xml:space=\"preserve\">" + SecurityElement.Escape(clean) + "</t>";
    }

    static void AddRow(StringBuilder sheet, int number, IEnumerable<string> cells)
    {
        sheet.Append("<row r=\"" + number + "\">").Append(string.Concat(cells)).Append("</row>");
    }

    static void AddPart(ZipArchive zip, string name, string xml)
    {
        using (var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)))
            writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
    }
}
