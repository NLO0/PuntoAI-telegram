namespace PuntoAI;

/// <summary>Минимальный файловый лог. Текст пользователя в лог НЕ пишется.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception ex) => Write("ERROR", $"{context}: {ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Services.SettingsStore.Dir);
                var path = Path.Combine(Services.SettingsStore.Dir, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:s} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // логирование не должно ронять программу
        }
    }
}
