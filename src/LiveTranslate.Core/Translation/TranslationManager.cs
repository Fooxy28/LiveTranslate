using LiveTranslate.Core.Config;
using LiveTranslate.Core.Translation.Providers;

namespace LiveTranslate.Core.Translation;

public sealed class TranslationManager : IDisposable
{
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly LruCache<string, TranslationResult> _cache;
    private readonly Dictionary<TranslationProviderKind, ITranslationProvider> _providers;
    private AppConfig _config;

    public TranslationManager(AppConfig config, HttpClient? httpClient = null, int cacheCapacity = 300)
    {
        _config = config;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _cache = new LruCache<string, TranslationResult>(cacheCapacity);

        _providers = new Dictionary<TranslationProviderKind, ITranslationProvider>
        {
            [TranslationProviderKind.GoogleFree] = new GoogleFreeProvider(_httpClient),
            [TranslationProviderKind.DeepL] = new DeepLProvider(_httpClient, () => ConfigService.GetDecryptedApiKey(_config, TranslationProviderKind.DeepL)),
            [TranslationProviderKind.Gemini] = new GeminiProvider(_httpClient, () => ConfigService.GetDecryptedApiKey(_config, TranslationProviderKind.Gemini), () => _config.GeminiModel, () => _config.UnfilteredSlangMode),
            [TranslationProviderKind.GoogleCloud] = new GoogleCloudProvider(_httpClient, () => ConfigService.GetDecryptedApiKey(_config, TranslationProviderKind.GoogleCloud))
        };
    }

    public TranslationManager(ITranslationProvider customProvider, AppConfig? config = null, int cacheCapacity = 300)
    {
        _config = config ?? new AppConfig();
        _ownsHttpClient = false;
        _httpClient = null;
        _cache = new LruCache<string, TranslationResult>(cacheCapacity);
        _providers = new Dictionary<TranslationProviderKind, ITranslationProvider>
        {
            [_config.Provider] = customProvider
        };
    }

    public void UpdateConfig(AppConfig config)
    {
        _config = config;
        _cache.Clear();
    }

    public async Task<TranslationResult> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        string trimmed = text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
            return new TranslationResult(true, string.Empty);

        if (!sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase) &&
            sourceLang.Equals(targetLang, StringComparison.OrdinalIgnoreCase))
        {
            return new TranslationResult(true, trimmed, DetectedSourceLanguage: sourceLang, FromCache: true);
        }

        string textToTranslate = trimmed;
        IReadOnlyList<string> shieldedReplacements = [];
        if (_config.NormalizeIndonesianSlang &&
            _config.Provider != TranslationProviderKind.Gemini &&
            sourceLang.Equals("id", StringComparison.OrdinalIgnoreCase))
        {
            var shielded = IndonesianSlangNormalizer.PrepareWithShield(trimmed, targetLang);
            textToTranslate = shielded.TextForMt;
            shieldedReplacements = shielded.Replacements;
        }

        string cacheKey = $"{_config.Provider}|{sourceLang}|{targetLang}|{trimmed}";
        if (_cache.TryGet(cacheKey, out var cached))
            return cached with { FromCache = true };

        var provider = _providers[_config.Provider];
        var result = await provider.TranslateAsync(textToTranslate, sourceLang, targetLang, cancellationToken);
        if (result.Success && !string.IsNullOrEmpty(result.TranslatedText))
        {
            if (shieldedReplacements.Count > 0)
            {
                string restored = IndonesianSlangNormalizer.RestoreShield(result.TranslatedText, shieldedReplacements);
                result = result with { TranslatedText = restored };
            }
            _cache.Set(cacheKey, result);
        }

        return result;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient?.Dispose();
    }
}
