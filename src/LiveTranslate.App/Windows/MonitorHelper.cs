using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;

namespace LiveTranslate.App.Windows;

internal static class MonitorHelper
{
    public static Rect GetWorkAreaDip(Visual visual, System.Drawing.Point physicalPoint)
    {
        try
        {
            var wa = Screen.FromPoint(physicalPoint).WorkingArea;
            return PhysicalRectToDip(visual, wa);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    public static Rect GetCursorWorkAreaDip(Visual visual) =>
        GetWorkAreaDip(visual, System.Windows.Forms.Cursor.Position);

    public static Rect GetWorkAreaForDipPoint(Visual visual, System.Windows.Point dipPoint)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(visual);
            var physical = new System.Drawing.Point(
                (int)Math.Round(dipPoint.X * dpi.DpiScaleX),
                (int)Math.Round(dipPoint.Y * dpi.DpiScaleY));
            return GetWorkAreaDip(visual, physical);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    private static Rect PhysicalRectToDip(Visual visual, Rectangle physical)
    {
        var source = PresentationSource.FromVisual(visual);
        if (source?.CompositionTarget is { } ct)
        {
            var tl = ct.TransformFromDevice.Transform(new System.Windows.Point(physical.Left, physical.Top));
            var br = ct.TransformFromDevice.Transform(new System.Windows.Point(physical.Right, physical.Bottom));
            return new Rect(tl, br);
        }

        var dpi = VisualTreeHelper.GetDpi(visual);
        double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        return new Rect(physical.Left / sx, physical.Top / sy, physical.Width / sx, physical.Height / sy);
    }
}
