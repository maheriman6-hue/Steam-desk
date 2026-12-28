using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PCDeck;

internal sealed class DisplayStreamer
{
    private static readonly object EncoderGate = new();

    public static byte[]? Capture(int monitor, int maxWidth, int quality)
    {
        var screens = Screen.AllScreens;
        if (screens.Length == 0) return null;
        var screen = screens[Math.Clamp(monitor, 0, screens.Length - 1)];
        var bounds = screen.Bounds;
        maxWidth = Math.Clamp(maxWidth, 640, 1920);
        quality = Math.Clamp(quality, 25, 90);
        var height = Math.Max(360, bounds.Height * maxWidth / bounds.Width);
        height = Math.Min(height, 1080);

        try
        {
            using var bitmap = new Bitmap(maxWidth, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
            var jpeg = GetEncoder(ImageFormat.Jpeg);
            if (jpeg is null) return null;
            lock (EncoderGate)
            {
                using var parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);
                using var stream = new MemoryStream();
                bitmap.Save(stream, jpeg, parameters);
                return stream.ToArray();
            }
        }
        catch (Exception error) when (error is OutOfMemoryException or ExternalException or ArgumentException)
        {
            return null;
        }
    }

    private static ImageCodecInfo? GetEncoder(ImageFormat format)
    {
        foreach (var codec in ImageCodecInfo.GetImageEncoders())
            if (codec.FormatID == format.Guid) return codec;
        return null;
    }
}
