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
    // iPhones use a wider range of colors and say so in a profile. The profile is not kept, so convert to the colors every program expects.
    static BitmapSource ToStandardColors(BitmapSource image)
    {
        try
        {
            var profiles = ((BitmapFrame)image).ColorContexts;
            if (profiles != null && profiles.Count > 0)
            {
                var converted = new ColorConvertedBitmap(image, profiles[0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32);
                converted.CopyPixels(new Int32Rect(0, 0, 1, 1), new byte[4], 4, 0);
                return converted;
            }
        }
        catch (Exception problem) when (problem is NotSupportedException || problem is FileFormatException || problem is InvalidOperationException || problem is ArgumentException || problem is IOException || problem is System.Runtime.InteropServices.COMException) { }
        return new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
    }

    public static Picture Load(byte[] source, RotateFlipType turn)
    {
        BitmapSource image;
        try
        {
            using (var stream = new MemoryStream(source))
            {
                image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                image = ToStandardColors(image);
            }
        }
        catch (Exception problem) when (problem is NotSupportedException || problem is FileFormatException || problem is System.Runtime.InteropServices.COMException || problem is ArgumentException)
        {
            throw new InvalidDataException("Windows can't read this picture. Install \"HEIF Image Extensions\" or \"WebP Image Extensions\" from the Microsoft Store, or save the picture as JPG first.");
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
