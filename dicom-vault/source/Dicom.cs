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

    public void Set(uint tag, string vr, string value)
    {
        var bytes = (vr == "UI" ? Encoding.ASCII : Charset[0]).GetBytes(value);
        if (bytes.Length % 2 == 1) { Array.Resize(ref bytes, bytes.Length + 1); bytes[bytes.Length - 1] = (byte)(vr == "UI" ? 0 : ' '); }
        Elements[tag] = new Element { Tag = tag, VR = vr, Data = bytes };
    }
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

    // DOE^JANE^Q -> DOE, JANE Q
    public static string Name(string raw)
    {
        var parts = raw.Split('=')[0].Split('^').Select(p => p.Trim()).ToArray();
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

    // Cheap check used when a folder holds a mix of files
    public static bool LooksLikeDicom(byte[] b, int size)
    {
        if (size >= 132 && b[128] == 'D' && b[129] == 'I' && b[130] == 'C' && b[131] == 'M') return true;
        // Old files without the header start with group 0008 (or 0002)
        if (size < 16 || b[1] != 0 || (b[0] != 8 && b[0] != 2) || b[3] != 0) return false;
        bool explicitVr = b[4] >= 'A' && b[4] <= 'Z' && b[5] >= 'A' && b[5] <= 'Z';
        return explicitVr || BitConverter.ToUInt32(b, 4) < 1024;
    }

    public static DicomFile Read(byte[] bytes)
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
        while (reader.More) reader.Element(file.Data, 0);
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
                    e.VR = "SQ"; e.Items = r.ReadItems(-1, depth + 1); At = r.At;
                }
            }
            else
            {
                if (size > (uint)(end - At)) throw Cut();
                if (vr == "SQ") e.Items = ReadItems(At + (int)size, depth + 1);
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

        List<Dataset> ReadItems(int stop, int depth)
        {
            var items = new List<Dataset>();
            while (stop < 0 || At < stop)
            {
                uint tag = TagAt(At), size = U32(At + 4);
                At += 8;
                if (tag == 0xFFFEE0DD) break;
                if (tag != 0xFFFEE000) throw Cut();
                var item = new Dataset();
                if (items.Count > 0) item.Charset = items[0].Charset;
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

    // ---- Writing (used for the anonymized export) ----

    public byte[] Write()
    {
        // Compressed images keep their format; everything else is saved as Explicit Little Endian
        string syntax = Data.Find(0x7FE00010) != null && Data.Find(0x7FE00010).Fragments != null ? Syntax : ExplicitLittle;
        var meta = new Dataset();
        meta.Elements[0x00020001] = new Element { Tag = 0x00020001, VR = "OB", Data = new byte[] { 0, 1 } };
        meta.Set(0x00020002, "UI", Data.First(0x00080016));
        meta.Set(0x00020003, "UI", Data.First(0x00080018));
        meta.Set(0x00020010, "UI", syntax);
        meta.Set(0x00020012, "UI", "2.25.208146021846102847561029384756102938");
        var metaBytes = new MemoryStream();
        WriteSet(metaBytes, meta);
        var file = new MemoryStream();
        file.Write(new byte[128], 0, 128);
        file.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4);
        var size = new Dataset();
        size.Elements[0x00020000] = new Element { Tag = 0x00020000, VR = "UL", Data = BitConverter.GetBytes((uint)metaBytes.Length) };
        WriteSet(file, size);
        metaBytes.WriteTo(file);
        WriteSet(file, Data);
        return file.ToArray();
    }

    static void Put(Stream s, byte[] bytes) { s.Write(bytes, 0, bytes.Length); }
    static void PutTag(Stream s, uint tag) { Put(s, BitConverter.GetBytes((ushort)(tag >> 16))); Put(s, BitConverter.GetBytes((ushort)tag)); }

    static void WriteSet(Stream s, Dataset set)
    {
        foreach (var e in set.Elements.Values)
        {
            if ((e.Tag & 0xFFFF) == 0 && e.Tag != 0x00020000) continue;   // old group lengths would be wrong
            PutTag(s, e.Tag);
            string vr = e.VR;
            bool longForm = vr == "OB" || vr == "OW" || vr == "OF" || vr == "OD" || vr == "OL" || vr == "OV" || vr == "SQ" || vr == "UT" || vr == "UN" || vr == "UC" || vr == "UR" || vr == "SV" || vr == "UV";
            if (!longForm && e.Data.Length > 65534) { vr = "UN"; longForm = true; }
            Put(s, Encoding.ASCII.GetBytes(vr));
            if (e.Items != null)
            {
                Put(s, new byte[2]); Put(s, BitConverter.GetBytes(0xFFFFFFFF));
                foreach (var item in e.Items)
                {
                    PutTag(s, 0xFFFEE000); Put(s, BitConverter.GetBytes(0xFFFFFFFF));
                    WriteSet(s, item);
                    PutTag(s, 0xFFFEE00D); Put(s, new byte[4]);
                }
                PutTag(s, 0xFFFEE0DD); Put(s, new byte[4]);
            }
            else if (e.Fragments != null)
            {
                Put(s, new byte[2]); Put(s, BitConverter.GetBytes(0xFFFFFFFF));
                foreach (var f in e.Fragments) { PutTag(s, 0xFFFEE000); Put(s, BitConverter.GetBytes((uint)f.Length)); Put(s, f); }
                PutTag(s, 0xFFFEE0DD); Put(s, new byte[4]);
            }
            else
            {
                int padded = e.Data.Length + (e.Data.Length & 1);
                if (longForm) { Put(s, new byte[2]); Put(s, BitConverter.GetBytes((uint)padded)); }
                else Put(s, BitConverter.GetBytes((ushort)padded));
                Put(s, e.Data);
                if (padded != e.Data.Length) s.WriteByte(0);
            }
        }
    }

    // ---- Import details ----

    public void Describe(Item item)
    {
        var d = Data;
        item.IsDicom = true;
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

// Removes names, dates, IDs, free text and private tags
static class Anonymizer
{
    // Tags that are emptied or removed. Based on the DICOM Basic Confidentiality Profile (PS3.15 Annex E).
    static readonly uint[] Remove =
    {
        0x00080012, 0x00080013, 0x00080014, 0x00080015, 0x00080021, 0x00080022, 0x00080023, 0x00080024, 0x00080025, 0x0008002A, 0x00080031, 0x00080032, 0x00080033, 0x00080034, 0x00080035, 0x00080080, 0x00080081, 0x00080082,
        0x00080092, 0x00080094, 0x00080096, 0x0008009C, 0x0008009D, 0x00080201, 0x00081010, 0x00081030, 0x0008103E, 0x00081032, 0x00081040, 0x00081041, 0x00081048, 0x00081049, 0x00081050, 0x00081052, 0x00081060, 0x00081062, 0x00081070, 0x00081072,
        0x00081080, 0x00081084, 0x00081110, 0x00081111, 0x00081120, 0x00082111, 0x00084000, 0x00080300,
        0x00180010, 0x00181000, 0x00181002, 0x00181004, 0x00181005, 0x00181007, 0x00181008, 0x00181010, 0x00181012, 0x00181014, 0x00181016, 0x00181018, 0x00181019, 0x0018100A, 0x0018100B, 0x00181030, 0x00181200, 0x00181201, 0x00181400, 0x00184000, 0x00189074, 0x00189151, 0x00189424, 0x0018A003, 0x00181072, 0x00181073, 0x00181078, 0x00181079, 0x00189516, 0x00189517, 0x0018700A, 0x0018700C, 0x0018700E, 0x00181042, 0x00181043,
        0x00203401, 0x00203404, 0x00203406, 0x00204000, 0x00209158, 0x00209161,
        0x00281214, 0x00284000, 0x00321020, 0x00321021, 0x00321030, 0x00321032, 0x00321033, 0x00321060, 0x00321064, 0x00321070, 0x00324000,
        0x00380010, 0x00380011, 0x00380014, 0x00380020, 0x00380021, 0x00380040, 0x00380050, 0x00380060, 0x00380061, 0x00380062, 0x00380300, 0x00380400, 0x00380500, 0x00384000,
        0x00880140, 0x00880200, 0x00880904, 0x00880906, 0x00880910, 0x00880912, 0x04000100, 0x04000402, 0x04000403, 0x04000404, 0x04000550, 0x04000561, 0x04000562, 0x04000565,
        0x00420010, 0x00420011, 0xFFFAFFFA, 0xFFFCFFFC, 0x20300020, 0x22000005, 0x40000010, 0x40004000, 0x00700084, 0x00700086, 0x00700001, 0x00700081, 0x00700082, 0x00700083, 0x0040A123, 0x0040A730
    };
    static readonly uint[] Empty = { 0x00080020, 0x00080030, 0x00080050, 0x00080090, 0x00100030, 0x00100040, 0x00200010 };

    public static void Clean(Dataset d, string alias, string salt) { Clean(d, alias, salt, true); }

    static void Clean(Dataset d, string alias, string salt, bool top)
    {
        foreach (var tag in d.Elements.Keys.ToList())
        {
            uint group = tag >> 16;
            var e = d.Elements[tag];
            bool drop = (group & 1) == 1 || group == 0x0010 || group == 0x0032 || group == 0x0038 || group == 0x0040 || group == 0x4008 || (group >= 0x5000 && group <= 0x501E) || (group >= 0x6000 && group <= 0x601E) || Remove.Contains(tag);
            // Any other person, date or free-text field goes too, including ones this list doesn't name
            if (e.VR == "PN" || e.VR == "DA" || e.VR == "TM" || e.VR == "DT" || e.VR == "LT" || e.VR == "ST" || e.VR == "UT" || e.VR == "UN" || e.VR == "UC" || e.VR == "UR" || e.VR == "AE") drop = true;
            if (drop) { d.Elements.Remove(tag); continue; }
            if (e.Items != null) foreach (var i in e.Items) Clean(i, alias, salt, false);
            // New IDs that still match each other, so series stay together. Standard class and syntax IDs are kept.
            else if (e.VR == "UI" && !d.Text(tag).StartsWith("1.2.840.10008.")) d.Set(tag, "UI", string.Join("\\", d.Text(tag).Split('\\').Select(u => NewUid(u, salt)).ToArray()));
        }
        if (!top) return;
        foreach (var tag in Empty) d.Set(tag, DicomNames.VR(tag), "");
        d.Set(0x00100010, "PN", alias); d.Set(0x00100020, "LO", alias);
        d.Set(0x00120062, "CS", "YES"); d.Set(0x00120063, "LO", "DICOM Vault: names, dates, IDs, free text, private tags");
    }

    static string NewUid(string old, string salt)
    {
        if (old.Trim('\0', ' ') == "") return "";
        using (var mac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes(salt)))
        {
            var hash = mac.ComputeHash(Encoding.ASCII.GetBytes(old));
            var number = new byte[17];
            Buffer.BlockCopy(hash, 0, number, 0, 16);
            return "2.25." + new System.Numerics.BigInteger(number);
        }
    }
}
