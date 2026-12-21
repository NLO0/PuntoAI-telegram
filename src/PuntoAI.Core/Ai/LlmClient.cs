using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace PuntoAI.Core.Ai;

public sealed class LlmOptions
{
    public string BaseUrl { get; init; } = "";
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "";
    public string[] FallbackModels { get; init; } = [];
    public double Temperature { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public string ProxyUrl { get; init; } = "";
    public CorrectionMode Mode { get; init; } = CorrectionMode.WithGrammar;
    public string ExtraInstructions { get; init; } = "";
    /// <summary>Если моделей несколько — спрашивать их одновременно и взять первый нормальный ответ.</summary>
    public bool RaceModels { get; init; } = true;
    /// <summary>Для OpenRouter просить модель не «думать» (сильно быстрее на reasoning-моделях).</summary>
    public bool DisableReasoning { get; init; } = true;
}

public sealed record CorrectionResult(string Text, string Model);

public sealed class LlmException : Exception
{
    /// <summary>Повторять запрос (лимиты, 5xx, сеть).</summary>
    public bool Retryable { get; }
    /// <summary>Нет смысла пробовать другие модели (ключ неверный и т.п.).</summary>
    public bool Fatal { get; }
    public int Status { get; }

    public LlmException(string message, bool retryable = false, bool fatal = false, int status = 0) : base(message)
    {
        Retryable = retryable;
        Fatal = fatal;
        Status = status;
    }
}

/// <summary>Клиент для любого OpenAI-совместимого эндпоинта /chat/completions.</summary>
public sealed class LlmClient : IDisposable
{
    // Один HttpClient на прокси: соединение и TLS-рукопожатие переиспользуются между запросами.
    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new();

    private readonly LlmOptions _o;
    private readonly HttpClient _http;

    public LlmClient(LlmOptions options)
    {
        _o = options;
        _http = Clients.GetOrAdd(options.ProxyUrl?.Trim() ?? "", proxy =>
        {
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                ConnectTimeout = TimeSpan.FromSeconds(10),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            };
            if (proxy.Length > 0)
            {
                // Поддерживаются http://, https://, socks5://
                handler.Proxy = new WebProxy(proxy);
                handler.UseProxy = true;
            }
            return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        });
    }

    private bool UsesReasoningParam =>
        _o.DisableReasoning && _o.BaseUrl.Contains("openrouter.ai", StringComparison.OrdinalIgnoreCase);

    public async Task<CorrectionResult> CorrectAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_o.BaseUrl)) throw new LlmException("Не задан адрес API.", fatal: true);
        if (string.IsNullOrWhiteSpace(_o.Model)) throw new LlmException("Не задана модель.", fatal: true);

        var models = new List<string> { _o.Model.Trim() };
        models.AddRange(_o.FallbackModels.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()));
        models = models.Distinct().ToList();

        if (_o.RaceModels && models.Count > 1) return await RaceAsync(models, text, ct);

        LlmException? last = null;
        foreach (var model in models)
        {
            try { return await CorrectWithModelAsync(model, text, ct, attempts: 2); }
            catch (LlmException ex) when (ex.Fatal) { throw; }
            catch (LlmException ex) { last = ex; }
        }
        throw last ?? new LlmException("Не удалось получить ответ от модели.");
    }

    /// <summary>Параллельный запрос ко всем моделям: возвращается самый быстрый удачный ответ, остальные отменяются.</summary>
    private async Task<CorrectionResult> RaceAsync(List<string> models, string text, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tasks = models.Select(m => CorrectWithModelAsync(m, text, cts.Token, attempts: 1)).ToList();
        LlmException? last = null;

        while (tasks.Count > 0)
        {
            var done = await Task.WhenAny(tasks);
            tasks.Remove(done);
            try
            {
                var result = await done;
                cts.Cancel();
                return result;
            }
            catch (LlmException ex) when (ex.Fatal) { cts.Cancel(); throw; }
            catch (LlmException ex) { last = ex; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { last = new LlmException("Превышено время ожидания ответа.", retryable: true); }
            catch (HttpRequestException ex) { last = new LlmException("Сетевая ошибка: " + ex.Message, retryable: true); }
        }
        throw last ?? new LlmException("Не удалось получить ответ ни от одной модели.");
    }

    private async Task<CorrectionResult> CorrectWithModelAsync(string model, string text, CancellationToken ct, int attempts)
    {
        bool noReasoningParam = false;
        LlmException? last = null;

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                var raw = await SendAsync(model, text, noReasoningParam, ct);
                var clean = ResponseCleaner.Clean(raw, text);
                if (string.IsNullOrWhiteSpace(clean)) throw new LlmException("Модель вернула пустой ответ.", retryable: true);
                return new CorrectionResult(clean, model);
            }
            catch (LlmException ex) when (ex.Fatal)
            {
                throw;
            }
            catch (LlmException ex) when (ex.Status == 400 && UsesReasoningParam && !noReasoningParam)
            {
                // Модель не принимает параметр reasoning — повторяем без него (попытка не тратится).
                noReasoningParam = true;
                last = ex;
                attempt--;
                continue;
            }
            catch (LlmException ex)
            {
                last = ex;
                if (!ex.Retryable) break;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                last = new LlmException("Превышено время ожидания ответа.", retryable: true);
            }
            catch (HttpRequestException ex)
            {
                last = new LlmException("Сетевая ошибка: " + ex.Message, retryable: true);
            }
            if (attempt < attempts) await Task.Delay(600, ct);
        }
        throw last ?? new LlmException("Нет ответа от модели.");
    }

    private async Task<string> SendAsync(string model, string text, bool skipReasoningParam, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["temperature"] = _o.Temperature,
            // Ограничиваем длину ответа: исправленный текст не длиннее исходного, а «болтливые» модели не тянут время.
            ["max_tokens"] = Math.Min(4096, text.Length + 256),
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = PromptBuilder.System(_o.Mode, _o.ExtraInstructions) },
                new JsonObject { ["role"] = "user", ["content"] = PromptBuilder.User(text) },
            }
        };
        if (UsesReasoningParam && !skipReasoningParam)
            body["reasoning"] = new JsonObject { ["enabled"] = false };

        using var req = new HttpRequestMessage(HttpMethod.Post, _o.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(_o.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _o.ApiKey.Trim());
        req.Headers.TryAddWithoutValidation("X-Title", "PuntoAI");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _o.TimeoutSeconds)));

        using var resp = await _http.SendAsync(req, cts.Token);
        var json = await resp.Content.ReadAsStringAsync(cts.Token);
        if (!resp.IsSuccessStatusCode) throw MapError(resp.StatusCode, json);

        try
        {
            var node = JsonNode.Parse(json);
            var content = node?["choices"]?[0]?["message"]?["content"]?.ToString();
            if (content == null) throw new LlmException("В ответе API нет текста.", retryable: true);
            return content;
        }
        catch (System.Text.Json.JsonException)
        {
            throw new LlmException("API вернул не JSON (проверьте адрес API).", retryable: true);
        }
    }

    private static LlmException MapError(HttpStatusCode code, string json)
    {
        string detail = "";
        try
        {
            var root = JsonNode.Parse(json);
            // Gemini иногда отвечает массивом [{"error": {...}}], другие сервисы — объектом {"error": {...}}
            var err = (root is JsonArray arr && arr.Count > 0 ? arr[0] : root)?["error"];
            detail = err?["message"]?.ToString() ?? "";
        }
        catch { /* не JSON */ }
        if (detail.Length == 0) detail = json.Trim();
        if (detail.Length > 300) detail = detail[..300] + "…";
        string suffix = detail.Length > 0 ? $" ({detail})" : "";
        int status = (int)code;

        return status switch
        {
            401 or 403 => new LlmException($"Отказ в доступе ({status}): проверьте API-ключ и доступность сервиса из вашего региона{suffix}", fatal: true, status: status),
            402 => new LlmException($"Недостаточно средств/лимита на аккаунте{suffix}", fatal: true, status: status),
            429 => new LlmException($"Превышен лимит бесплатного тарифа{suffix}", retryable: true, status: status),
            >= 500 => new LlmException($"Ошибка сервера {status}{suffix}", retryable: true, status: status),
            _ => new LlmException($"Ошибка API {status}{suffix}", status: status),
        };
    }

    /// <summary>HttpClient общий для всех запросов, поэтому здесь ничего не освобождается.</summary>
    public void Dispose() { }
}
