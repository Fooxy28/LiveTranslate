using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using LiveTranslate.Core.Win32;

namespace LiveTranslate.App.Windows;

public partial class RegionSelectorWindow : Window
{
    private System.Windows.Point _startDip;
    private bool _isDragging;

    public Rectangle? SelectedPhysicalRegion { get; private set; }
    public Rect? SelectedDipRegion { get; private set; }

    public RegionSelectorWindow(string promptText, Bitmap? frozenScreen = null)
    {
        InitializeComponent();
        HintText.Text = promptText;

        if (frozenScreen is not null)
        {
            FrozenBackdrop.Source = ToBitmapSource(frozenScreen);
            FrozenBackdrop.Visibility = Visibility.Visible;
        }

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += (_, _) =>
        {
            var activeWorkArea = MonitorHelper.GetCursorWorkAreaDip(this);
            double bannerLeft = activeWorkArea.Left - Left + Math.Max(20, (activeWorkArea.Width - HintBanner.ActualWidth) / 2);
            double bannerTop = activeWorkArea.Top - Top + 24;
            Canvas.SetLeft(HintBanner, bannerLeft);
            Canvas.SetTop(HintBanner, bannerTop);

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            OverlayWindowHelper.ApplyToolWindowStyle(hwnd);
            Activate();
        };
    }

    private static BitmapSource ToBitmapSource(Bitmap bitmap)
    {
        IntPtr hBitmap = bitmap.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SelectedPhysicalRegion = null;
            DialogResult = false;
            Close();
        }
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        SelectedPhysicalRegion = null;
        DialogResult = false;
        Close();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        _startDip = e.GetPosition(RootCanvas);
        SelectionRect.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        UpdateSelectionVisual(_startDip);
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        UpdateSelectionVisual(e.GetPosition(RootCanvas));
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();

        var endDip = e.GetPosition(RootCanvas);
        double x = Math.Min(_startDip.X, endDip.X);
        double y = Math.Min(_startDip.Y, endDip.Y);
        double w = Math.Abs(endDip.X - _startDip.X);
        double h = Math.Abs(endDip.Y - _startDip.Y);

        if (w < 8 || h < 8)
        {
            SelectedPhysicalRegion = null;
            DialogResult = false;
            Close();
            return;
        }

        var topLeftScreen = PointToScreen(new System.Windows.Point(x, y));
        var bottomRightScreen = PointToScreen(new System.Windows.Point(x + w, y + h));

        int px = (int)Math.Round(topLeftScreen.X);
        int py = (int)Math.Round(topLeftScreen.Y);
        int pw = Math.Max(1, (int)Math.Round(bottomRightScreen.X - topLeftScreen.X));
        int ph = Math.Max(1, (int)Math.Round(bottomRightScreen.Y - topLeftScreen.Y));

        SelectedPhysicalRegion = new Rectangle(px, py, pw, ph);
        SelectedDipRegion = new Rect(Left + x, Top + y, w, h);
        DialogResult = true;
        Close();
    }

    private void UpdateSelectionVisual(System.Windows.Point current)
    {
        double x = Math.Min(_startDip.X, current.X);
        double y = Math.Min(_startDip.Y, current.Y);
        double w = Math.Abs(current.X - _startDip.X);
        double h = Math.Abs(current.Y - _startDip.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = w;
        SelectionRect.Height = h;

        SizeBadgeText.Text = $"{(int)w} × {(int)h}";
        Canvas.SetLeft(SizeBadge, x);
        Canvas.SetTop(SizeBadge, Math.Max(4, y - 24));
    }
}
