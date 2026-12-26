using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SvoyaIgra.QuestionTool.Services;

public static class PictureCopy
{
    private const long MaxPixels = 100_000_000;

    /// <summary>A JPEG no longer than <paramref name="longestSide"/>: only the picture, without the place and time it was taken at.</summary>
    /// <exception cref="NotSupportedException">Not a picture, or a damaged one.</exception>
    public static byte[] Small(string path, int longestSide)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        if ((long)frame.PixelWidth * frame.PixelHeight > MaxPixels) throw new NotSupportedException("The picture is too large");
        var scale = Math.Min(1, (double)longestSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
        // The new pixels know nothing of what the file said about itself.
        var pixels = new FormatConvertedBitmap(new TransformedBitmap(frame, new ScaleTransform(scale, scale)), PixelFormats.Bgr24, null, 0);
        var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(pixels, null, null, null));
        using var copy = new MemoryStream();
        encoder.Save(copy);
        return copy.ToArray();
    }
}
