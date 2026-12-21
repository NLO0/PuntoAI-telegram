using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PuntoAI.Core.Spelling;

public sealed class YandexSpellerOptions
{
    public string Url { get; init; } = YandexSpellerClient.PublicUrl;
    /// <summary>"auto" (по буквам текста) или код языка: ru-RU, en-US, en-GB, uk-UA.</summary>
    public string Language { get; init; } = "auto";
    public string ProxyUrl { get; init; } = "";
    public int TimeoutSeconds { get; init; } = 20;
    /// <summary>Слова, которые не исправляем (аббревиатуры, имена).</summary>
    public string[] IgnoredWords { get; init; } = [];
}

public sealed class YandexSpellerException : OnlineSpellException
{
    public YandexSpellerException(string message) : base(message) { }
}

/// <param name="Code">1 — слова нет в словаре, 2 — повтор слова, 3 — регистр, 4 — слишком много ошибок.</param>
public sealed record YandexSpellerError(int Code, int Pos, int Len, string Word, string[] Suggestions);

/// <summary>
/// Клиент Яндекс Спеллера (JSON-интерфейс, метод checkText). Спеллер исправляет только орфографию:
/// пунктуацию и грамматику не трогает. Из ответа применяется первая подсказка каждой ошибки.
/// </summary>
public static class YandexSpellerClient
{
    public const string PublicUrl = "https://speller.yandex.net/services/spellservice.json/checkText";

    /// <summary>Для POST-запросов документация ограничивает текст 10000 символами.</summary>
    public const int MaxRequestChars = 10_000;

    /// <summary>IGNORE_DIGITS (2) + IGNORE_URLS (4): слова с цифрами, адреса и имена файлов не проверяем.</summary>
    private const int SpellerOptions = 2 | 4;

    private const int ErrorUnknownWord = 1, ErrorCapitalization = 3, ErrorTooManyErrors = 4;

    private static readonly ConcurrentDictionary<string, HttpClient> Clients = new();

    public static async Task<OnlineCheckResult> CheckAsync(
        string text, YandexSpellerOptions options, HttpClient? http = null, CancellationToken ct = default)
    {
        string? lang = ResolveLanguages(options.Language, text);
        if (lang == null) return new OnlineCheckResult(text, 0, 0, "");

        if (text.Length > MaxRequestChars)
            throw new YandexSpellerException("Текст слишком длинный для Яндекс Спеллера (лимит 10000 символов). Выделите фрагмент поменьше.");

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
                    new KeyValuePair<string, string>("lang", lang),
                    new KeyValuePair<string, string>("options", SpellerOptions.ToString()),
                    new KeyValuePair<string, string>("format", "plain"),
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
            throw new YandexSpellerException("Яндекс Спеллер не ответил вовремя. Проверьте соединение или увеличьте таймаут.");
        }
        catch (HttpRequestException ex)
        {
            throw new YandexSpellerException("Не удалось связаться с Яндекс Спеллером: " + ex.Message);
        }

        List<YandexSpellerError> errors;
        try { errors = ParseErrors(body); }
        catch (JsonException) { throw new YandexSpellerException("Яндекс Спеллер вернул ответ в неожиданном формате."); }

        var (fixedText, applied, skipped, incomplete) = ApplyErrors(text, errors, options);
        return new OnlineCheckResult(fixedText, applied, skipped, lang,
            incomplete ? "в тексте слишком много ошибок — проверена не вся его часть" : "");
    }

    private static YandexSpellerException StatusError(HttpStatusCode code, string body)
    {
        string tail = body.Length > 160 ? body[..160] + "…" : body;
        return new YandexSpellerException($"Яндекс Спеллер вернул ошибку {(int)code}: {tail.Trim()}");
    }

    // ---------------------------------------------------------------- чистая логика (без сети)

    /// <summary>
    /// Значение параметра lang: "auto" — по буквам текста (украинские і/ї/є/ґ → "uk,en", кириллица → "ru,en", иначе "en");
    /// явный язык: ru-RU → "ru,en", uk-UA → "uk,en", en-* → "en". Нет букв — null (проверять нечего).
    /// </summary>
    public static string? ResolveLanguages(string setting, string text)
    {
        string s = (setting ?? "").Trim();
        if (s.Length == 0 || s.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            if (!text.Any(char.IsLetter)) return null;
            if (!text.Any(c => c is >= '\u0400' and <= '\u04FF')) return "en";
            return SpellingHelpers.HasUkrainianLetters(text) ? "uk,en" : "ru,en";
        }
        if (s.StartsWith("uk", StringComparison.OrdinalIgnoreCase)) return "uk,en";
        if (s.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en";
        return "ru,en";
    }

    public static List<YandexSpellerError> ParseErrors(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("not an array");

        var list = new List<YandexSpellerError>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("pos", out var pos) || !e.TryGetProperty("len", out var len)) continue;

            int code = e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
            string word = e.TryGetProperty("word", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() ?? "" : "";
            var sugg = new List<string>();
            if (e.TryGetProperty("s", out var s) && s.ValueKind == JsonValueKind.Array)
                foreach (var x in s.EnumerateArray())
                    if (x.ValueKind == JsonValueKind.String && x.GetString() is { Length: > 0 } v) sugg.Add(v);

            list.Add(new YandexSpellerError(code, pos.GetInt32(), len.GetInt32(), word, sugg.ToArray()));
        }
        return list;
    }

    /// <summary>
    /// Применяет первую подсказку к ошибкам «нет в словаре» и «регистр». Повторы слов и ошибки без подсказок пропускаются.
    /// Позиция в ответе может считаться в символах Юникода, а не в UTF-16 (эмодзи), поэтому слово ищется рядом с указанной позицией.
    /// </summary>
    public static (string Text, int Applied, int Skipped, bool Incomplete) ApplyErrors(
        string text, IEnumerable<YandexSpellerError> errors, YandexSpellerOptions options)
    {
        var ignored = new HashSet<string>(options.IgnoredWords.Select(w => w.Trim()), StringComparer.OrdinalIgnoreCase);
        var chosen = new List<(int Pos, int Len, string Replacement)>();
        int skipped = 0, lastEnd = 0;
        bool incomplete = false;

        foreach (var e in errors.OrderBy(x => x.Pos))
        {
            if (e.Code == ErrorTooManyErrors) { incomplete = true; continue; }
            if (e.Code is not (ErrorUnknownWord or ErrorCapitalization)) continue; // повторы слов не правим
            if (e.Suggestions.Length == 0 || e.Word.Length == 0) continue;           // править нечем

            int at = Locate(text, e, lastEnd);
            if (at < 0) { skipped++; continue; }

            string span = text.Substring(at, e.Word.Length);
            string replacement = e.Suggestions[0];
            if (ignored.Contains(span.Trim())) { skipped++; continue; }
            if (replacement == span) continue;
            if (SpellingHelpers.ScriptMismatch(span, replacement)) { skipped++; continue; }

            chosen.Add((at, span.Length, replacement));
            lastEnd = at + span.Length;
        }

        var sb = new StringBuilder(text);
        for (int i = chosen.Count - 1; i >= 0; i--)
        {
            var (p, l, r) = chosen[i];
            sb.Remove(p, l).Insert(p, r);
        }
        return (sb.ToString(), chosen.Count, skipped, incomplete);
    }

    private static int Locate(string text, YandexSpellerError e, int notBefore)
    {
        if (e.Pos >= notBefore && e.Pos >= 0 && e.Pos + e.Word.Length <= text.Length
            && string.CompareOrdinal(text, e.Pos, e.Word, 0, e.Word.Length) == 0)
            return e.Pos;

        // Позиция могла сместиться из-за символов вне BMP: ищем то же слово неподалёку.
        int from = Math.Max(notBefore, e.Pos - 32);
        int found = from <= text.Length ? text.IndexOf(e.Word, from, StringComparison.Ordinal) : -1;
        return found >= 0 && found <= e.Pos + 32 ? found : -1;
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
