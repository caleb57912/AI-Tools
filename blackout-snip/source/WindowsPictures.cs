using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Reads HEIC, AVIF and WebP pictures with the readers built into Windows
static class WindowsPictures
{
    public static Picture Load(byte[] source, RotateFlipType turn)
    {
        BitmapSource image;
        try
        {
            using (var stream = new MemoryStream(source))
            {
                // This also converts a color profile, such as the wide colors of an iPhone, to the standard colors every program expects
                image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            }
        }
        catch (Exception problem) when (problem is NotSupportedException || problem is FileFormatException || problem is System.Runtime.InteropServices.COMException || problem is ArgumentException)
        {
            throw new InvalidDataException("Windows can't read this picture. Save it as JPG first, or install what it needs from the Microsoft Store: \"HEIF Image Extensions\" and \"HEVC Video Extensions\" for HEIC, \"HEIF Image Extensions\" and \"AV1 Video Extension\" for AVIF, or \"WebP Image Extensions\" for WebP.");
        }
        using (var bitmap = new Bitmap(image.PixelWidth, image.PixelHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
            image.CopyPixels(Int32Rect.Empty, data.Scan0, data.Stride * data.Height, data.Stride);
            bitmap.UnlockBits(data);
            bitmap.RotateFlip(turn);
            return Picture.FromImage(bitmap);
        }
    }
}
