using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LiveTranslate.Core.Translation.Providers;

public sealed class DeepLProvider : ITranslationProvider
{
    private readonly HttpClient _httpClient;
    private readonly Func<string> _apiKeyAccessor;

    public string Name => "DeepL API";

    public DeepLProvider(HttpClient httpClient, Func<string> apiKeyAccessor)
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
            return new TranslationResult(false, string.Empty, ErrorMessage: "API key DeepL belum diisi di Pengaturan.");

        try
        {
            bool isFreeKey = apiKey.EndsWith(":fx", StringComparison.OrdinalIgnoreCase);
            string endpoint = isFreeKey
                ? "https://api-free.deepl.com/v2/translate"
                : "https://api.deepl.com/v2/translate";

            var payload = new Dictionary<string, object>
            {
                ["text"] = new[] { text },
                ["target_lang"] = NormalizeDeepLCode(targetLang, isTarget: true)
            };

            if (!string.IsNullOrWhiteSpace(sourceLang) && !sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                payload["source_lang"] = NormalizeDeepLCode(sourceLang, isTarget: false);
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", apiKey);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
                return new TranslationResult(false, string.Empty, ErrorMessage: $"DeepL API error (HTTP {(int)resp.StatusCode}). Periksa API key atau bahasa target.");

            string body = await resp.Content.ReadAsStringAsync(cancellationToken);
            return ParseResponse(body);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new TranslationResult(false, string.Empty, ErrorMessage: $"DeepL error: {ex.Message}");
        }
    }

    public static TranslationResult ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("translations", out var arr) && arr.GetArrayLength() > 0)
        {
            var first = arr[0];
            string translated = first.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty;
            string? detected = first.TryGetProperty("detected_source_language", out var d) ? d.GetString()?.ToLowerInvariant() : null;
            return new TranslationResult(true, translated, DetectedSourceLanguage: detected);
        }

        return new TranslationResult(false, string.Empty, ErrorMessage: "Respons DeepL kosong.");
    }

    private static string NormalizeDeepLCode(string code, bool isTarget)
    {
        string upper = code.Trim().ToUpperInvariant();
        if (upper.StartsWith("ZH")) return "ZH";
        if (isTarget && upper == "EN") return "EN-US";
        if (isTarget && upper == "PT") return "PT-BR";
        int dash = upper.IndexOf('-');
        return !isTarget && dash > 0 ? upper[..dash] : upper;
    }
}
