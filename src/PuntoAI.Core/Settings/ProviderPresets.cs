namespace PuntoAI.Core.Settings;

public sealed record ProviderPreset(string Name, string BaseUrl, string Model, bool NeedsKey, string Hint, string[]? Fallbacks = null)
{
    public string[] FallbackList => Fallbacks ?? [];
}

/// <summary>
/// Готовые профили. Названия моделей и условия бесплатных тарифов меняются —
/// если запрос не проходит, проверьте актуальные данные на сайте провайдера.
/// </summary>
public static class ProviderPresets
{
    public const string CustomName = "Свой (OpenAI-совместимый)";

    public static readonly ProviderPreset[] All =
    {
        new("OpenRouter", "https://openrouter.ai/api/v1", "google/gemma-4-26b-a4b-it:free", true,
            "Бесплатный ключ: openrouter.ai/keys. Бесплатные модели бывают перегружены, поэтому по умолчанию запрашиваются сразу несколько " +
            "и берётся самый быстрый ответ. Модели «с рассуждением» (Nemotron и т.п.) для правки текста медленные — не берите их. " +
            "Актуальный список: openrouter.ai/collections/free-models. На бесплатных моделях промпты могут логироваться провайдером.",
            new[] { "google/gemma-4-31b-it:free", "baidu/ernie-5.5-flash-preview:free" }),
        new("Groq", "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", true,
            "Бесплатный тариф с лимитами. Ключ: console.groq.com/keys. Доступность зависит от региона."),
        new("Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-2.5-flash", true,
            "Бесплатный ключ: aistudio.google.com/apikey. Доступность зависит от региона."),
        new("Ollama (локально)", "http://localhost:11434/v1", "qwen2.5:7b", false,
            "Всё работает на вашем ПК, текст никуда не отправляется. Нужен установленный Ollama и скачанная модель."),
        new(CustomName, "", "", false, "Любой сервер с OpenAI-совместимым /chat/completions."),
    };

    public static ProviderPreset Default => All[0];

    public static ProviderPreset? Find(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}
