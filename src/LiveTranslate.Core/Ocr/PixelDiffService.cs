using System.Drawing;
using System.Drawing.Imaging;

namespace LiveTranslate.Core.Ocr;

/// <summary>
/// Fast sampled pixel difference calculator using LockBits so Auto-Watch
/// can skip OCR and API calls whenever the watched chat region has not changed.
/// </summary>
public static class PixelDiffService
{
    public static unsafe double ComputeDifferenceRatio(Bitmap previous, Bitmap current, int strideStep = 4, int channelTolerance = 12)
    {
        if (previous.Width != current.Width || previous.Height != current.Height)
            return 1.0;

        int width = previous.Width;
        int height = previous.Height;
        if (width <= 0 || height <= 0)
            return 0.0;

        var rect = new Rectangle(0, 0, width, height);
        BitmapData? prevData = null;
        BitmapData? currData = null;

        try
        {
            prevData = previous.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            currData = current.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

            byte* prevBase = (byte*)prevData.Scan0;
            byte* currBase = (byte*)currData.Scan0;
            int step = Math.Max(1, strideStep);

            long sampled = 0;
            long changed = 0;

            for (int y = 0; y < height; y += step)
            {
                byte* prevRow = prevBase + (y * prevData.Stride);
                byte* currRow = currBase + (y * currData.Stride);

                for (int x = 0; x < width; x += step)
                {
                    int idx = x * 4;
                    int db = Math.Abs(prevRow[idx] - currRow[idx]);
                    int dg = Math.Abs(prevRow[idx + 1] - currRow[idx + 1]);
                    int dr = Math.Abs(prevRow[idx + 2] - currRow[idx + 2]);

                    sampled++;
                    if (db > channelTolerance || dg > channelTolerance || dr > channelTolerance)
                        changed++;
                }
            }

            return sampled == 0 ? 0.0 : (double)changed / sampled;
        }
        finally
        {
            if (prevData is not null) previous.UnlockBits(prevData);
            if (currData is not null) current.UnlockBits(currData);
        }
    }

    public static bool HasMeaningfulChange(Bitmap? previous, Bitmap current, double threshold = 0.008)
    {
        if (previous is null)
            return true;

        return ComputeDifferenceRatio(previous, current) >= threshold;
    }
}
