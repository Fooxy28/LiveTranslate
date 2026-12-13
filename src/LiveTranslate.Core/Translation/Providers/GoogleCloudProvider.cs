using System.Text;
using System.Text.Json;

namespace LiveTranslate.Core.Translation.Providers;

public sealed class GoogleCloudProvider : ITranslationProvider
{
    private readonly HttpClient _httpClient;
    private readonly Func<string> _apiKeyAccessor;

    public string Name => "Google Cloud Translate API";

    public GoogleCloudProvider(HttpClient httpClient, Func<string> apiKeyAccessor)
    {
        _httpClient = httpClient;
        _apiKeyAccessor = apiKeyAccessor;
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
            return new TranslationResult(false, string.Empty, ErrorMessage: "API key Google Cloud belum diisi di Pengaturan.");

        try
        {
            string endpoint = $"https://translation.googleapis.com/language/translate/v2?key={Uri.EscapeDataString(apiKey)}";
            var payload = new Dictionary<string, object>
            {
                ["q"] = text,
                ["target"] = targetLang,
                ["format"] = "text"
            };
            if (!string.IsNullOrWhiteSpace(sourceLang) && !sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                payload["source"] = sourceLang;
            }

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _httpClient.PostAsync(endpoint, content, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new TranslationResult(false, string.Empty, ErrorMessage: $"Google Cloud error (HTTP {(int)resp.StatusCode}).");

            string body = await resp.Content.ReadAsStringAsync(cancellationToken);
            return ParseResponse(body);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new TranslationResult(false, string.Empty, ErrorMessage: $"Google Cloud error: {ex.Message}");
        }
    }

    public static TranslationResult ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var data) &&
            data.TryGetProperty("translations", out var translations) &&
            translations.GetArrayLength() > 0)
        {
            var first = translations[0];
            string translated = first.TryGetProperty("translatedText", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            string? detected = first.TryGetProperty("detectedSourceLanguage", out var d) ? d.GetString() : null;
            return new TranslationResult(true, translated, DetectedSourceLanguage: detected);
        }

        return new TranslationResult(false, string.Empty, ErrorMessage: "Respons Google Cloud kosong.");
    }
}
