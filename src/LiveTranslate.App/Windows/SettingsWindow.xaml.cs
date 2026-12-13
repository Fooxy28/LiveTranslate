using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Brush = System.Windows.Media.Brush;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Ocr;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Win32;

namespace LiveTranslate.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly WindowsOcrService _ocrService;

    public event Action? SettingsSaved;
    public event Action? RestartAsAdminRequested;

    public SettingsWindow(AppConfig config, ConfigService configService, WindowsOcrService ocrService)
    {
        InitializeComponent();
        _config = config;
        _configService = configService;
        _ocrService = ocrService;

        LoadUi();
        Loaded += async (_, _) => await LoadOcrLanguagesAsync();
    }

    private void LoadUi()
    {
        TypingSrcCombo.ItemsSource = LanguageCatalog.SourceLanguages;
        TypingTgtCombo.ItemsSource = LanguageCatalog.TargetLanguages;
        ScreenSrcCombo.ItemsSource = LanguageCatalog.SourceLanguages;
        ScreenTgtCombo.ItemsSource = LanguageCatalog.TargetLanguages;

        TypingSrcCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingSourceLang, allowAuto: true);
        TypingTgtCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingTargetLang, allowAuto: false);
        ScreenSrcCombo.SelectedItem = LanguageCatalog.FindByCode(_config.ScreenSourceLang, allowAuto: true);
        ScreenTgtCombo.SelectedItem = LanguageCatalog.FindByCode(_config.ScreenTargetLang, allowAuto: false);

        var options = new[]
        {
            new ProviderOption(TranslationProviderKind.GoogleFree, "Google Translate (Gratis, Tanpa API Key)"),
            new ProviderOption(TranslationProviderKind.DeepL, "DeepL API (Akurat & Natural)"),
            new ProviderOption(TranslationProviderKind.Gemini, "Gemini AI (Terbaik untuk Bahasa Gaul/Discord/Game)"),
            new ProviderOption(TranslationProviderKind.GoogleCloud, "Google Cloud Translate API")
        };
        ProviderCombo.ItemsSource = options;
        ProviderCombo.SelectedItem = options.FirstOrDefault(p => p.Kind == _config.Provider) ?? options[0];

        GeminiModelBox.Text = _config.GeminiModel;
        UnfilteredSlangCheck.IsChecked = _config.UnfilteredSlangMode;
        NormalizeSlangCheck.IsChecked = _config.NormalizeIndonesianSlang;
        LiveSyncCheck.IsChecked = _config.LiveSyncEnabled;
        AutoSendCheck.IsChecked = _config.AutoSendOnEnter;
        DebounceBox.Text = _config.DebounceMs.ToString();
        WatchIntervalBox.Text = _config.WatchIntervalMs.ToString();

        bool isElevated = ElevationHelper.IsCurrentProcessElevated();
        AdminStatusText.Text = isElevated ? "Status: Administrator Aktif ✓" : "Status: Mode Standar (Non-Admin)";
        AdminStatusText.Foreground = isElevated
            ? (Brush)FindResource("SuccessBrush")
            : (Brush)FindResource("TextSecondaryBrush");
        RestartAdminButton.Visibility = isElevated ? Visibility.Collapsed : Visibility.Visible;

        UpdateProviderFields();
    }

    private async Task LoadOcrLanguagesAsync()
    {
        var langs = await _ocrService.GetAvailableLanguagesAsync();
        var items = new List<OcrLanguageInfo> { new("auto", "Otomatis (Sesuai Bahasa Sumber)") };
        items.AddRange(langs);

        OcrLangCombo.ItemsSource = items;
        OcrLangCombo.SelectedItem = items.FirstOrDefault(l => l.LanguageTag.Equals(_config.OcrLanguageTag, StringComparison.OrdinalIgnoreCase))
            ?? items[0];
    }

    private void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        TestResultText.Visibility = Visibility.Collapsed;
        UpdateProviderFields();
    }

    private void UpdateProviderFields()
    {
        if (ProviderCombo.SelectedItem is not ProviderOption opt) return;

        bool needsKey = opt.Kind != TranslationProviderKind.GoogleFree;
        bool isGemini = opt.Kind == TranslationProviderKind.Gemini;
        ApiKeyPanel.Visibility = needsKey ? Visibility.Visible : Visibility.Collapsed;
        GeminiModelRow.Visibility = isGemini ? Visibility.Visible : Visibility.Collapsed;
        UnfilteredSlangCheck.Visibility = isGemini ? Visibility.Visible : Visibility.Collapsed;

        if (needsKey)
        {
            ApiKeyLabel.Text = $"{opt.Kind} API Key:";
            ApiKeyBox.Password = ConfigService.GetDecryptedApiKey(_config, opt.Kind);
        }
    }

    private async void TestProviderButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProviderCombo.SelectedItem is not ProviderOption opt) return;

        TestProviderButton.IsEnabled = false;
        TestResultText.Visibility = Visibility.Visible;
        TestResultText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        TestResultText.Text = "Menguji koneksi...";

        try
        {
            var tempConfig = new AppConfig
            {
                Provider = opt.Kind,
                GeminiModel = string.IsNullOrWhiteSpace(GeminiModelBox.Text) ? _config.GeminiModel : GeminiModelBox.Text.Trim(),
                UnfilteredSlangMode = UnfilteredSlangCheck.IsChecked == true,
                NormalizeIndonesianSlang = false
            };
            ConfigService.SetEncryptedApiKey(tempConfig, opt.Kind, ApiKeyBox.Password);

            using var testManager = new TranslationManager(tempConfig);
            var res = await testManager.TranslateAsync("Halo", "id", "en");
            if (res.Success)
            {
                TestResultText.Foreground = (Brush)FindResource("SuccessBrush");
                TestResultText.Text = $"Berhasil: \"Halo\" → \"{res.TranslatedText}\"";
            }
            else
            {
                TestResultText.Foreground = (Brush)FindResource("DangerBrush");
                TestResultText.Text = res.ErrorMessage ?? "Gagal terhubung ke provider.";
            }
        }
        catch (Exception ex)
        {
            TestResultText.Foreground = (Brush)FindResource("DangerBrush");
            TestResultText.Text = $"Error: {ex.Message}";
        }
        finally
        {
            TestProviderButton.IsEnabled = true;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (TypingSrcCombo.SelectedItem is LanguageOption ts) _config.TypingSourceLang = ts.Code;
        if (TypingTgtCombo.SelectedItem is LanguageOption tt) _config.TypingTargetLang = tt.Code;
        if (ScreenSrcCombo.SelectedItem is LanguageOption ss) _config.ScreenSourceLang = ss.Code;
        if (ScreenTgtCombo.SelectedItem is LanguageOption st) _config.ScreenTargetLang = st.Code;
        if (OcrLangCombo.SelectedItem is OcrLanguageInfo ocr) _config.OcrLanguageTag = ocr.LanguageTag;

        if (ProviderCombo.SelectedItem is ProviderOption provider)
        {
            _config.Provider = provider.Kind;
            if (provider.Kind != TranslationProviderKind.GoogleFree)
            {
                ConfigService.SetEncryptedApiKey(_config, provider.Kind, ApiKeyBox.Password);
            }
        }

        if (!string.IsNullOrWhiteSpace(GeminiModelBox.Text))
            _config.GeminiModel = GeminiModelBox.Text.Trim();

        _config.UnfilteredSlangMode = UnfilteredSlangCheck.IsChecked == true;
        _config.NormalizeIndonesianSlang = NormalizeSlangCheck.IsChecked == true;
        _config.LiveSyncEnabled = LiveSyncCheck.IsChecked == true;
        _config.AutoSendOnEnter = AutoSendCheck.IsChecked == true;

        if (int.TryParse(DebounceBox.Text, out int debounce))
            _config.DebounceMs = Math.Clamp(debounce, 150, 1500);

        if (int.TryParse(WatchIntervalBox.Text, out int interval))
            _config.WatchIntervalMs = Math.Clamp(interval, 500, 5000);

        _configService.Save(_config);
        SettingsSaved?.Invoke();
        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }

    private void OpenWinLangButton_Click(object sender, RoutedEventArgs e) => WindowsOcrService.OpenWindowsLanguageSettings();

    private void OpenGeminiKeyPage_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://aistudio.google.com/apikey",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void RestartAdminButton_Click(object sender, RoutedEventArgs e) => RestartAsAdminRequested?.Invoke();

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record ProviderOption(TranslationProviderKind Kind, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }
}
