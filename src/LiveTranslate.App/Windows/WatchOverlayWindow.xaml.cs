using System.Drawing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Ocr;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Win32;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace LiveTranslate.App.Windows;

public partial class WatchOverlayWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly WindowsOcrService _ocrService;
    private readonly TranslationManager _translationManager;
    private readonly Func<IReadOnlyList<string>?>? _availableOcrTagsAccessor;

    private Rectangle _watchedPhysicalRegion;
    private CancellationTokenSource? _watchCts;
    private string _lastOcrText = string.Empty;
    private volatile bool _forceRetranslate;
    private double _fontSize;
    private bool _isEditMode;

    public event Action? WatchStopped;

    public WatchOverlayWindow(
        AppConfig config,
        ConfigService configService,
        WindowsOcrService ocrService,
        TranslationManager translationManager,
        Func<IReadOnlyList<string>?>? availableOcrTagsAccessor = null)
    {
        InitializeComponent();
        _config = config;
        _configService = configService;
        _ocrService = ocrService;
        _translationManager = translationManager;
        _availableOcrTagsAccessor = availableOcrTagsAccessor;

        _fontSize = Math.Clamp(_config.OverlayFontSize, 11.0, 22.0);
        TranslatedContentText.FontSize = _fontSize;
        TranslatedContentText.LineHeight = _fontSize * 1.5;

        SourceInitialized += (_, _) =>
        {
            ApplyOverlayMode();
            // Exclude overlay from screen capture so Auto-Watch does not read its own text.
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            OverlayWindowHelper.ExcludeFromCapture(hwnd);
        };
    }

    public void StartWatching(Rectangle physicalRegion, Rect dipRegion)
    {
        StopWatching(notify: false);

        _watchedPhysicalRegion = physicalRegion;
        _lastOcrText = string.Empty;
        _forceRetranslate = false;

        _fontSize = Math.Clamp(_config.OverlayFontSize, 11.0, 22.0);
        TranslatedContentText.FontSize = _fontSize;
        TranslatedContentText.LineHeight = _fontSize * 1.5;

        var center = new System.Drawing.Point(
            physicalRegion.Left + physicalRegion.Width / 2,
            physicalRegion.Top + physicalRegion.Height / 2);
        var workArea = MonitorHelper.GetWorkAreaDip(this, center);

        Width = Math.Clamp(dipRegion.Width * 0.8, 340, 560);
        Height = Math.Clamp(dipRegion.Height * 0.7, 160, 340);

        if (dipRegion.Right + 12 + Width <= workArea.Right)
        {
            Left = dipRegion.Right + 12;
            Top = Math.Clamp(dipRegion.Top, workArea.Top + 8, Math.Max(workArea.Top + 8, workArea.Bottom - Height - 8));
        }
        else
        {
            Left = Math.Clamp(dipRegion.Left, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - Width - 8));
            Top = dipRegion.Top - Height - 8 >= workArea.Top
                ? dipRegion.Top - Height - 8
                : Math.Min(workArea.Bottom - Height - 8, dipRegion.Bottom + 8);
        }

        Opacity = Math.Clamp(_config.WatchOverlayOpacity, 0.45, 1.0);
        _isEditMode = false;
        TranslatedContentText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        TranslatedContentText.Text = "Memantau area terpilih...";
        Show();
        ApplyOverlayMode();

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        OverlayWindowHelper.ExcludeFromCapture(hwnd);

        _watchCts = new CancellationTokenSource();
        var token = _watchCts.Token;
        _ = Task.Run(() => WatchLoopAsync(token), token);
    }

    public void ToggleEditMode()
    {
        if (!IsVisible) return;
        _isEditMode = !_isEditMode;
        ApplyOverlayMode();
    }

    public void StopWatching(bool notify = true)
    {
        _watchCts?.Cancel();
        _watchCts?.Dispose();
        _watchCts = null;

        _lastOcrText = string.Empty;
        _forceRetranslate = false;

        Hide();
        if (notify)
            WatchStopped?.Invoke();
    }

    private void ApplyOverlayMode()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            OverlayWindowHelper.SetClickThrough(hwnd, clickThrough: !_isEditMode, noActivate: !_isEditMode);
        }

        EditControls.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        LangSwapButton.Visibility = _isEditMode ? Visibility.Visible : Visibility.Collapsed;
        LangSwapButton.Content = $"{_config.ScreenSourceLang.ToUpperInvariant()} → {_config.ScreenTargetLang.ToUpperInvariant()}";

        OuterBorder.BorderBrush = _isEditMode
            ? (Brush)FindResource("AccentBrush")
            : new SolidColorBrush(Color.FromRgb(46, 46, 52));
        WatchHeaderText.Text = _isEditMode
            ? "geser/resize, lalu klik Kunci"
            : $"{_config.ScreenSourceLang.ToUpperInvariant()} → {_config.ScreenTargetLang.ToUpperInvariant()}   (Alt+E edit)";
    }

    private async Task WatchLoopAsync(CancellationToken token)
    {
        Bitmap? previousFrame = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    bool force = _forceRetranslate;
                    using var currentFrame = ScreenCaptureService.CaptureRegion(_watchedPhysicalRegion);
                    bool changed = force || PixelDiffService.HasMeaningfulChange(previousFrame, currentFrame);

                    if (changed)
                    {
                        _forceRetranslate = false;
                        previousFrame?.Dispose();
                        previousFrame = (Bitmap)currentFrame.Clone();

                        string ocrTag = LanguageCatalog.ResolveOcrLanguageTag(
                            _config.ScreenSourceLang,
                            _config.OcrLanguageTag,
                            _availableOcrTagsAccessor?.Invoke());

                        var ocr = await _ocrService.RecognizeAsync(currentFrame, ocrTag, token);
                        if (token.IsCancellationRequested) break;

                        if (!ocr.Success)
                        {
                            Dispatcher.Invoke(() =>
                            {
                                TranslatedContentText.Foreground = (Brush)FindResource("WarningBrush");
                                TranslatedContentText.Text = ocr.ErrorMessage ?? "OCR gagal.";
                            });
                        }
                        else
                        {
                            string normalized = OcrTextFormatter.NormalizeOcrText(ocr.Text);
                            if (!string.IsNullOrEmpty(normalized) && (force || !string.Equals(normalized, _lastOcrText, StringComparison.Ordinal)))
                            {
                                var tr = await _translationManager.TranslateAsync(
                                    normalized,
                                    _config.ScreenSourceLang,
                                    _config.ScreenTargetLang,
                                    token);

                                if (!token.IsCancellationRequested)
                                {
                                    if (tr.Success)
                                    {
                                        _lastOcrText = normalized;
                                        string formatted = OcrTextFormatter.FormatReadableText(tr.TranslatedText);
                                        Dispatcher.Invoke(() =>
                                        {
                                            TranslatedContentText.Foreground = (Brush)FindResource("TextPrimaryBrush");
                                            TranslatedContentText.Text = formatted;
                                            WatchScrollViewer.ScrollToEnd();
                                        });
                                    }
                                    else
                                    {
                                        Dispatcher.Invoke(() =>
                                        {
                                            TranslatedContentText.Foreground = (Brush)FindResource("WarningBrush");
                                            TranslatedContentText.Text = tr.ErrorMessage ?? "Gagal menerjemahkan.";
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                }

                try
                {
                    await Task.Delay(Math.Clamp(_config.WatchIntervalMs, 500, 5000), token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            previousFrame?.Dispose();
        }
    }

    private void LangSwapButton_Click(object sender, RoutedEventArgs e)
    {
        string currentSrc = _config.ScreenSourceLang;
        string currentTgt = _config.ScreenTargetLang;
        string newSrc = currentTgt;
        string newTgt = currentSrc.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? (currentTgt.Equals("id", StringComparison.OrdinalIgnoreCase) ? "en" : "id")
            : currentSrc;

        _config.ScreenSourceLang = newSrc;
        _config.ScreenTargetLang = newTgt;
        _configService.Save(_config);
        _lastOcrText = string.Empty;
        _forceRetranslate = true;
        ApplyOverlayMode();
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        string text = TranslatedContentText.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            System.Windows.Clipboard.SetText(text);
            CopyButton.Content = "Tersalin";
            await Task.Delay(1500);
            CopyButton.Content = "Salin";
        }
        catch { }
    }

    private void FontDown_Click(object sender, RoutedEventArgs e)
    {
        _fontSize = Math.Max(11.0, _fontSize - 1.5);
        TranslatedContentText.FontSize = _fontSize;
        TranslatedContentText.LineHeight = _fontSize * 1.5;
        _config.OverlayFontSize = _fontSize;
        _configService.Save(_config);
    }

    private void FontUp_Click(object sender, RoutedEventArgs e)
    {
        _fontSize = Math.Min(22.0, _fontSize + 1.5);
        TranslatedContentText.FontSize = _fontSize;
        TranslatedContentText.LineHeight = _fontSize * 1.5;
        _config.OverlayFontSize = _fontSize;
        _configService.Save(_config);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isEditMode && e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void LockButton_Click(object sender, RoutedEventArgs e)
    {
        _isEditMode = false;
        ApplyOverlayMode();
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => StopWatching();
}
