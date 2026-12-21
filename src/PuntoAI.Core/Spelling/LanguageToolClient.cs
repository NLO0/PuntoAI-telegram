using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PuntoAI.Core.Spelling;

public sealed class LanguageToolOptions
{
    /// <summary>Адрес эндпоинта /v2/check. По умолчанию — публичный API; можно указать свой сервер (http://localhost:8081/v2/check).</summary>
    public string Url { get; init; } = LanguageToolClient.PublicUrl;
    /// <summary>"auto" — язык определяется по буквам текста (ru-RU / uk-UA / en-US), либо код языка LanguageTool.</summary>
    public string Language { get; init; } = "auto";
    public string ProxyUrl { get; init; } = "";
    public int TimeoutSeconds { get; init; } = 20;
    /// <summary>Слова, которые не исправляем (аббревиатуры, имена).</summary>
    public string[] IgnoredWords { get; init; } = [];
    /// <summary>Идентификаторы правил LanguageTool, которые нужно игнорировать.</summary>
    public string[] IgnoredRules { get; init; } = [];
    /// <summary>Не применять стилистические подсказки (стиль, повторы, канцелярит) — нужны только ошибки.</summary>
    public bool SkipStyle { get; init; } = true;
}

public sealed class LanguageToolException : OnlineSpellException
{
    public LanguageToolException(string message) : base(message) { }
}

public sealed record LanguageToolMatch(
    int Offset, int Length, string[] Replacements, string RuleId, string Category, string IssueType, string Message);

/// <summary>
/// Клиент LanguageTool HTTP API. Из ответа применяется первая подсказка каждого найденного замечания;
/// стилистические правила, замены между алфавитами и игнорируемые слова отбрасываются.
/// Публичный API ограничен (20 запросов и 75 КБ в минуту с одного IP), поэтому для него ведётся собственный счётчик.
/// </summary>
public static class LanguageToolClient
{
    public const string PublicUrl = "https://api.languagetool.org/v2/check";

    private const int MaxRequestBytes = 20 * 1024;
    private const int MaxRequestsPerMinute = 18;      // лимит сервиса — 20
    private const int MaxBytesPerMinute = 70 * 1024;  // лимит сервиса — 75 КБ

    private static readonly HashSet<string> StyleCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "STYLE", "REDUNDANCY", "PLAIN_ENGLISH", "WIKIPEDIA", "REPETITIONS_STYLE",
    };
    private static readonly HashSet<string> StyleIssueTypes = new(StringComparer.OrdinalIgnoreCase) { "style", "register" };

    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new();
    private static readonly object Gate = new();
    private static readonly Queue<(DateTime At, int Bytes)> Sent = new();

    /// <summary>Сбрасывает счётчик запросов (для тестов).</summary>
    public static void ResetThrottle() { lock (Gate) Sent.Clear(); }

    public static async Task<OnlineCheckResult> CheckAsync(
        string text, LanguageToolOptions options, HttpClient? http = null, CancellationToken ct = default)
    {
        string? lang = string.IsNullOrWhiteSpace(options.Language) || options.Language.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? DetectLanguage(text)
            : options.Language.Trim();
        if (lang == null) return new OnlineCheckResult(text, 0, 0, "");

        bool isPublic = IsPublicServer(options.Url);
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (isPublic)
        {
            if (bytes > MaxRequestBytes)
                throw new LanguageToolException("Текст слишком длинный для публичного API LanguageTool (лимит 20 КБ). Выделите фрагмент поменьше.");
            Acquire(bytes);
        }

        http ??= GetClient(options.ProxyUrl);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, options.TimeoutSeconds)));

        string body;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, options.Url)
            {
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("text", text),
                    new KeyValuePair<string, string>("language", lang),
                }),
            };
            req.Headers.Accept.ParseAdd("application/json");
            req.Headers.UserAgent.ParseAdd("PuntoAI/1.0");

            using var resp = await http.SendAsync(req, cts.Token).ConfigureAwait(false);
            body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw StatusError(resp.StatusCode, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LanguageToolException("LanguageTool не ответил вовремя. Проверьте соединение или увеличьте таймаут.");
        }
        catch (HttpRequestException ex)
        {
            throw new LanguageToolException("Не удалось связаться с LanguageTool: " + ex.Message);
        }

        List<LanguageToolMatch> matches;
        try { matches = ParseMatches(body); }
        catch (JsonException) { throw new LanguageToolException("LanguageTool вернул ответ в неожиданном формате."); }

        var (fixedText, applied, skipped) = ApplyMatches(text, matches, options);
        return new OnlineCheckResult(fixedText, applied, skipped, lang);
    }

    private static LanguageToolException StatusError(HttpStatusCode code, string body)
    {
        if (code == HttpStatusCode.TooManyRequests)
            return new LanguageToolException("LanguageTool: превышен лимит запросов. Подождите минуту и повторите.");
        string tail = body.Length > 160 ? body[..160] + "…" : body;
        return new LanguageToolException($"LanguageTool вернул ошибку {(int)code}: {tail.Trim()}");
    }

    // ---------------------------------------------------------------- чистая логика (без сети)

    /// <summary>Язык по буквам текста: преобладает кириллица — ru-RU (или uk-UA при і/ї/є/ґ), иначе en-US; нет букв — null.</summary>
    public static string? DetectLanguage(string text)
    {
        int cyr = 0, lat = 0;
        bool uk = false;
        foreach (char c in text)
        {
            if (c is >= '\u0400' and <= '\u04FF')
            {
                cyr++;
                if (c is 'і' or 'ї' or 'є' or 'ґ' or 'І' or 'Ї' or 'Є' or 'Ґ') uk = true;
            }
            else if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) lat++;
        }
        if (cyr == 0 && lat == 0) return null;
        if (cyr >= lat) return uk ? "uk-UA" : "ru-RU";
        return "en-US";
    }

    public static List<LanguageToolMatch> ParseMatches(string json)
    {
        var list = new List<LanguageToolMatch>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("matches", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;

        foreach (var m in arr.EnumerateArray())
        {
            if (!m.TryGetProperty("offset", out var off) || !m.TryGetProperty("length", out var len)) continue;
            var reps = new List<string>();
            if (m.TryGetProperty("replacements", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var r in rs.EnumerateArray())
                    if (Str(r, "value") is { Length: > 0 } v) reps.Add(v);

            string ruleId = "", issue = "", category = "";
            if (m.TryGetProperty("rule", out var rule) && rule.ValueKind == JsonValueKind.Object)
            {
                ruleId = Str(rule, "id");
                issue = Str(rule, "issueType");
                if (rule.TryGetProperty("category", out var cat) && cat.ValueKind == JsonValueKind.Object) category = Str(cat, "id");
            }
            list.Add(new LanguageToolMatch(off.GetInt32(), len.GetInt32(), reps.ToArray(), ruleId, category, issue, Str(m, "message")));
        }
        return list;
    }

    /// <summary>Применяет первую подсказку каждого подходящего замечания. Возвращает текст, число применённых и отброшенных замечаний.</summary>
    public static (string Text, int Applied, int Skipped) ApplyMatches(
        string text, IEnumerable<LanguageToolMatch> matches, LanguageToolOptions options)
    {
        var ignoredWords = new HashSet<string>(options.IgnoredWords.Select(w => w.Trim()), StringComparer.OrdinalIgnoreCase);
        var ignoredRules = new HashSet<string>(options.IgnoredRules.Select(r => r.Trim()), StringComparer.OrdinalIgnoreCase);

        var chosen = new List<(int Offset, int Length, string Replacement)>();
        int skipped = 0;
        int lastEnd = -1;

        foreach (var m in matches.OrderBy(x => x.Offset).ThenByDescending(x => x.Length))
        {
            if (m.Replacements.Length == 0) continue; // замечание без подсказки — править нечем, не считаем
            if (m.Offset < 0 || m.Length <= 0 || m.Offset + m.Length > text.Length) { skipped++; continue; }
            if (m.Offset < lastEnd) { skipped++; continue; } // пересекается с уже выбранным

            string span = text.Substring(m.Offset, m.Length);
            string replacement = m.Replacements[0];

            if (ignoredRules.Contains(m.RuleId)) { skipped++; continue; }
            if (options.SkipStyle && (StyleCategories.Contains(m.Category) || StyleIssueTypes.Contains(m.IssueType))) { skipped++; continue; }
            if (ignoredWords.Contains(span.Trim())) { skipped++; continue; }
            if (replacement == span) continue;
            if (SpellingHelpers.ScriptMismatch(span, replacement)) { skipped++; continue; } // не превращаем английское слово в русское и наоборот

            chosen.Add((m.Offset, m.Length, replacement));
            lastEnd = m.Offset + m.Length;
        }

        var sb = new StringBuilder(text);
        for (int i = chosen.Count - 1; i >= 0; i--)
        {
            var (o, l, r) = chosen[i];
            sb.Remove(o, l).Insert(o, r);
        }
        return (sb.ToString(), chosen.Count, skipped);
    }

    // ---------------------------------------------------------------- вспомогательное

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static bool IsPublicServer(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        string h = u.Host;
        return h.EndsWith("languagetool.org", StringComparison.OrdinalIgnoreCase)
            || h.EndsWith("languagetoolplus.com", StringComparison.OrdinalIgnoreCase);
    }

    private static void Acquire(int bytes)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            while (Sent.Count > 0 && now - Sent.Peek().At > TimeSpan.FromMinutes(1)) Sent.Dequeue();
            if (Sent.Count >= MaxRequestsPerMinute || Sent.Sum(x => x.Bytes) + bytes > MaxBytesPerMinute)
            {
                int wait = Sent.Count > 0 ? 60 - (int)(now - Sent.Peek().At).TotalSeconds : 1;
                throw new LanguageToolException(
                    $"Достигнут лимит публичного API LanguageTool (20 запросов и 75 КБ в минуту). Подождите около {Math.Max(wait, 1)} с.");
            }
            Sent.Enqueue((now, bytes));
        }
    }

    private static HttpClient GetClient(string proxyUrl) =>
        Clients.GetOrAdd(proxyUrl?.Trim() ?? "", proxy =>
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
                handler.Proxy = new WebProxy(proxy);
                handler.UseProxy = true;
            }
            return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        });
}
