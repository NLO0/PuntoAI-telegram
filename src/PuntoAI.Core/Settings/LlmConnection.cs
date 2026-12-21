namespace PuntoAI.Core.Settings;

/// <summary>Сохранённое подключение к модели: сервис, адрес, ключ (зашифрован), модель, прокси и т.д.</summary>
public sealed class LlmConnection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Provider { get; set; } = ProviderPresets.CustomName;
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string[] FallbackModels { get; set; } = [];
    /// <summary>API-ключ, зашифрованный DPAPI (base64).</summary>
    public string ApiKeyProtected { get; set; } = "";
    public string ProxyUrl { get; set; } = "";
    public bool RaceModels { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 25;

    public LlmConnection Clone()
    {
        var c = (LlmConnection)MemberwiseClone();
        c.FallbackModels = (string[])FallbackModels.Clone();
        return c;
    }
}
