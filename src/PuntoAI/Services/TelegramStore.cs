using System.Security.Cryptography;
using System.Text.Json;
using PuntoAI.Core.Spelling;

namespace PuntoAI.Services;

/// <summary>Данные Telegram: %LocalAppData%\PuntoAI\telegram.json, секреты зашифрованы DPAPI.</summary>
internal sealed class TelegramStore
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PuntoAI");
    private static string FilePath => Path.Combine(Root, "telegram.json");

    public int ApiId { get; set; }
    public string ApiHashProtected { get; set; } = "";
    public string ProxyProtected { get; set; } = "";
    public string KeyProtected { get; set; } = "";

    public static TelegramStore Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<TelegramStore>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) { Log.Error("telegram-load", ex); }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }

    public TelegramConfig ToConfig()
    {
        if (KeyProtected.Length == 0)
        {
            KeyProtected = SettingsStore.ProtectKey(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            Save();
        }
        return new(ApiId, SettingsStore.UnprotectKey(ApiHashProtected), SettingsStore.UnprotectKey(ProxyProtected),
            Path.Combine(Root, "tdlib"), Convert.FromBase64String(SettingsStore.UnprotectKey(KeyProtected)));
    }
}
