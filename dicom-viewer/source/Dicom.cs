using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

class DicomException : Exception { public DicomException(string message) : base(message) { } }

// One DICOM tag. Exactly one of Data, Items or Fragments is used.
class Element
{
    public uint Tag;
    public string VR = "UN";
    public byte[] Data = new byte[0];
    public List<Dataset> Items;       // sequence
    public List<byte[]> Fragments;    // compressed pixel data; the first entry is the offset table
}

class Dataset
{
    public readonly SortedDictionary<uint, Element> Elements = new SortedDictionary<uint, Element>();
    public Encoding[] Charset = { Encoding.GetEncoding(28591) };

    public Element Find(uint tag) { Element e; return Elements.TryGetValue(tag, out e) ? e : null; }
    public bool Has(uint tag) { var e = Find(tag); return e != null && (e.Data.Length > 0 || e.Items != null || e.Fragments != null); }

    public string Text(uint tag)
    {
        var e = Find(tag);
        if (e == null || e.Items != null || e.Fragments != null) return "";
        if (e.VR == "US" || e.VR == "SS" || e.VR == "UL" || e.VR == "SL" || e.VR == "FL" || e.VR == "FD" || e.VR == "AT")
            return string.Join("\\", Numbers(tag).Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray());
        bool free = e.VR == "PN" || e.VR == "LO" || e.VR == "SH" || e.VR == "LT" || e.VR == "ST" || e.VR == "UT" || e.VR == "UC" || e.VR == "UN";
        return DicomText.Decode(e.Data, free ? Charset : new[] { Encoding.GetEncoding(28591) }).Trim(' ', '\0');
    }

    public string First(uint tag) { return Text(tag).Split('\\')[0].Trim(); }

    public double[] Numbers(uint tag)
    {
        var e = Find(tag);
        if (e == null || e.Items != null || e.Fragments != null) return new double[0];
        var d = e.Data;
        int size = e.VR == "US" || e.VR == "SS" || e.VR == "AT" ? 2 : e.VR == "UL" || e.VR == "SL" || e.VR == "FL" ? 4 : e.VR == "FD" ? 8 : 0;
        if (size > 0)
        {
            var list = new double[d.Length / size];
            for (int i = 0; i < list.Length; i++)
                list[i] = e.VR == "US" || e.VR == "AT" ? BitConverter.ToUInt16(d, i * 2) : e.VR == "SS" ? BitConverter.ToInt16(d, i * 2) : e.VR == "UL" ? BitConverter.ToUInt32(d, i * 4)
                    : e.VR == "SL" ? BitConverter.ToInt32(d, i * 4) : e.VR == "FL" ? BitConverter.ToSingle(d, i * 4) : BitConverter.ToDouble(d, i * 8);
            return list;
        }
        if (e.VR != "DS" && e.VR != "IS") return new double[0];
        var numbers = new List<double>();
        foreach (var part in Text(tag).Split('\\'))
        {
            double n;
            if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n) || double.IsNaN(n) || double.IsInfinity(n)) return new double[0];
            numbers.Add(n);
        }
        return numbers.ToArray();
    }

    public double Number(uint tag, double missing) { var n = Numbers(tag); return n.Length > 0 ? n[0] : missing; }
    public int Int(uint tag, int missing) { double n = Number(tag, missing); return n >= int.MinValue && n <= int.MaxValue ? (int)n : missing; }

    public List<Dataset> Sequence(uint tag) { var e = Find(tag); return e != null && e.Items != null ? e.Items : new List<Dataset>(); }
    public Dataset FirstItem(uint tag) { return Sequence(tag).FirstOrDefault(); }
}

static class DicomText
{
    static Encoding Named(string name) { try { return Encoding.GetEncoding(name); } catch (ArgumentException) { return Encoding.GetEncoding(28591); } }

    public static Encoding[] Charsets(string value)
    {
        var list = new List<Encoding>();
        foreach (var part in value.Split('\\'))
        {
            string p = part.Trim().Replace("ISO 2022 IR ", "ISO_IR ");
            string name = p == "ISO_IR 192" ? "utf-8" : p == "ISO_IR 101" ? "iso-8859-2" : p == "ISO_IR 109" ? "iso-8859-3" : p == "ISO_IR 110" ? "iso-8859-4" : p == "ISO_IR 144" ? "iso-8859-5"
                : p == "ISO_IR 127" ? "iso-8859-6" : p == "ISO_IR 126" ? "iso-8859-7" : p == "ISO_IR 138" ? "iso-8859-8" : p == "ISO_IR 148" ? "iso-8859-9" : p == "ISO_IR 166" ? "windows-874"
                : p == "ISO_IR 13" ? "shift_jis" : p == "ISO_IR 87" || p == "ISO_IR 159" ? "iso-2022-jp" : p == "ISO_IR 149" ? "euc-kr" : p == "ISO_IR 58" ? "gb2312" : p == "GB18030" || p == "GBK" ? "GB18030" : "iso-8859-1";
            list.Add(Named(name));
        }
        return list.ToArray();
    }

    public static string Decode(byte[] data, Encoding[] sets)
    {
        bool escapes = Array.IndexOf(data, (byte)27) >= 0;
        if (!escapes) return sets[0].GetString(data);
        // Text that switches alphabets: pick the one that is declared for it
        foreach (var set in sets) if (set.WebName == "iso-2022-jp") return set.GetString(data);
        var plain = new List<byte>();
        for (int i = 0; i < data.Length; i++)
        {
            if (data[i] != 27) { plain.Add(data[i]); continue; }
            i++;
            while (i < data.Length && data[i] >= 0x20 && data[i] < 0x30) i++;   // skip the escape code
        }
        return sets[sets.Length - 1].GetString(plain.ToArray());
    }

    // DOE^JANE^Q -> DOE, JANE Q. The same name can follow in other scripts, after "=". The first one that is filled in is used.
    public static string Name(string raw)
    {
        var parts = (raw.Split('=').FirstOrDefault(s => s.Trim('^', ' ') != "") ?? "").Split('^').Select(p => p.Trim()).ToArray();
        string rest = string.Join(" ", parts.Skip(1).Where(p => p != "").ToArray());
        return rest == "" ? parts[0] : parts[0] == "" ? rest : parts[0] + ", " + rest;
    }

    public static string Date(string raw)
    {
        raw = raw.Replace(".", "");
        DateTime d;
        return raw.Length >= 8 && DateTime.TryParseExact(raw.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d.ToString("yyyy-MM-dd") : raw;
    }

    public static string Time(string raw)
    {
        raw = raw.Replace(":", "");
        return raw.Length >= 4 ? raw.Substring(0, 2) + ":" + raw.Substring(2, 2) : raw;
    }
}

class DicomFile
{
    public const string ImplicitLittle = "1.2.840.10008.1.2", ExplicitLittle = "1.2.840.10008.1.2.1", Deflated = "1.2.840.10008.1.2.1.99", ExplicitBig = "1.2.840.10008.1.2.2";
    const int MaxDepth = 32;
    const long MaxInflated = 2000000000;

    public string Syntax = ImplicitLittle;
    public Dataset Meta = new Dataset(), Data = new Dataset();
    public long PixelEnd;   // set when only the details were read: where the pixels end, 1 when the file does not say, 0 when no pixels were found

    // Cheap check used when a folder holds a mix of files
    public static bool LooksLikeDicom(byte[] b, int size)
    {
        if (size >= 132 && b[128] == 'D' && b[129] == 'I' && b[130] == 'C' && b[131] == 'M') return true;
        // Old files without the header start with group 0008 (or 0002)
        if (size < 16 || b[1] != 0 || (b[0] != 8 && b[0] != 2) || b[3] != 0) return false;
        bool explicitVr = b[4] >= 'A' && b[4] <= 'Z' && b[5] >= 'A' && b[5] <= 'Z';
        return explicitVr || BitConverter.ToUInt32(b, 4) < 1024;
    }

    public static DicomFile Read(byte[] bytes) { return Read(bytes, false); }

    // With "details", reading stops at the pixels, so the bytes may be only the start of the file
    public static DicomFile Read(byte[] bytes, bool details)
    {
        if (!LooksLikeDicom(bytes, bytes.Length)) throw new DicomException("This is not a DICOM file.");
        var file = new DicomFile();
        int at = bytes.Length >= 132 && bytes[128] == 'D' && bytes[129] == 'I' && bytes[130] == 'C' && bytes[131] == 'M' ? 132 : 0;
        if (at + 8 <= bytes.Length && bytes[at] == 2 && bytes[at + 1] == 0)
        {
            var meta = new Reader(bytes, at, bytes.Length, true, false);
            while (meta.More && meta.PeekGroup() == 2) meta.Element(file.Meta, 0);
            at = meta.At;
            string named = file.Meta.First(0x00020010);
            if (named != "") file.Syntax = named;
        }
        else if (at < bytes.Length - 6 && bytes[at + 4] >= 'A' && bytes[at + 4] <= 'Z' && bytes[at + 5] >= 'A' && bytes[at + 5] <= 'Z') file.Syntax = ExplicitLittle;

        if (file.Syntax == Deflated)
        {
            var plain = new MemoryStream();
            using (var inflate = new DeflateStream(new MemoryStream(bytes, at, bytes.Length - at), CompressionMode.Decompress))
            {
                var buffer = new byte[65536]; int n;
                while ((n = inflate.Read(buffer, 0, buffer.Length)) > 0) { plain.Write(buffer, 0, n); if (plain.Length > MaxInflated) throw new DicomException("This compressed file is too large."); }
            }
            bytes = plain.ToArray(); at = 0;
        }
        var reader = new Reader(bytes, at, bytes.Length, file.Syntax != ImplicitLittle, file.Syntax == ExplicitBig);
        // Some systems fill a file up with zeros. After the image that is harmless; anywhere else it is damage
        while (reader.More && !(details && reader.AtPixels) && !(reader.AtFilling && file.Data.Has(0x7FE00010))) reader.Element(file.Data, 0);
        if (details && reader.More) { file.PixelEnd = file.Syntax == Deflated ? 1 : reader.PixelEnd(); if (file.PixelEnd > 0) file.Data.Elements[0x7FE00010] = new Element { Tag = 0x7FE00010, VR = "OW", Data = new byte[1] }; }
        return file;
    }

    class Reader
    {
        readonly byte[] b; readonly int end; readonly bool explicitVr, big;
        public int At;
        public Reader(byte[] bytes, int at, int end, bool explicitVr, bool big) { b = bytes; At = at; this.end = end; this.explicitVr = explicitVr; this.big = big; }
        public bool More { get { return At + 8 <= end; } }
        ushort U16(int i) { if (i < 0 || i + 2 > end) throw Cut(); return big ? (ushort)(b[i] << 8 | b[i + 1]) : (ushort)(b[i] | b[i + 1] << 8); }
        uint U32(int i) { if (i < 0 || i + 4 > end) throw Cut(); return big ? (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]) : BitConverter.ToUInt32(b, i); }
        static DicomException Cut() { return new DicomException("This DICOM file is cut short or damaged."); }
        public int PeekGroup() { return U16(At); }
        public bool AtPixels { get { return TagAt(At) == 0x7FE00010; } }
        public bool AtFilling { get { return TagAt(At) == 0; } }
        public long PixelEnd()
        {
            bool longForm = explicitVr && At + 12 <= end; if (explicitVr && !longForm) throw Cut();
            uint size = U32(At + (longForm ? 8 : 4)); return size == 0xFFFFFFFF ? 1 : size == 0 ? 0 : At + (longForm ? 12 : 8) + (long)size;
        }
        uint TagAt(int i) { return (uint)U16(i) << 16 | U16(i + 2); }

        static bool LongForm(string vr) { return vr == "OB" || vr == "OW" || vr == "OF" || vr == "OD" || vr == "OL" || vr == "OV" || vr == "SQ" || vr == "UT" || vr == "UN" || vr == "UC" || vr == "UR" || vr == "SV" || vr == "UV"; }

        public void Element(Dataset into, int depth)
        {
            if (depth > MaxDepth) throw new DicomException("This DICOM file is nested too deeply.");
            uint tag = TagAt(At); At += 4;
            string vr; uint size;
            if (explicitVr)
            {
                if (At + 4 > end) throw Cut();
                vr = "" + (char)b[At] + (char)b[At + 1];
                if (vr[0] < 'A' || vr[0] > 'Z' || vr[1] < 'A' || vr[1] > 'Z') throw Cut();
                if (LongForm(vr)) { size = U32(At + 4); At += 8; } else { size = U16(At + 2); At += 4; }
            }
            else { size = U32(At); At += 4; vr = DicomNames.VR(tag); }

            var e = new Element { Tag = tag, VR = vr };
            if (size == 0xFFFFFFFF)
            {
                if (tag == 0x7FE00010) { e.Fragments = ReadFragments(); if (!explicitVr) e.VR = "OB"; }
                else
                {
                    // Unknown sequences are always stored in the simplest format
                    var r = vr == "UN" && explicitVr ? new Reader(b, At, end, false, false) : this;
                    e.VR = "SQ"; e.Items = r.ReadItems(-1, depth + 1, into.Charset); At = r.At;
                }
            }
            else
            {
                if (size > (uint)(end - At)) throw Cut();
                if (vr == "SQ") e.Items = ReadItems(At + (int)size, depth + 1, into.Charset);
                else
                {
                    e.Data = new byte[size];
                    Buffer.BlockCopy(b, At, e.Data, 0, (int)size);
                    At += (int)size;
                    if (big) Flip(e.Data, vr);
                }
            }
            into.Elements[tag] = e;
            if (tag == 0x00080005) into.Charset = DicomText.Charsets(into.Text(tag));
        }

        static void Flip(byte[] d, string vr)
        {
            int size = vr == "US" || vr == "SS" || vr == "OW" || vr == "AT" ? 2 : vr == "UL" || vr == "SL" || vr == "FL" || vr == "OF" || vr == "OL" ? 4 : vr == "FD" || vr == "OD" || vr == "SV" || vr == "UV" || vr == "OV" ? 8 : 1;
            if (size > 1) for (int i = 0; i + size <= d.Length; i += size) Array.Reverse(d, i, size);
        }

        // Items use the alphabet of the data around them, unless they name their own
        List<Dataset> ReadItems(int stop, int depth, Encoding[] charset)
        {
            var items = new List<Dataset>();
            while (stop < 0 || At < stop)
            {
                uint tag = TagAt(At), size = U32(At + 4);
                At += 8;
                if (tag == 0xFFFEE0DD) break;
                if (tag != 0xFFFEE000) throw Cut();
                var item = new Dataset { Charset = charset };
                if (size == 0xFFFFFFFF)
                {
                    while (TagAt(At) != 0xFFFEE00D) Element(item, depth);
                    At += 8;
                }
                else
                {
                    if (size > (uint)(end - At)) throw Cut();
                    int itemEnd = At + (int)size;
                    while (At < itemEnd) Element(item, depth);
                }
                items.Add(item);
            }
            return items;
        }

        List<byte[]> ReadFragments()
        {
            var list = new List<byte[]>();
            while (true)
            {
                if (At + 8 > end) { if (list.Count > 1) break; throw Cut(); }   // tolerate a missing end marker
                uint tag = TagAt(At), size = U32(At + 4);
                At += 8;
                if (tag == 0xFFFEE0DD) break;
                if (tag != 0xFFFEE000 || size > (uint)(end - At)) throw Cut();
                var piece = new byte[size];
                Buffer.BlockCopy(b, At, piece, 0, (int)size);
                list.Add(piece); At += (int)size;
            }
            return list;
        }
    }

    // ---- Patient, study and series ----

    public void Describe(Item item)
    {
        var d = Data;
        item.PatientId = d.First(0x00100020); item.Patient = DicomText.Name(d.Text(0x00100010));
        item.Birth = DicomText.Date(d.First(0x00100030)); item.Sex = d.First(0x00100040);
        item.StudyUid = d.First(0x0020000D); item.StudyDate = DicomText.Date(d.First(0x00080020)); item.StudyTime = DicomText.Time(d.First(0x00080030));
        item.StudyText = d.First(0x00081030); item.Accession = d.First(0x00080050); item.Referrer = DicomText.Name(d.Text(0x00080090));
        item.SeriesUid = d.First(0x0020000E); item.SeriesText = d.First(0x0008103E); item.SeriesNumber = d.Int(0x00200011, 0);
        item.Modality = d.First(0x00080060); item.BodyPart = d.First(0x00180015); item.SopUid = d.First(0x00080018); item.InstanceNumber = d.Int(0x00200013, 0);
        item.Rows = d.Int(0x00280010, 0); item.Columns = d.Int(0x00280011, 0);
        item.Frames = Has(d) ? Math.Max(1, d.Int(0x00280008, 1)) : 0;
        item.Syntax = Syntax;
        if (item.StudyUid == "") item.StudyUid = "none:" + item.PatientId + "|" + item.StudyDate;
        if (item.SeriesUid == "") item.SeriesUid = item.StudyUid + "|" + item.SeriesNumber;
    }

    static bool Has(Dataset d) { return d.Has(0x7FE00010); }
}
