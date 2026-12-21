using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PuntoAI.Core.Clipboard;

namespace PuntoAI.Services;

/// <summary>
/// Хранение истории буфера обмена и шаблонов.
/// История и изображения шифруются DPAPI (привязка к учётной записи Windows), шаблоны — обычный JSON рядом с exe.
/// </summary>
internal static class ClipStore
{
    private static string HistoryPath => Path.Combine(SettingsStore.Dir, "clipboard-history.dat");
    private static string ImagesDir => Path.Combine(SettingsStore.Dir, "clip-images");
    private static string TemplatesPath => Path.Combine(SettingsStore.Dir, "templates.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // ---------------------------------------------------------------- история

    public static List<ClipItem> LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryPath)) return new List<ClipItem>();
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(HistoryPath), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<List<ClipItem>>(plain, Json) ?? new List<ClipItem>();
        }
        catch (Exception ex)
        {
            Log.Error("clip-history-load", ex);
            return new List<ClipItem>();
        }
    }

    public static void SaveHistory(IEnumerable<ClipItem> items)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            var json = JsonSerializer.SerializeToUtf8Bytes(items.ToList(), Json);
            File.WriteAllBytes(HistoryPath, ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex)
        {
            Log.Error("clip-history-save", ex);
        }
    }

    public static void DeleteHistoryFile()
    {
        try { if (File.Exists(HistoryPath)) File.Delete(HistoryPath); } catch { /* ignore */ }
    }

    // ---------------------------------------------------------------- изображения

    /// <summary>Сохраняет изображение (PNG, зашифрованный). Возвращает хэш и имя файла.</summary>
    public static (string Hash, string File) SaveImage(Image image)
    {
        using var ms = new MemoryStream();
        image.Save(ms, ImageFormat.Png);
        var png = ms.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(png))[..32].ToLowerInvariant();
        var fileName = hash + ".dat";

        Directory.CreateDirectory(ImagesDir);
        var path = Path.Combine(ImagesDir, fileName);
        if (!File.Exists(path))
            File.WriteAllBytes(path, ProtectedData.Protect(png, null, DataProtectionScope.CurrentUser));
        return (hash, fileName);
    }

    public static Image? LoadImage(string fileName)
    {
        try
        {
            var path = Path.Combine(ImagesDir, fileName);
            if (!File.Exists(path)) return null;
            var png = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            using var ms = new MemoryStream(png);
            using var tmp = Image.FromStream(ms);
            return new Bitmap(tmp); // копия, чтобы не держать поток открытым
        }
        catch (Exception ex)
        {
            Log.Error("clip-image-load", ex);
            return null;
        }
    }

    public static void DeleteImage(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return;
        try
        {
            var path = Path.Combine(ImagesDir, fileName);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* ignore */ }
    }

    public static void DeleteAllImages()
    {
        try { if (Directory.Exists(ImagesDir)) Directory.Delete(ImagesDir, recursive: true); } catch { /* ignore */ }
    }

    // ---------------------------------------------------------------- шаблоны

    public static List<ClipTemplate> LoadTemplates()
    {
        try
        {
            if (!File.Exists(TemplatesPath)) return new List<ClipTemplate>();
            return JsonSerializer.Deserialize<List<ClipTemplate>>(File.ReadAllText(TemplatesPath, Encoding.UTF8), Json)
                   ?? new List<ClipTemplate>();
        }
        catch (Exception ex)
        {
            Log.Error("templates-load", ex);
            return new List<ClipTemplate>();
        }
    }

    public static void SaveTemplates(IEnumerable<ClipTemplate> templates)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            File.WriteAllText(TemplatesPath, JsonSerializer.Serialize(templates.ToList(), Json), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Log.Error("templates-save", ex);
        }
    }
}
