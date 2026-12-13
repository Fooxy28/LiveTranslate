using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Ocr;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Win32;
using Brush = System.Windows.Media.Brush;

namespace LiveTranslate.App.Windows;

public partial class SnipResultWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly TranslationManager _translationManager;
    private bool _isPinned;
    private bool _isClosed;
    private string _translatedText = string.Empty;
    private string _originalText = string.Empty;
    private double _fontSize;

    public SnipResultWindow(
        Rect anchorDipRect,
        AppConfig config,
        ConfigService configService,
        TranslationManager translationManager)
    {
        InitializeComponent();
        _config = config;
        _configService = configService;
        _translationManager = translationManager;

        _fontSize = Math.Clamp(_config.OverlayFontSize, 11.5, 22.0);
        TranslatedBox.FontSize = _fontSize;
        UpdateLangHeader();

        var workArea = MonitorHelper.GetWorkAreaForDipPoint(this, new System.Windows.Point(anchorDipRect.Left + anchorDipRect.Width / 2, anchorDipRect.Top + anchorDipRect.Height / 2));
        Left = Math.Clamp(anchorDipRect.Left, workArea.Left + 8, Math.Max(workArea.Left + 8, workArea.Right - Width - 8));
        double preferredTop = anchorDipRect.Bottom + 8;
        Top = preferredTop + 260 > workArea.Bottom
            ? Math.Max(workArea.Top + 8, anchorDipRect.Top - 220)
            : preferredTop;

        Closed += (_, _) => _isClosed = true;
        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            OverlayWindowHelper.ApplyToolWindowStyle(hwnd);
            OverlayWindowHelper.ExcludeFromCapture(hwnd);
        };
    }

    public void ShowStatus(string statusText)
    {
        if (_isClosed) return;
        TranslatedBox.Foreground = (Brush)FindResource("TextSecondaryBrush");
        TranslatedBox.Text = statusText;
    }

    public void ShowResult(string translated, string original)
    {
        if (_isClosed) return;
        _originalText = original;
        _translatedText = OcrTextFormatter.FormatReadableText(translated);
        TranslatedBox.Foreground = (Brush)FindResource("TextPrimaryBrush");
        TranslatedBox.Text = string.IsNullOrWhiteSpace(_translatedText) ? "Tidak ada teks yang terbaca pada area ini." : _translatedText;
        OriginalTextBox.Text = original;
        OpenLangSettingsButton.Visibility = Visibility.Collapsed;
    }

    public void ShowError(string message, bool showLangSettingsButton = false)
    {
        if (_isClosed) return;
        _translatedText = string.Empty;
        TranslatedBox.Foreground = (Brush)FindResource("WarningBrush");
        TranslatedBox.Text = message;
        OriginalTextBox.Text = string.Empty;
        OriginalPanel.Visibility = Visibility.Collapsed;
        OpenLangSettingsButton.Visibility = showLangSettingsButton ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateLangHeader()
    {
        LangSwapButton.Content = $"{_config.ScreenSourceLang.ToUpperInvariant()} → {_config.ScreenTargetLang.ToUpperInvariant()}";
    }

    private void SafeClose()
    {
        if (_isClosed) return;
        _isClosed = true;
        try { Close(); }
        catch { }
    }

    private async void LangSwapButton_Click(object sender, RoutedEventArgs e)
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
        UpdateLangHeader();

        if (string.IsNullOrWhiteSpace(_originalText)) return;

        ShowStatus("Menerjemahkan...");
        try
        {
            var res = await _translationManager.TranslateAsync(_originalText, newSrc, newTgt);
            if (_isClosed) return;
            if (res.Success)
                ShowResult(res.TranslatedText, _originalText);
            else
                ShowError(res.ErrorMessage ?? "Gagal menerjemahkan teks.");
        }
        catch
        {
            if (!_isClosed)
                ShowError("Gagal menerjemahkan teks.");
        }
    }

    private void FontDown_Click(object sender, RoutedEventArgs e)
    {
        _fontSize = Math.Max(11.5, _fontSize - 1.5);
        TranslatedBox.FontSize = _fontSize;
        _config.OverlayFontSize = _fontSize;
        _configService.Save(_config);
    }

    private void FontUp_Click(object sender, RoutedEventArgs e)
    {
        _fontSize = Math.Min(22, _fontSize + 1.5);
        TranslatedBox.FontSize = _fontSize;
        _config.OverlayFontSize = _fontSize;
        _configService.Save(_config);
    }

    private void ToggleOriginalButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(OriginalTextBox.Text)) return;
        bool show = OriginalPanel.Visibility != Visibility.Visible;
        OriginalPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToggleOriginalButton.Foreground = show
            ? (Brush)FindResource("TextPrimaryBrush")
            : (Brush)FindResource("TextSecondaryBrush");
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_translatedText)) return;
        try
        {
            System.Windows.Clipboard.SetText(_translatedText);
            CopyButton.Content = "Tersalin";
            await Task.Delay(1500);
            if (!_isClosed)
                CopyButton.Content = "Salin";
        }
        catch { }
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        PinButton.Content = _isPinned ? "Pinned" : "Pin";
        PinButton.Foreground = _isPinned
            ? (Brush)FindResource("TextPrimaryBrush")
            : (Brush)FindResource("TextSecondaryBrush");
    }

    private void OpenLangSettingsButton_Click(object sender, RoutedEventArgs e) =>
        WindowsOcrService.OpenWindowsLanguageSettings();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => SafeClose();

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            SafeClose();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!_isPinned && !_isClosed)
            Dispatcher.BeginInvoke(SafeClose);
    }
}
