using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveTranslate.Core.Config;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ConfigPath { get; }

    public ConfigService(string? customConfigPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customConfigPath))
        {
            ConfigPath = customConfigPath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            ConfigPath = Path.Combine(appData, "LiveTranslate", "config.json");
        }
    }

    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return new AppConfig();

            string json = File.ReadAllText(ConfigPath);
            return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
        }
        catch
        {
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        string? dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = ConfigPath + ".tmp";
        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigPath, overwrite: true);
    }

    public static string GetDecryptedApiKey(AppConfig config, TranslationProviderKind kind) => kind switch
    {
        TranslationProviderKind.DeepL => DpapiSecretHelper.Unprotect(config.EncryptedDeepLApiKey),
        TranslationProviderKind.Gemini => DpapiSecretHelper.Unprotect(config.EncryptedGeminiApiKey),
        TranslationProviderKind.GoogleCloud => DpapiSecretHelper.Unprotect(config.EncryptedGoogleCloudApiKey),
        _ => string.Empty
    };

    public static void SetEncryptedApiKey(AppConfig config, TranslationProviderKind kind, string? plainKey)
    {
        string protectedKey = string.IsNullOrWhiteSpace(plainKey) ? string.Empty : DpapiSecretHelper.Protect(plainKey.Trim());
        switch (kind)
        {
            case TranslationProviderKind.DeepL:
                config.EncryptedDeepLApiKey = protectedKey;
                break;
            case TranslationProviderKind.Gemini:
                config.EncryptedGeminiApiKey = protectedKey;
                break;
            case TranslationProviderKind.GoogleCloud:
                config.EncryptedGoogleCloudApiKey = protectedKey;
                break;
        }
    }
}
