using System.Text;
using System.Text.Json;

namespace LiveTranslate.Core.Translation.Providers;

public sealed class GeminiProvider : ITranslationProvider
{
    private readonly HttpClient _httpClient;
    private readonly Func<string> _apiKeyAccessor;
    private readonly Func<string> _modelAccessor;
    private readonly Func<bool> _unfilteredSlangAccessor;

    public string Name => "Gemini AI (Bahasa Gaul & Natural)";

    public GeminiProvider(
        HttpClient httpClient,
        Func<string> apiKeyAccessor,
        Func<string> modelAccessor,
        Func<bool>? unfilteredSlangAccessor = null)
    {
        _httpClient = httpClient;
        _apiKeyAccessor = apiKeyAccessor;
        _modelAccessor = modelAccessor;
        _unfilteredSlangAccessor = unfilteredSlangAccessor ?? (() => true);
    }

    public async Task<TranslationResult> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new TranslationResult(true, string.Empty);

        string apiKey = _apiKeyAccessor();
        if (string.IsNullOrWhiteSpace(apiKey))
            return new TranslationResult(false, string.Empty, ErrorMessage: "API key Gemini belum diisi di Pengaturan.");

        try
        {
            string model = string.IsNullOrWhiteSpace(_modelAccessor()) ? "gemini-2.0-flash" : _modelAccessor().Trim();
            string endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent?key={Uri.EscapeDataString(apiKey)}";

            string prompt = BuildPrompt(text, sourceLang, targetLang, _unfilteredSlangAccessor());

            var payload = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = prompt } } }
                },
                generationConfig = new
                {
                    temperature = _unfilteredSlangAccessor() ? 0.35 : 0.15
                },
                safetySettings = new[]
                {
                    new { category = "HARM_CATEGORY_HARASSMENT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HATE_SPEECH", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_SEXUALLY_EXPLICIT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", threshold = "BLOCK_NONE" }
                }
            };

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _httpClient.PostAsync(endpoint, content, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new TranslationResult(false, string.Empty, ErrorMessage: $"Gemini API error (HTTP {(int)resp.StatusCode}). Periksa API key atau kuota.");

            string body = await resp.Content.ReadAsStringAsync(cancellationToken);
            return ParseResponse(body);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new TranslationResult(false, string.Empty, ErrorMessage: $"Gemini error: {ex.Message}");
        }
    }

    public static string BuildPrompt(string text, string sourceLang, string targetLang, bool unfilteredSlang)
    {
        string srcName = sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? "the detected language"
            : LanguageCatalog.GetDisplayName(sourceLang);
        string tgtName = LanguageCatalog.GetDisplayName(targetLang);

        if (unfilteredSlang)
        {
            string extraLangHint = targetLang.Equals("tl", StringComparison.OrdinalIgnoreCase)
                ? " For Tagalog/Filipino, use natural everyday spoken Filipino/Taglish as real friends/gamers actually talk (avoid stiff textbook Tagalog)."
                : string.Empty;

            return
                $"You are a faithful, uncensored real-time chat translator. Translate the user's message from {srcName} to {tgtName}.{extraLangHint} " +
                "Translate slang, idioms, internet/gaming banter, sarcasm, and casual expressions into the most natural equivalent in the target language. " +
                "DO NOT censor, soften, sanitize, or make polite any profanity, swear words, or blunt phrasing — preserve the exact raw tone, emotion, and intensity of the original text. " +
                "Preserve line breaks exactly. Output ONLY the translated text with no quotes, no commentary, and no markdown.\n\n" +
                text;
        }

        return
            $"Translate the following text accurately from {srcName} to {tgtName}. Preserve line breaks. " +
            "Output ONLY the translated text with no quotes, no explanation, and no markdown.\n\n" +
            text;
    }

    public static TranslationResult ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
        {
            var first = candidates[0];
            if (first.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.GetArrayLength() > 0 &&
                parts[0].TryGetProperty("text", out var textProp))
            {
                return new TranslationResult(true, (textProp.GetString() ?? string.Empty).Trim());
            }
        }

        return new TranslationResult(false, string.Empty, ErrorMessage: "Respons Gemini kosong atau diblokir.");
    }
}
