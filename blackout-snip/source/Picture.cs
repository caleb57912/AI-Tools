using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// One picture or page, held as plain pixels. Erasing overwrites its pixels directly, so nothing is stored underneath a mark.
class Picture : IDisposable
{
    // ===================== VARIABLES =====================
    // Every erased pixel becomes this exact color
    const int EraseColor = unchecked((int)0xFF000000);

    // 1 to 100. Higher looks better and makes bigger files
    const long JpegQuality = 92;

    // See-through pixels weaker than this, out of 255, can't be seen, so they are wiped
    const int FaintestKept = 8;

    // The only sections a saved PNG may contain. Anything else could carry hidden data, so the check fails.
    static readonly string[] AllowedSections = { "IHDR", "sRGB", "gAMA", "cHRM", "pHYs", "sBIT", "IDAT", "IEND" };
    // =====================================================

    static readonly byte[] PngStart = { 137, 80, 78, 71, 13, 10, 26, 10 };

    int[] pixels;
    GCHandle pin;

    public int Width { get; private set; }
    public int Height { get; private set; }

    // Pixels per inch, for the size of a page in a PDF
    public double DotsAcross = PdfWriter.DotsPerInch, DotsDown = PdfWriter.DotsPerInch;
    public Bitmap Image { get; private set; }
    public Rectangle Bounds => new Rectangle(0, 0, Width, Height);

    public Picture(int width, int height) => Use(new int[checked(width * height)], width, height);

    // Copy an area of the screen
    public static Picture FromScreen(Rectangle area)
    {
        var picture = new Picture(area.Width, area.Height);
        using (var graphics = Graphics.FromImage(picture.Image)) graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    // Copy the visible pixels of any image. See-through areas become white, so nothing can hide inside them.
    public static Picture FromImage(Image image, Size size = default(Size))
    {
        var picture = size.IsEmpty ? new Picture(image.Width, image.Height) : new Picture(size.Width, size.Height);
        using (var graphics = Graphics.FromImage(picture.Image))
        {
            graphics.Clear(Color.White);
            graphics.DrawImage(image, picture.Bounds, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        }
        return picture;
    }

    // Overwrite every pixel in a box
    public void EraseBox(Rectangle box)
    {
        box.Intersect(Bounds);
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++) pixels[y * Width + x] = EraseColor;
    }

    // Overwrite every pixel within reach of a brush stroke, with no soft edges that could show what was there
    public void EraseStroke(IList<PointF> points, float radius)
    {
        for (int i = 0; i < points.Count; i++)
        {
            PointF from = points[Math.Max(0, i - 1)], to = points[i];
            float dx = to.X - from.X, dy = to.Y - from.Y, length = dx * dx + dy * dy;
            var area = Rectangle.FromLTRB(
                (int)Math.Floor(Math.Min(from.X, to.X) - radius), (int)Math.Floor(Math.Min(from.Y, to.Y) - radius),
                (int)Math.Ceiling(Math.Max(from.X, to.X) + radius) + 1, (int)Math.Ceiling(Math.Max(from.Y, to.Y) + radius) + 1);
            area.Intersect(Bounds);
            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                {
                    // Distance from this pixel to the closest point on the line
                    float along = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - from.X) * dx + (y - from.Y) * dy) / length));
                    float ax = from.X + along * dx - x, ay = from.Y + along * dy - y;
                    if (ax * ax + ay * ay <= radius * radius) pixels[y * Width + x] = EraseColor;
                }
        }
    }

    // Keep only one area. It moves to a new, smaller picture and the old one is wiped.
    public void Crop(Rectangle area)
    {
        area.Intersect(Bounds);
        if (area.Width < 1 || area.Height < 1) return;
        var kept = new int[area.Width * area.Height];
        for (int y = 0; y < area.Height; y++) Array.Copy(pixels, (area.Top + y) * Width + area.Left, kept, y * area.Width, area.Width);
        Dispose();
        Use(kept, area.Width, area.Height);
    }

    // Build a separate image from the current pixels, for the clipboard or a file
    public Bitmap MakeCopy(SizeF dots = default(SizeF))
    {
        var copy = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        SetDots(copy, dots);
        var data = copy.LockBits(Bounds, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        var row = new byte[data.Stride];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int color = pixels[y * Width + x];
                row[x * 3] = (byte)color;
                row[x * 3 + 1] = (byte)(color >> 8);
                row[x * 3 + 2] = (byte)(color >> 16);
            }
            Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
        }
        copy.UnlockBits(data);
        return copy;
    }

    // The dots per inch. Documents use it to work out the size of a repeating background, and it says nothing private.
    static void SetDots(Bitmap copy, SizeF dots)
    {
        bool usable = dots.Width >= 1 && dots.Width <= 10000 && dots.Height >= 1 && dots.Height <= 10000;
        copy.SetResolution(usable ? dots.Width : 96, usable ? dots.Height : 96);
    }

    public byte[] ToPng(SizeF dots = default(SizeF))
    {
        using (var copy = MakeCopy(dots))
        using (var stream = new MemoryStream())
        {
            copy.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
    }

    public byte[] ToJpeg(SizeF dots = default(SizeF))
    {
        var encoder = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
        using (var copy = MakeCopy(dots))
        using (var stream = new MemoryStream())
        using (var settings = new EncoderParameters(1))
        {
            settings.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, JpegQuality);
            copy.Save(stream, encoder, settings);
            return stream.ToArray();
        }
    }

    // Look for anything in a PNG file beyond the picture on screen. Returns null when it is clean.
    public string FindPngProblem(byte[] file)
    {
        if (!file.Take(PngStart.Length).SequenceEqual(PngStart)) return "It is not a PNG picture.";

        // Walk through the sections: 4 bytes of length, 4 of name, the data, then 4 of checksum
        int position = PngStart.Length;
        string name = "";
        while (name != "IEND")
        {
            if (position + 12 > file.Length) return "It is incomplete.";
            long length = (uint)(file[position] << 24 | file[position + 1] << 16 | file[position + 2] << 8 | file[position + 3]);
            name = Encoding.ASCII.GetString(file, position + 4, 4);
            if (!AllowedSections.Contains(name)) return "It has an unexpected section named " + name + ".";
            if (position + 12 + length > file.Length) return "It is incomplete.";
            position += 12 + (int)length;
        }
        if (position != file.Length) return "It has leftover data after the end of the picture.";

        // Compare every pixel with the picture on screen
        using (var stream = new MemoryStream(file))
        using (var saved = new Bitmap(stream)) return Matches(saved) ? null : "It does not match the picture on screen.";
    }

    // Where a JPEG picture ends, or -1 if that can't be worked out
    public static int JpegEnd(byte[] file)
    {
        for (int position = 2; position + 4 <= file.Length && file[position] == 0xFF;)
        {
            int marker = file[position + 1];
            if (marker == 0xD9) return position + 2;
            if (marker == 0xFF) { position++; continue; }
            position += 2 + (file[position + 2] << 8 | file[position + 3]);

            // Skip the picture data up to the next real marker
            if (marker == 0xDA) while (position + 1 < file.Length && (file[position] != 0xFF || file[position + 1] == 0 || file[position + 1] >= 0xD0 && file[position + 1] <= 0xD7)) position++;
            if (position + 2 == file.Length && file[position] == 0xFF && file[position + 1] == 0xD9) return position + 2;
        }
        return -1;
    }

    // Rebuild a PNG that has see-through parts, for use inside a document where they are part of the look.
    // Colors under fully see-through spots are wiped. Returns null when nothing is see-through.
    public static byte[] RebuildSeeThrough(byte[] png, Func<Size, Rectangle> area)
    {
        using (var stream = new MemoryStream(png))
        using (var image = new Bitmap(stream, true))
        using (var copy = image.Clone(area(image.Size), PixelFormat.Format32bppArgb))
        {
            var data = copy.LockBits(new Rectangle(Point.Empty, copy.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            var row = new int[copy.Width];
            bool seeThrough = false;
            for (int y = 0; y < copy.Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                for (int x = 0; x < row.Length; x++)
                {
                    int strength = row[x] >> 24 & 0xFF;
                    if (strength < 255) seeThrough = true;
                    if (strength < FaintestKept) row[x] = 0;
                }
                Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
            }
            copy.UnlockBits(data);
            if (!seeThrough) return null;
            SetDots(copy, new SizeF(image.HorizontalResolution, image.VerticalResolution));
            using (var result = new MemoryStream())
            {
                copy.Save(result, ImageFormat.Png);
                return result.ToArray();
            }
        }
    }

    // The same check for JPEG: only picture data is allowed, and nothing after the end
    public string FindJpegProblem(byte[] file)
    {
        int position = 2;
        if (file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8) return "It is not a JPEG picture.";
        while (true)
        {
            if (position + 4 > file.Length || file[position] != 0xFF) return "It is incomplete.";
            int marker = file[position + 1], length = file[position + 2] << 8 | file[position + 3];
            bool allowed = marker == 0xE0 && length == 16 || marker == 0xDB || marker == 0xC4 || marker == 0xDD || marker >= 0xC0 && marker <= 0xC2 || marker == 0xDA;
            if (!allowed) return "It has an unexpected section (" + marker.ToString("X2") + ").";
            position += 2 + length;
            if (marker != 0xDA) continue;

            // Skip the picture data up to the next real marker
            while (position + 1 < file.Length && (file[position] != 0xFF || file[position + 1] == 0 || file[position + 1] >= 0xD0 && file[position + 1] <= 0xD7)) position++;
            if (position + 1 < file.Length && file[position + 1] == 0xD9) break;
        }
        if (position + 2 != file.Length) return "It has leftover data after the end of the picture.";
        using (var stream = new MemoryStream(file))
        using (var saved = new Bitmap(stream)) return saved.Width == Width && saved.Height == Height ? null : "It does not match the picture on screen.";
    }

    public bool Matches(Bitmap other)
    {
        if (other.Width != Width || other.Height != Height) return false;
        var data = other.LockBits(Bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new int[Width];
            for (int y = 0; y < Height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, Width);
                for (int x = 0; x < Width; x++) if (((row[x] ^ pixels[y * Width + x]) & 0xFFFFFF) != 0) return false;
            }
            return true;
        }
        finally { other.UnlockBits(data); }
    }

    // Wipe the pixels before letting go of the memory
    public void Dispose()
    {
        if (pixels == null) return;
        Image.Dispose();
        Array.Clear(pixels, 0, pixels.Length);
        pin.Free();
        pixels = null;
    }

    // Let the drawing code work on our pixels directly, so there is only one copy
    void Use(int[] newPixels, int width, int height)
    {
        pixels = newPixels;
        Width = width;
        Height = height;
        pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        Image = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, pin.AddrOfPinnedObject());
    }
}
