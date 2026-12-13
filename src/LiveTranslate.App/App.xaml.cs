using System.Drawing;
using System.IO;
using System.Windows;
using LiveTranslate.App.Tray;
using LiveTranslate.App.Windows;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Ocr;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Win32;

namespace LiveTranslate.App;

public partial class App : System.Windows.Application
{
    private ConfigService _configService = null!;
    private AppConfig _config = null!;
    private TranslationManager _translationManager = null!;
    private WindowInputService _inputService = null!;
    private WindowsOcrService _ocrService = null!;
    private HotkeyService _hotkeyService = null!;
    private TrayIconManager _trayIcon = null!;

    private TranslateBarWindow _translateBar = null!;
    private WatchOverlayWindow _watchOverlay = null!;
    private SettingsWindow? _settingsWindow;
    private IReadOnlyList<string>? _availableOcrTags;
    private bool _isSelectingRegion;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException", args.Exception);
            args.Handled = true;
        };

        _configService = new ConfigService();
        _config = _configService.Load();
        _translationManager = new TranslationManager(_config);
        _inputService = new WindowInputService();
        _ocrService = new WindowsOcrService();
        _hotkeyService = new HotkeyService();

        _translateBar = new TranslateBarWindow(_config, _configService, _translationManager, _inputService);
        _translateBar.RestartAsAdminRequested += HandleRestartAsAdmin;

        _watchOverlay = new WatchOverlayWindow(_config, _configService, _ocrService, _translationManager, () => _availableOcrTags);
        _watchOverlay.WatchStopped += () => _trayIcon.SetAutoWatchActive(false);

        _trayIcon = new TrayIconManager();
        _trayIcon.OpenTranslateBarRequested += OpenOrToggleTranslateBar;
        _trayIcon.StartSnipRequested += StartSnipTranslate;
        _trayIcon.StartAutoWatchRequested += StartAutoWatchSelection;
        _trayIcon.ToggleWatchEditRequested += () => _watchOverlay.ToggleEditMode();
        _trayIcon.StopAutoWatchRequested += () => _watchOverlay.StopWatching();
        _trayIcon.OpenSettingsRequested += OpenSettings;
        _trayIcon.RestartAsAdminRequested += HandleRestartAsAdmin;
        _trayIcon.ExitRequested += ShutdownApp;

        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        var failedHotkeys = RegisterHotkeys();

        // Warm up Windows OCR worker and cache installed language tags in background
        _ = Task.Run(async () =>
        {
            var langs = await _ocrService.GetAvailableLanguagesAsync();
            _availableOcrTags = langs.Select(l => l.LanguageTag).ToList();
        });

        if (failedHotkeys.Count > 0)
        {
            _trayIcon.ShowBalloon(
                "Live Translate Aktif (Shortcut Konflik)",
                $"Gagal mendaftarkan: {string.Join(", ", failedHotkeys)}. Tutup aplikasi lain yang memakai shortcut tersebut.",
                System.Windows.Forms.ToolTipIcon.Warning);
        }
        else
        {
            _trayIcon.ShowBalloon(
                "Live Translate Aktif",
                "Alt+T: Translate Bar  |  Alt+S: Snip Layar  |  Alt+W: Auto-Watch Chat");
        }
    }

    private List<string> RegisterHotkeys()
    {
        var failed = new List<string>();
        if (!_hotkeyService.Register(HotkeyAction.TranslateBar, _config.HotkeyTranslateBar))
            failed.Add(_config.HotkeyTranslateBar);
        if (!_hotkeyService.Register(HotkeyAction.SnipTranslate, _config.HotkeySnip))
            failed.Add(_config.HotkeySnip);
        if (!_hotkeyService.Register(HotkeyAction.AutoWatch, _config.HotkeyAutoWatch))
            failed.Add(_config.HotkeyAutoWatch);
        if (!_hotkeyService.Register(HotkeyAction.ToggleWatchEdit, _config.HotkeyToggleWatchEdit))
            failed.Add(_config.HotkeyToggleWatchEdit);
        return failed;
    }

    private void OnHotkeyPressed(HotkeyAction action)
    {
        Dispatcher.Invoke(() =>
        {
            switch (action)
            {
                case HotkeyAction.TranslateBar:
                    OpenOrToggleTranslateBar();
                    break;
                case HotkeyAction.SnipTranslate:
                    StartSnipTranslate();
                    break;
                case HotkeyAction.AutoWatch:
                    StartAutoWatchSelection();
                    break;
                case HotkeyAction.ToggleWatchEdit:
                    _watchOverlay.ToggleEditMode();
                    break;
            }
        });
    }

    private void OpenOrToggleTranslateBar()
    {
        if (_translateBar.IsVisible)
        {
            _translateBar.CloseWithoutRollback();
        }
        else
        {
            _translateBar.OpenForActiveTarget();
        }
    }

    private async void StartSnipTranslate()
    {
        if (_isSelectingRegion) return;
        _isSelectingRegion = true;

        Rectangle physRect;
        Rect dipRect;
        Bitmap? croppedBitmap = null;

        try
        {
            var virtualBounds = ScreenCaptureService.GetVirtualScreenBounds();
            using var frozenScreen = ScreenCaptureService.CaptureVirtualScreen();

            var selector = new RegionSelectorWindow(
                "Snip Translate — Drag area teks atau gambar di layar (Esc untuk batal)",
                frozenScreen);
            if (selector.ShowDialog() != true || selector.SelectedPhysicalRegion is null || selector.SelectedDipRegion is null)
                return;

            physRect = selector.SelectedPhysicalRegion.Value;
            dipRect = selector.SelectedDipRegion.Value;

            int cropX = Math.Clamp(physRect.Left - virtualBounds.Left, 0, Math.Max(0, frozenScreen.Width - 1));
            int cropY = Math.Clamp(physRect.Top - virtualBounds.Top, 0, Math.Max(0, frozenScreen.Height - 1));
            int cropW = Math.Clamp(physRect.Width, 1, frozenScreen.Width - cropX);
            int cropH = Math.Clamp(physRect.Height, 1, frozenScreen.Height - cropY);
            croppedBitmap = frozenScreen.Clone(new Rectangle(cropX, cropY, cropW, cropH), frozenScreen.PixelFormat);
        }
        catch (Exception ex)
        {
            LogError("StartSnipTranslate.Select", ex);
            croppedBitmap?.Dispose();
            return;
        }
        finally
        {
            _isSelectingRegion = false;
        }

        SnipResultWindow? resultWindow = null;
        try
        {
            using var bitmap = croppedBitmap;
            resultWindow = new SnipResultWindow(dipRect, _config, _configService, _translationManager);
            resultWindow.Show();

            string ocrTag = LanguageCatalog.ResolveOcrLanguageTag(
                _config.ScreenSourceLang,
                _config.OcrLanguageTag,
                _availableOcrTags);

            var ocr = await _ocrService.RecognizeAsync(bitmap, ocrTag);
            if (!ocr.Success)
            {
                resultWindow.ShowError(ocr.ErrorMessage ?? "OCR gagal membaca area ini.", ocr.LanguagePackMissing);
                return;
            }

            string text = OcrTextFormatter.NormalizeOcrText(ocr.Text);
            if (string.IsNullOrWhiteSpace(text))
            {
                resultWindow.ShowError("Tidak ada teks yang terdeteksi pada area tersebut.");
                return;
            }

            resultWindow.ShowStatus("Menerjemahkan...");
            var translation = await _translationManager.TranslateAsync(text, _config.ScreenSourceLang, _config.ScreenTargetLang);
            if (!translation.Success)
            {
                resultWindow.ShowError(translation.ErrorMessage ?? "Gagal menerjemahkan teks.");
                return;
            }

            resultWindow.ShowResult(translation.TranslatedText, text);
        }
        catch (Exception ex)
        {
            LogError("StartSnipTranslate.Process", ex);
            resultWindow?.ShowError($"Terjadi kesalahan: {ex.Message}");
        }
    }

    private void StartAutoWatchSelection()
    {
        if (_isSelectingRegion) return;
        _isSelectingRegion = true;

        try
        {
            var selector = new RegionSelectorWindow("Auto-Watch — Drag area chat masuk (Discord/Game) untuk dipantau live (Esc untuk batal)");
            if (selector.ShowDialog() != true || selector.SelectedPhysicalRegion is null || selector.SelectedDipRegion is null)
                return;

            _watchOverlay.StartWatching(selector.SelectedPhysicalRegion.Value, selector.SelectedDipRegion.Value);
            _trayIcon.SetAutoWatchActive(true);
        }
        finally
        {
            _isSelectingRegion = false;
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_config, _configService, _ocrService);
        _settingsWindow.SettingsSaved += () =>
        {
            _translationManager.UpdateConfig(_config);
            _translateBar.RefreshFromConfig();
        };
        _settingsWindow.RestartAsAdminRequested += HandleRestartAsAdmin;
        _settingsWindow.Show();
    }

    private void HandleRestartAsAdmin()
    {
        if (ElevationHelper.RestartAsAdministrator())
        {
            ShutdownApp();
        }
        else
        {
            _trayIcon.ShowBalloon("Batal", "Tidak jadi menjalankan ulang sebagai Administrator.", System.Windows.Forms.ToolTipIcon.Warning);
        }
    }

    private void ShutdownApp()
    {
        _translateBar.DisposeHook();
        _watchOverlay.StopWatching(notify: false);
        _hotkeyService.Dispose();
        _trayIcon.Dispose();
        _ocrService.Dispose();
        _translationManager.Dispose();
        Shutdown();
    }

    private static void LogError(string context, Exception ex)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiveTranslate");
            Directory.CreateDirectory(dir);
            string logPath = Path.Combine(dir, "error.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {ex}{Environment.NewLine}");
        }
        catch { }
    }
}
