namespace LiveTranslate.Core.Translation;

public sealed record TranslationResult(
    bool Success,
    string TranslatedText,
    string? DetectedSourceLanguage = null,
    string? ErrorMessage = null,
    bool FromCache = false);

public interface ITranslationProvider
{
    string Name { get; }

    Task<TranslationResult> TranslateAsync(
        string text,
        string sourceLang,
        string targetLang,
        CancellationToken cancellationToken = default);
}
