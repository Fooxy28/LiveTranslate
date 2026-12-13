namespace LiveTranslate.Core.Translation;

public sealed record LanguageOption(string Code, string DisplayName, string? OcrPrefix = null)
{
    public override string ToString() => DisplayName;
}

public static class LanguageCatalog
{
    public static readonly IReadOnlyList<LanguageOption> SourceLanguages =
    [
        new("auto", "Deteksi Otomatis"),
        new("id", "Indonesia", "id"),
        new("en", "English", "en"),
        new("ja", "日本語 (Japanese)", "ja"),
        new("ko", "한국어 (Korean)", "ko"),
        new("zh-CN", "中文 简体 (Chinese)", "zh-Hans"),
        new("zh-TW", "中文 繁體 (Traditional)", "zh-Hant"),
        new("es", "Español (Spanish)", "es"),
        new("fr", "Français (French)", "fr"),
        new("de", "Deutsch (German)", "de"),
        new("ru", "Русский (Russian)", "ru"),
        new("ar", "العربية (Arabic)", "ar"),
        new("th", "ไทย (Thai)", "th"),
        new("vi", "Tiếng Việt (Vietnamese)", "vi"),
        new("ms", "Bahasa Melayu (Malay)", "ms"),
        new("tl", "Tagalog (Filipino)", "tl"),
        new("pt", "Português (Portuguese)", "pt"),
        new("it", "Italiano (Italian)", "it"),
        new("nl", "Nederlands (Dutch)", "nl"),
        new("hi", "हिन्दी (Hindi)", "hi")
    ];

    public static readonly IReadOnlyList<LanguageOption> TargetLanguages =
        SourceLanguages.Where(l => l.Code != "auto").ToList();

    public static LanguageOption FindByCode(string code, bool allowAuto = true)
    {
        var list = allowAuto ? SourceLanguages : TargetLanguages;
        return list.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
            ?? list[0];
    }

    public static string GetDisplayName(string code) => FindByCode(code, allowAuto: true).DisplayName;

    public static string ResolveOcrLanguageTag(
        string sourceLang,
        string configuredOcrTag,
        IReadOnlyList<string>? availableTags = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredOcrTag) &&
            !configuredOcrTag.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return configuredOcrTag;
        }

        if (string.IsNullOrWhiteSpace(sourceLang) ||
            sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            return "auto";
        }

        string? prefix = FindByCode(sourceLang, allowAuto: true).OcrPrefix;
        if (string.IsNullOrWhiteSpace(prefix) || availableTags is null || availableTags.Count == 0)
            return "auto";

        string? exact = availableTags.FirstOrDefault(t => t.Equals(prefix, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        string? prefixed = availableTags.FirstOrDefault(t =>
            t.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase));
        return prefixed ?? "auto";
    }
}
