using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LiveTranslate.Core.Win32;

namespace LiveTranslate.App.Tray;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly Icon _appIcon;
    private readonly ToolStripMenuItem _toggleWatchEditItem;
    private readonly ToolStripMenuItem _stopWatchItem;

    public event Action? OpenTranslateBarRequested;
    public event Action? StartSnipRequested;
    public event Action? StartAutoWatchRequested;
    public event Action? ToggleWatchEditRequested;
    public event Action? StopAutoWatchRequested;
    public event Action? OpenSettingsRequested;
    public event Action? RestartAsAdminRequested;
    public event Action? ExitRequested;

    public TrayIconManager()
    {
        _appIcon = CreateAppIcon();

        _contextMenu = new ContextMenuStrip();
        var menu = _contextMenu;
        menu.Items.Add("Buka Translate Bar (Alt+T)", null, (_, _) => OpenTranslateBarRequested?.Invoke());
        menu.Items.Add("Snip Translate Layar (Alt+S)", null, (_, _) => StartSnipRequested?.Invoke());
        menu.Items.Add("Auto-Watch Area Chat (Alt+W)", null, (_, _) => StartAutoWatchRequested?.Invoke());

        _toggleWatchEditItem = new ToolStripMenuItem("Edit / Geser Overlay Watch (Alt+E)", null, (_, _) => ToggleWatchEditRequested?.Invoke())
        {
            Enabled = false
        };
        _stopWatchItem = new ToolStripMenuItem("Hentikan Auto-Watch", null, (_, _) => StopAutoWatchRequested?.Invoke())
        {
            Enabled = false
        };
        menu.Items.Add(_toggleWatchEditItem);
        menu.Items.Add(_stopWatchItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Pengaturan...", null, (_, _) => OpenSettingsRequested?.Invoke());

        if (ElevationHelper.IsCurrentProcessElevated())
        {
            menu.Items.Add(new ToolStripMenuItem("✓ Mode Administrator Aktif") { Enabled = false });
        }
        else
        {
            menu.Items.Add("Restart sebagai Administrator (untuk game elevated)", null, (_, _) => RestartAsAdminRequested?.Invoke());
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Keluar", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Text = ElevationHelper.IsCurrentProcessElevated()
                ? "Live Translate (Admin) — Alt+T / Alt+S / Alt+W"
                : "Live Translate — Alt+T / Alt+S / Alt+W",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenTranslateBarRequested?.Invoke();
    }

    public void SetAutoWatchActive(bool active)
    {
        _toggleWatchEditItem.Enabled = active;
        _stopWatchItem.Enabled = active;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(2500, title, message, icon);
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(59, 130, 246));
        using var path = new GraphicsPath();
        path.AddArc(2, 2, 10, 10, 180, 90);
        path.AddArc(20, 2, 10, 10, 270, 90);
        path.AddArc(20, 20, 10, 10, 0, 90);
        path.AddArc(2, 20, 10, 10, 90, 90);
        path.CloseFigure();
        g.FillPath(bgBrush, path);

        using var font = new Font("Segoe UI", 11.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("LT", font, textBrush, new RectangleF(0, 1, 32, 30), sf);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _appIcon.Dispose();
    }
}
