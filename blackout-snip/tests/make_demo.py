# Makes the files shown in the guide's pictures and used by the window test. Every name, number and place in them is made up.
# Needs: pip install pillow piexif python-docx reportlab
import os
import docx, piexif
from PIL import Image, ImageDraw, ImageFont
from reportlab.lib.pagesizes import landscape, letter
from reportlab.pdfgen import canvas

# ===================== VARIABLES =====================
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "demo")
FONT = "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
# =====================================================


# An invoice with a name already "hidden" under a black box, and a card number in the exact middle of the page
def invoice():
    page = canvas.Canvas(os.path.join(OUT, "Invoice.pdf"), pagesize=letter, invariant=1)
    page.setAuthor("Sam Sample")
    page.setTitle("Invoice 1001")
    page.setFont("Helvetica-Bold", 28)
    page.drawString(72, 690, "Invoice 1001")
    page.setFont("Helvetica", 14)
    for line, text in enumerate(["Sample Garden Supplies", "1 Example Street, Sampletown"]): page.drawString(72, 660 - line * 20, text)
    page.drawString(72, 590, "Billed to:")
    page.drawString(150, 590, "Alex Example, 555-0100")
    page.rect(145, 584, 180, 20, fill=1, stroke=0)
    for line, (item, price) in enumerate([("Item", "Price"), ("2 bags of soil", "$18.00"), ("1 watering can", "$12.50"), ("Total", "$30.50")]):
        page.drawString(72, 530 - line * 24, item)
        page.drawRightString(540, 530 - line * 24, price)
    page.drawCentredString(306, 391, "Paid with card 4000 0000 0000 0002")
    page.drawString(72, 320, "Thank you for your order.")
    page.showPage()
    page.setPageSize(landscape(letter))
    page.setFont("Helvetica-Bold", 28)
    page.drawString(72, 500, "Delivery notes")
    page.setFont("Helvetica", 14)
    page.drawString(72, 460, "Leave the soil by the side gate.")
    page.save()


def photo():
    picture = Image.new("RGB", (1200, 800), (135, 190, 235))
    draw = ImageDraw.Draw(picture)
    draw.ellipse((880, 90, 1020, 230), fill=(255, 226, 120))
    draw.rectangle((0, 420, 1200, 600), fill=(40, 120, 170))
    draw.rectangle((0, 580, 1200, 800), fill=(236, 212, 160))
    draw.polygon([(300, 330), (300, 480), (180, 480)], fill="white")
    draw.polygon([(310, 300), (310, 480), (430, 480)], fill=(250, 240, 230))
    draw.polygon([(170, 490), (440, 490), (400, 530), (210, 530)], fill=(150, 70, 50))
    exif = piexif.dump({"0th": {piexif.ImageIFD.Make: b"Sample", piexif.ImageIFD.Model: b"Sample Phone 1"}, "Exif": {piexif.ExifIFD.DateTimeOriginal: b"2020:01:02 03:04:05"},
                        "GPS": {piexif.GPSIFD.GPSLatitudeRef: b"N", piexif.GPSIFD.GPSLatitude: ((0, 1), (0, 1), (0, 1)), piexif.GPSIFD.GPSLongitudeRef: b"W", piexif.GPSIFD.GPSLongitude: ((0, 1), (0, 1), (0, 1))}})
    picture.save(os.path.join(OUT, "Beach photo.jpg"), quality=90, exif=exif)


# A letter marked with a phone's highlighter set to black, which leaves the writing faintly visible
def marked():
    picture = Image.new("RGB", (1000, 640), "white")
    draw, font = ImageDraw.Draw(picture), ImageFont.truetype(FONT, 34)
    lines = ["Dear neighbor,", "The spare key is under the blue pot.", "The gate code is 0000.", "Thank you for feeding the cat!"]
    for number, line in enumerate(lines): draw.text((80, 90 + number * 110), line, "black", font)
    marker = Image.new("RGBA", picture.size, (0, 0, 0, 0))
    for top in (188, 298): ImageDraw.Draw(marker).rounded_rectangle((70, top, 680, top + 66), 24, fill=(0, 0, 0, 236))
    Image.alpha_composite(picture.convert("RGBA"), marker).convert("RGB").save(os.path.join(OUT, "Marked letter.png"))


def report():
    document = docx.Document()
    document.core_properties.author = "Sam Sample"
    document.core_properties.comments = ""
    document.add_heading("Garden club report", 0)
    paragraph = document.add_paragraph("The plant sale raised $410 this year.")
    document.add_comment(paragraph.runs, text="Don't share this number yet", author="Sam Sample")
    document.save(os.path.join(OUT, "Report.docx"))


os.makedirs(OUT, exist_ok=True)
for make in (invoice, photo, marked, report): make()
