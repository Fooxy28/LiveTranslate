using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace LiveTranslate.Core.Translation.Providers;

/// <summary>
/// Free no-API-key translator prioritizing authentic Google Translate / Gboard endpoints
/// with per-endpoint 429 cooldown and automatic fallback:
/// clients5 (dict-chrome-ex) -> Google Android/Gboard (client=at) -> clients5 single -> MyMemory.
/// </summary>
public sealed class GoogleFreeProvider : ITranslationProvider
{
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _cooldownUntil = new();
    private static readonly TimeSpan RateLimitCooldown = TimeSpan.FromSeconds(60);

    public string Name => "Google Translate (Gratis / Gboard Engine)";

    public GoogleFreeProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<TranslationResult> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new TranslationResult(true, string.Empty);

        string sl = string.IsNullOrWhiteSpace(sourceLang) ? "auto" : sourceLang;
        string? lastError = null;
        bool sawRateLimit = false;

        var endpoints = new (string Id, Func<CancellationToken, Task<EndpointAttempt>> Call)[]
        {
            ("clients5_t", ct => CallClients5TAsync(text, sl, targetLang, ct)),
            ("google_at", ct => CallGoogleAtAsync(text, sl, targetLang, ct)),
            ("clients5_single", ct => CallClients5SingleAsync(text, sl, targetLang, ct)),
            ("mymemory", ct => CallMyMemoryAsync(text, sl, targetLang, ct))
        };

        foreach (var (id, call) in endpoints)
        {
            if (IsInCooldown(id))
            {
                sawRateLimit = true;
                continue;
            }

            var attempt = await call(cancellationToken);
            if (attempt.Result.Success)
                return attempt.Result;

            if (attempt.IsRateLimited)
            {
                _cooldownUntil[id] = DateTimeOffset.UtcNow.Add(RateLimitCooldown);
                sawRateLimit = true;
            }

            lastError = attempt.Result.ErrorMessage;
        }

        if (sawRateLimit)
            return new TranslationResult(false, string.Empty, ErrorMessage: "Semua endpoint gratis sedang dibatasi sementara. Tunggu ~1 menit atau tambah API key (DeepL/Gemini) di Pengaturan.");

        return new TranslationResult(false, string.Empty, ErrorMessage: lastError ?? "Gagal menerjemahkan. Cek koneksi internet.");
    }

    private bool IsInCooldown(string id) =>
        _cooldownUntil.TryGetValue(id, out var until) && until > DateTimeOffset.UtcNow;

    private Task<EndpointAttempt> CallClients5TAsync(string text, string sl, string tl, CancellationToken ct)
    {
        string url = $"https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&q={Uri.EscapeDataString(text)}";
        return ExecuteGetAsync(url, ParseClients5Response, ct);
    }

    private Task<EndpointAttempt> CallGoogleAtAsync(string text, string sl, string tl, CancellationToken ct)
    {
        string url = $"https://translate.googleapis.com/translate_a/single?client=at&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&dt=t&q={Uri.EscapeDataString(text)}";
        return ExecuteGetAsync(url, ParseResponse, ct);
    }

    private Task<EndpointAttempt> CallClients5SingleAsync(string text, string sl, string tl, CancellationToken ct)
    {
        string url = $"https://clients5.google.com/translate_a/single?dj=1&dt=t&client=dict-chrome-ex&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&q={Uri.EscapeDataString(text)}";
        return ExecuteGetAsync(url, ParseClients5SingleResponse, ct);
    }

    private Task<EndpointAttempt> CallMyMemoryAsync(string text, string sl, string tl, CancellationToken ct)
    {
        string src = sl.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "autodetect" : sl;
        string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={Uri.EscapeDataString(src)}|{Uri.EscapeDataString(tl)}";
        return ExecuteGetAsync(url, ParseMyMemoryResponse, ct);
    }

    private async Task<EndpointAttempt> ExecuteGetAsync(string url, Func<string, TranslationResult> parser, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");

            using var resp = await _httpClient.SendAsync(req, ct);
            if ((int)resp.StatusCode == 429)
                return new EndpointAttempt(new TranslationResult(false, string.Empty, ErrorMessage: "Terkena rate-limit (HTTP 429)."), IsRateLimited: true);

            if (!resp.IsSuccessStatusCode)
                return new EndpointAttempt(new TranslationResult(false, string.Empty, ErrorMessage: $"HTTP {(int)resp.StatusCode}."), IsRateLimited: false);

            string body = await resp.Content.ReadAsStringAsync(ct);
            var parsed = parser(body);
            bool quotaHit = !parsed.Success && (parsed.ErrorMessage?.Contains("rate-limit", StringComparison.OrdinalIgnoreCase) == true);
            return new EndpointAttempt(parsed, quotaHit);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            return new EndpointAttempt(new TranslationResult(false, string.Empty, ErrorMessage: "Tidak dapat terhubung ke server translasi. Cek koneksi internet."), false);
        }
        catch (Exception ex)
        {
            return new EndpointAttempt(new TranslationResult(false, string.Empty, ErrorMessage: ex.Message), false);
        }
    }

    /// <summary>Parses Google single (/translate_a/single?client=at or gtx) JSON response.</summary>
    public static TranslationResult ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return new TranslationResult(false, string.Empty, ErrorMessage: "Format respons Google Translate tidak dikenali.");

        var sb = new StringBuilder();
        var segments = root[0];
        if (segments.ValueKind == JsonValueKind.Array)
        {
            foreach (var seg in segments.EnumerateArray())
            {
                if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                    sb.Append(seg[0].GetString());
            }
        }

        string? detected = null;
        if (root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String)
            detected = root[2].GetString();

        return new TranslationResult(true, sb.ToString(), DetectedSourceLanguage: detected);
    }

    /// <summary>Parses Google clients5 (/translate_a/t?client=dict-chrome-ex) JSON response.</summary>
    public static TranslationResult ParseClients5Response(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return new TranslationResult(false, string.Empty, ErrorMessage: "Respons clients5 kosong.");

        var sb = new StringBuilder();
        string? detected = null;

        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                sb.Append(item.GetString());
            }
            else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0)
            {
                if (item[0].ValueKind == JsonValueKind.String)
                    sb.Append(item[0].GetString());
                if (detected is null && item.GetArrayLength() > 1 && item[1].ValueKind == JsonValueKind.String)
                    detected = item[1].GetString();
            }
        }

        string translated = sb.ToString();
        return string.IsNullOrEmpty(translated)
            ? new TranslationResult(false, string.Empty, ErrorMessage: "Respons clients5 tidak berisi teks.")
            : new TranslationResult(true, translated, DetectedSourceLanguage: detected);
    }

    /// <summary>Parses Google clients5 (/translate_a/single?dj=1) JSON response.</summary>
    public static TranslationResult ParseClients5SingleResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("sentences", out var sentences) || sentences.ValueKind != JsonValueKind.Array)
            return new TranslationResult(false, string.Empty, ErrorMessage: "Respons clients5 single kosong.");

        var sb = new StringBuilder();
        foreach (var s in sentences.EnumerateArray())
        {
            if (s.TryGetProperty("trans", out var trans) && trans.ValueKind == JsonValueKind.String)
                sb.Append(trans.GetString());
        }

        string? detected = root.TryGetProperty("src", out var src) && src.ValueKind == JsonValueKind.String
            ? src.GetString()
            : null;

        string translated = sb.ToString();
        return string.IsNullOrEmpty(translated)
            ? new TranslationResult(false, string.Empty, ErrorMessage: "Respons clients5 single tidak berisi teks.")
            : new TranslationResult(true, translated, DetectedSourceLanguage: detected);
    }

    /// <summary>Parses MyMemory free API (/get) JSON response.</summary>
    public static TranslationResult ParseMyMemoryResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("quotaFinished", out var qf) && qf.ValueKind == JsonValueKind.True)
            return new TranslationResult(false, string.Empty, ErrorMessage: "MyMemory rate-limit tercapai.");

        if (root.TryGetProperty("responseStatus", out var status) && status.ValueKind == JsonValueKind.Number && status.GetInt32() == 429)
            return new TranslationResult(false, string.Empty, ErrorMessage: "MyMemory rate-limit (429).");

        if (root.TryGetProperty("responseData", out var data) &&
            data.TryGetProperty("translatedText", out var translatedProp) &&
            translatedProp.ValueKind == JsonValueKind.String)
        {
            string translated = translatedProp.GetString() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(translated))
                return new TranslationResult(true, translated);
        }

        return new TranslationResult(false, string.Empty, ErrorMessage: "Respons MyMemory kosong.");
    }

    private readonly record struct EndpointAttempt(TranslationResult Result, bool IsRateLimited);
}
