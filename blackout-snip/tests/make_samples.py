# Makes the test files. Everything in them is made up. "SECRET" marks what must be gone from a clean copy, "KEEP" what must stay.
# Needs: ffmpeg, and pip install pillow pillow-heif piexif python-docx openpyxl python-pptx mutagen
import io, os, re, struct, subprocess, sys, zipfile
import docx, openpyxl, openpyxl.chart, piexif, pptx, pptx.chart.data, pptx.enum.chart, pptx.dml.color, pillow_heif
from docx.shared import Inches
from mutagen.flac import FLAC, Picture
from mutagen.id3 import COMM, ID3, TIT2
from PIL import Image, ImageDraw, PngImagePlugin

# ===================== VARIABLES =====================
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "samples")
W = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"'
# =====================================================


def path(name): return os.path.join(OUT, name)


# A picture with a red left half and a blue right half
def two_colors(mode="RGB"):
    picture = Image.new(mode, (200, 100), "blue")
    ImageDraw.Draw(picture).rectangle((0, 0, 99, 99), fill="red")
    return picture


# Change files inside a zip, or add new ones
def edit_zip(name, change=None, add=None):
    source = zipfile.ZipFile(path(name))
    parts = {n: source.read(n) for n in source.namelist()}
    source.close()
    for part, function in (change or {}).items(): parts[part] = function(parts[part].decode()).encode()
    for part, data in (add or {}).items(): parts[part] = data if isinstance(data, bytes) else data.encode()
    with zipfile.ZipFile(path(name), "w", zipfile.ZIP_DEFLATED) as target:
        for part, data in parts.items(): target.writestr(part, data)


def pictures():
    exif = piexif.dump({
        "0th": {piexif.ImageIFD.Make: b"SECRET Phone", piexif.ImageIFD.Artist: b"SECRET Person", piexif.ImageIFD.Orientation: 6},
        "GPS": {piexif.GPSIFD.GPSLatitudeRef: b"N", piexif.GPSIFD.GPSLatitude: ((1, 1), (2, 1), (3, 1))},
        "1st": {piexif.ImageIFD.Compression: 6}, "thumbnail": jpeg(two_colors().resize((40, 20)))})
    two_colors().save(path("photo.jpg"), exif=exif, quality=95)
    with open(path("photo.jpg"), "ab") as file: file.write(b"SECRET leftover")
    notes = PngImagePlugin.PngInfo()
    notes.add_text("Author", "SECRET Person")
    two_colors().save(path("cropped.png"), pnginfo=notes)
    with open(path("cropped.png"), "ab") as file: file.write(b"SECRET cropped part")
    Image.new("RGB", (60, 40), (200, 100, 100)).save(path("wide-color.png"), pnginfo=notes, icc_profile=wide_profile())
    clear = two_colors("RGBA")
    clear.putpixel((5, 5), (1, 2, 3, 0))
    clear.save(path("see-through.png"))
    two_colors().save(path("web.webp"), lossless=True, exif=exif)
    pillow_heif.register_heif_opener()
    two_colors().save(path("phone.heic"), exif=exif)
    two_colors().save(path("scan.tif"), save_all=True, append_images=[Image.new("RGB", (200, 100), "green")], description="SECRET note")
    two_colors().convert("P").save(path("moving.gif"), save_all=True, append_images=[Image.new("P", (200, 100))], comment=b"SECRET note")


# A color profile with a wide range of colors, like the one iPhones attach (Display P3)
def wide_profile():
    number = lambda value: struct.pack(">i", round(value * 65536))
    xyz = lambda *values: b"XYZ \0\0\0\0" + b"".join(map(number, values))
    curve = b"curv\0\0\0\0" + struct.pack(">IH", 1, round(2.2 * 256)) + bytes(2)
    name = b"desc\0\0\0\0" + struct.pack(">I", 5) + b"Wide\0" + bytes(78)
    tags = {b"desc": name + bytes(-len(name) % 4), b"cprt": b"text\0\0\0\0none", b"wtpt": xyz(0.9642, 1, 0.8249), b"rXYZ": xyz(0.51512, 0.2412, -0.00105), b"gXYZ": xyz(0.29198, 0.69225, 0.04189), b"bXYZ": xyz(0.1571, 0.06657, 0.78407), b"rTRC": curve, b"gTRC": curve, b"bTRC": curve}
    table, data, start = struct.pack(">I", len(tags)), b"", 132 + 12 * len(tags)
    for tag, value in tags.items():
        table += tag + struct.pack(">II", start + len(data), len(value))
        data += value
    head = struct.pack(">I4sI4s4s4s", start + len(data), b"\0\0\0\0", 0x02100000, b"mntr", b"RGB ", b"XYZ ") + bytes(12) + b"acsp" + bytes(28) + number(0.9642) + number(1) + number(0.8249)
    return head + bytes(128 - len(head)) + table + data


def jpeg(picture, exif=b""):
    data = io.BytesIO()
    picture.save(data, "JPEG", exif=exif)
    return data.getvalue()


# Text with a black box drawn over it, which is how many PDFs are wrongly redacted
def pdf():
    page = b"BT /F1 24 Tf 72 700 Td (KEEP visible) Tj ET BT /F1 24 Tf 72 600 Td (SECRET covered) Tj ET 0 g 60 590 300 40 re f"
    objects = [b"<</Type/Catalog/Pages 2 0 R>>", b"<</Type/Pages/Count 2/Kids[3 0 R 6 0 R]>>",
               b"<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
               b"<</Length %d>>\nstream\n%s\nendstream" % (len(page), page), b"<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>",
               b"<</Type/Page/Parent 2 0 R/MediaBox[0 0 792 612]>>", b"<</Author(SECRET Person)/Title(SECRET title)>>"]
    data, offsets = b"%PDF-1.4\n", []
    for number, body in enumerate(objects, 1):
        offsets.append(len(data))
        data += b"%d 0 obj\n%s\nendobj\n" % (number, body)
    table = len(data)
    data += b"xref\n0 %d\n0000000000 65535 f \n" % (len(objects) + 1) + b"".join(b"%010d 00000 n \n" % o for o in offsets)
    data += b"trailer\n<</Size %d/Root 1 0 R/Info 7 0 R>>\nstartxref\n%d\n%%%%EOF\n" % (len(objects) + 1, table)
    with open(path("covered.pdf"), "wb") as file: file.write(data)


def word():
    document = docx.Document()
    document.core_properties.author = "SECRET Person"
    paragraph = document.add_paragraph("KEEP visible text ")
    document.add_comment(paragraph.runs, text="SECRET comment", author="SECRET Person")
    document.add_paragraph("MARKER")
    exif = piexif.dump({"0th": {piexif.ImageIFD.Artist: b"SECRET Person"}})
    document.add_picture(io.BytesIO(jpeg(two_colors(), exif)), width=Inches(2))
    document.save(path("letter.docx"))
    runs = (f'<w:r><w:rPr><w:highlight w:val="black"/></w:rPr><w:t>SECRET highlighted</w:t></w:r>'
            '<w:r><w:rPr><w:vanish/></w:rPr><w:t>SECRET hidden</w:t></w:r>'
            '<w:del w:id="90" w:author="SECRET Person"><w:r><w:delText>SECRET deleted</w:delText></w:r></w:del>'
            '<w:ins w:id="91" w:author="SECRET Person"><w:r><w:t>KEEP added</w:t></w:r></w:ins>')
    edit_zip("letter.docx", {"word/document.xml": lambda x: re.sub(r"<w:r>(?:(?!</w:r>).)*MARKER</w:t></w:r>", runs, x, flags=re.S).replace("<a:stretch>", '<a:srcRect r="50000"/><a:stretch>', 1).replace('descr=""', 'descr="SECRET folder"').replace("<pic:cNvPr ", '<pic:cNvPr descr="SECRET folder" ', 1)})


def excel():
    book = openpyxl.Workbook()
    book.properties.creator = "SECRET Person"
    sheet = book.active
    sheet["A1"] = "KEEP visible"
    sheet["A2"] = "SECRET covered"
    sheet["A2"].fill = openpyxl.styles.PatternFill("solid", fgColor="FF000000")
    sheet["A3"] = 5
    sheet["A4"] = "=A3*2"
    sheet["A1"].comment = openpyxl.comments.Comment("SECRET comment", "SECRET Person")
    sheet.row_dimensions[3].hidden = True
    book.create_sheet("Extra").sheet_state = "hidden"
    chart = openpyxl.chart.BarChart()
    chart.add_data(openpyxl.chart.Reference(sheet, min_col=1, min_row=3, max_row=4))
    sheet.add_chart(chart, "C3")
    book.save(path("budget.xlsx"))


def powerpoint():
    deck = pptx.Presentation()
    deck.core_properties.author = "SECRET Person"
    slide = deck.slides.add_slide(deck.slide_layouts[5])
    slide.shapes.title.text = "KEEP title"
    slide.notes_slide.notes_text_frame.text = "SECRET speaker note"
    data = pptx.chart.data.CategoryChartData()
    data.categories = ["KEEP one", "two"]
    data.add_series("Sales", (1, 2))
    slide.shapes.add_chart(pptx.enum.chart.XL_CHART_TYPE.PIE, 0, 0, 3000000, 3000000, data)
    box = slide.shapes.add_shape(1, 0, 0, 900000, 900000)
    box.fill.solid()
    box.fill.fore_color.rgb = pptx.dml.color.RGBColor(0, 0, 0)
    deck.save(path("slides.pptx"))


def ffmpeg(*options): subprocess.run(["ffmpeg", "-y", "-loglevel", "error", *options], check=True)


def media():
    tags = ["-metadata", "title=SECRET title", "-metadata", "artist=SECRET Person"]
    tone = ["-f", "lavfi", "-i", "sine=duration=1"]
    ffmpeg(*tone, *tags, path("voice.wav"))
    ffmpeg(*tone, *tags, path("song.flac"))
    ffmpeg(*tone, "-write_id3v1", "1", path("song.mp3"))
    tag = ID3()
    tag.add(TIT2(encoding=1, text="SECRET title"))
    tag.add(COMM(encoding=0, lang="eng", desc="", text="SECRET comment"))
    tag.save(path("song.mp3"), v1=2)
    song, cover = FLAC(path("song.flac")), Picture()
    cover.data, cover.desc = jpeg(two_colors()), "SECRET cover"
    song.add_picture(cover)
    song.save()

    # The subtitle track is relabeled as a data track, like the ones phones use for location
    with open(path("captions.srt"), "w") as file: file.write("1\n00:00:00,000 --> 00:00:01,000\nSECRET location track\n")
    ffmpeg("-f", "lavfi", "-i", "testsrc=duration=1:size=160x120:rate=10", *tone, "-i", path("captions.srt"), "-map", "0", "-map", "1", "-map", "2",
           "-c:v", "libx264", "-c:a", "aac", "-c:s", "mov_text", "-shortest", *tags, "-metadata", "location=+01.0000-002.0000/SECRET", "-metadata", "creation_time=2020-01-02T03:04:05Z",
           "-movflags", "use_metadata_tags", path("clip.mov"))
    os.remove(path("captions.srt"))
    with open(path("clip.mov"), "rb") as file: data = file.read()
    label = max(data.find(b"mhlr" + kind) for kind in (b"sbtl", b"text", b"subt"))
    if label < 0: sys.exit("The subtitle track was not found in clip.mov")
    data = data[:label + 4] + b"meta" + data[label + 8:]
    with open(path("clip.mov"), "wb") as file: file.write(data)

    # Cameras and editors can add a track that holds the clip's name and the time of day
    ffmpeg("-f", "lavfi", "-i", "testsrc=duration=1:size=160x120:rate=10", "-c:v", "libx264", "-timecode", "08:15:00:00", "-metadata:s:v", "reel_name=SECRET reel", path("timecode.mov"))


# Name the kinds to make, or name none to make them all
KINDS = {"pictures": pictures, "pdf": pdf, "word": word, "excel": excel, "powerpoint": powerpoint, "media": media}
os.makedirs(OUT, exist_ok=True)
for kind in sys.argv[1:] or KINDS: KINDS[kind]()
print("Made", len(os.listdir(OUT)), "files in", OUT)
