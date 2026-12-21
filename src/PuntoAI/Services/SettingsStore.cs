using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PuntoAI.Core.Ai;
using PuntoAI.Core.Settings;
using PuntoAI.Core.Spelling;

namespace PuntoAI.Services;

internal static class SettingsStore
{
    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PuntoAI");

    /// <summary>Папка настроек и лога: рядом с exe. Если туда нельзя писать (Program Files) — %AppData%\PuntoAI.</summary>
    public static string Dir { get; } = ResolveDir();

    private static string ResolveDir()
    {
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        return CanWrite(exeDir) ? exeDir : AppDataDir;
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string FilePath => Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(out bool existed)
    {
        var s = LoadCore(out existed);
        s.EnsureConnections();
        return s;
    }

    private static AppSettings LoadCore(out bool existed)
    {
        // Переезд со старого места (%AppData%\PuntoAI) — один раз.
        var legacy = Path.Combine(AppDataDir, "settings.json");
        if (!File.Exists(FilePath) && File.Exists(legacy) && !string.Equals(Dir, AppDataDir, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Copy(legacy, FilePath); } catch (Exception ex) { Log.Error("settings-migrate", ex); }
        }

        existed = File.Exists(FilePath);
        if (!existed) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Error("settings-load", ex);
            try { File.Copy(FilePath, FilePath + ".broken", overwrite: true); } catch { /* ignore */ }
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Json));
    }

    // --- API-ключ: хранится только в зашифрованном виде (DPAPI, привязка к учётной записи Windows) ---

    public static string GetApiKey(AppSettings s) => UnprotectKey(s.ApiKeyProtected);

    public static void SetApiKey(AppSettings s, string key) => s.ApiKeyProtected = ProtectKey(key);

    public static string ProtectKey(string key) =>
        string.IsNullOrWhiteSpace(key)
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));

    public static string UnprotectKey(string protectedKey)
    {
        if (string.IsNullOrEmpty(protectedKey)) return "";
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedKey), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            Log.Error("apikey-decrypt", ex);
            return "";
        }
    }

    public static LanguageToolOptions ToLanguageToolOptions(AppSettings s) => new()
    {
        Url = string.IsNullOrWhiteSpace(s.LanguageToolUrl) ? LanguageToolClient.PublicUrl : s.LanguageToolUrl.Trim(),
        Language = s.OnlineLanguage,
        ProxyUrl = s.ProxyUrl,
        TimeoutSeconds = s.TimeoutSeconds,
        IgnoredWords = s.IgnoredWords,
        IgnoredRules = s.LanguageToolIgnoredRules,
        SkipStyle = s.LanguageToolSkipStyle,
    };

    public static YandexSpellerOptions ToYandexSpellerOptions(AppSettings s) => new()
    {
        Language = s.OnlineLanguage,
        ProxyUrl = s.ProxyUrl,
        TimeoutSeconds = s.TimeoutSeconds,
        IgnoredWords = s.IgnoredWords,
    };

    public static LlmOptions ToLlmOptions(AppSettings s) => new()
    {
        BaseUrl = s.BaseUrl,
        ApiKey = GetApiKey(s),
        Model = s.Model,
        FallbackModels = s.FallbackModels,
        Temperature = s.Temperature,
        TimeoutSeconds = s.TimeoutSeconds,
        ProxyUrl = s.ProxyUrl,
        Mode = s.Mode,
        ExtraInstructions = s.ExtraInstructions,
        RaceModels = s.RaceModels,
        DisableReasoning = s.DisableReasoning,
    };
}
