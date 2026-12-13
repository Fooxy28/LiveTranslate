using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace LiveTranslate.Core.Ocr;

public static class ScreenCaptureService
{
    public static Rectangle GetVirtualScreenBounds() => SystemInformation.VirtualScreen;

    public static Bitmap CaptureVirtualScreen()
    {
        var bounds = GetVirtualScreenBounds();
        return CaptureRegion(bounds);
    }

    public static Bitmap CaptureRegion(Rectangle region)
    {
        int width = Math.Max(1, region.Width);
        int height = Math.Max(1, region.Height);

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(region.Left, region.Top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
