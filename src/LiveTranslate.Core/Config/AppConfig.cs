namespace LiveTranslate.Core.Config;

public enum TranslationProviderKind
{
    GoogleFree,
    DeepL,
    Gemini,
    GoogleCloud
}

public sealed class AppConfig
{
    public string TypingSourceLang { get; set; } = "id";
    public string TypingTargetLang { get; set; } = "en";

    public string ScreenSourceLang { get; set; } = "en";
    public string ScreenTargetLang { get; set; } = "id";
    public string OcrLanguageTag { get; set; } = "auto";

    public bool LiveSyncEnabled { get; set; } = true;
    public bool AutoSendOnEnter { get; set; } = false;
    public int DebounceMs { get; set; } = 480;
    public double? BarLeft { get; set; }
    public double? BarTop { get; set; }

    public int WatchIntervalMs { get; set; } = 1200;
    public double WatchOverlayOpacity { get; set; } = 0.88;
    public double OverlayFontSize { get; set; } = 14.5;

    public string HotkeyTranslateBar { get; set; } = "Alt+T";
    public string HotkeySnip { get; set; } = "Alt+S";
    public string HotkeyAutoWatch { get; set; } = "Alt+W";
    public string HotkeyToggleWatchEdit { get; set; } = "Alt+E";

    // API keys are stored encrypted via Windows DPAPI.
    public TranslationProviderKind Provider { get; set; } = TranslationProviderKind.GoogleFree;
    public string GeminiModel { get; set; } = "gemini-2.0-flash";
    public bool UnfilteredSlangMode { get; set; } = true;
    public bool NormalizeIndonesianSlang { get; set; } = true;
    public string EncryptedDeepLApiKey { get; set; } = string.Empty;
    public string EncryptedGeminiApiKey { get; set; } = string.Empty;
    public string EncryptedGoogleCloudApiKey { get; set; } = string.Empty;
}
