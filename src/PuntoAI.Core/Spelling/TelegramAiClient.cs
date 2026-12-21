using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PuntoAI.Core.Spelling;

public sealed class TelegramException : OnlineSpellException
{
    public TelegramException(string message) : base(message) { }
}

public sealed record TelegramConfig(int ApiId, string ApiHash, string Proxy, string Directory, byte[] DatabaseKey);

/// <summary>ИИ-редактор Telegram (режим «Исправить») через JSON-интерфейс TDLib.</summary>
public sealed class TelegramAiClient
{
    public static TelegramAiClient Shared { get; } = new();

    [DllImport("tdjson", CallingConvention = CallingConvention.Cdecl)] private static extern int td_create_client_id();
    [DllImport("tdjson", CallingConvention = CallingConvention.Cdecl)] private static extern void td_send(int client, [MarshalAs(UnmanagedType.LPUTF8Str)] string request);
    [DllImport("tdjson", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr td_receive(double timeout);
    [DllImport("tdjson", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr td_execute([MarshalAs(UnmanagedType.LPUTF8Str)] string request);

    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode>> _pending = new();
    private readonly object _sync = new();
    private TelegramConfig? _config;
    private int _client;
    private Thread? _thread;

    /// <summary>Тип состояния авторизации TDLib (authorizationState…); пусто, пока клиент не запущен.</summary>
    public string State { get; private set; } = "";
    public event Action<string>? StateChanged;
    public event Action<string>? Failed;

    public void Start(TelegramConfig config)
    {
        lock (_sync)
        {
            if (_client != 0) return;
            if (config.ApiId <= 0 || config.ApiHash.Length == 0)
                throw new TelegramException("Укажите api_id и api_hash (настройки → «Вход в Telegram»).");
            try
            {
                td_execute("{\"@type\":\"setLogVerbosityLevel\",\"new_verbosity_level\":0}");
                _config = config;
                _client = td_create_client_id();
            }
            catch (DllNotFoundException)
            {
                throw new TelegramException("Не загрузилась tdjson.dll. Проверьте файлы программы и Visual C++ Redistributable.");
            }
            if (_thread == null)
            {
                _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "tdlib" };
                _thread.Start();
            }
            // TDLib начинает присылать обновления только после первого запроса.
            Post(new JsonObject { ["@type"] = "getOption", ["name"] = "version" });
        }
    }

    private void Post(JsonObject request) => td_send(_client, request.ToJsonString());

    public async Task<JsonNode> SendAsync(JsonObject request, int timeoutSeconds = 30)
    {
        if (_client == 0) throw new TelegramException("Telegram не запущен.");
        string id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        request["@extra"] = id;
        Post(request);
        try
        {
            var response = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(timeoutSeconds));
            if ((string?)response["@type"] == "error") throw new TelegramException(Describe((string?)response["message"] ?? ""));
            return response;
        }
        catch (TimeoutException)
        {
            throw new TelegramException("Telegram не ответил вовремя. Проверьте соединение и прокси.");
        }
        finally { _pending.TryRemove(id, out _); }
    }

    private static string Describe(string error) => error switch
    {
        _ when error.Contains("AICOMPOSE_FLOOD") => "Исчерпан дневной лимит ИИ-редактора Telegram.",
        _ when error.Contains("PHONE_CODE_INVALID") => "Неверный код.",
        _ when error.Contains("PASSWORD_HASH_INVALID") => "Неверный пароль 2FA.",
        _ => "Telegram: " + error,
    };

    private void ReceiveLoop()
    {
        while (true)
        {
            try
            {
                var ptr = td_receive(1.0);
                if (ptr == IntPtr.Zero) continue;
                var node = JsonNode.Parse(Marshal.PtrToStringUTF8(ptr)!)!;
                if ((int?)node["@client_id"] != _client) continue;
                if ((string?)node["@extra"] is { } id && _pending.TryGetValue(id, out var tcs)) tcs.TrySetResult(node);
                else if ((string?)node["@type"] == "updateAuthorizationState") OnState((string)node["authorization_state"]!["@type"]!);
            }
            catch (Exception ex) { Failed?.Invoke(ex.Message); }
        }
    }

    private void OnState(string state)
    {
        State = state;
        if (state == "authorizationStateWaitTdlibParameters") _ = ConfigureAsync();
        if (state == "authorizationStateClosed") { _client = 0; State = ""; }
        StateChanged?.Invoke(State);
    }

    private async Task ConfigureAsync()
    {
        try
        {
            var c = _config!;
            await SendAsync(new JsonObject
            {
                ["@type"] = "setTdlibParameters",
                ["database_directory"] = c.Directory,
                ["database_encryption_key"] = Convert.ToBase64String(c.DatabaseKey),
                ["use_file_database"] = false,
                ["use_chat_info_database"] = false,
                ["use_message_database"] = false,
                ["use_secret_chats"] = false,
                ["api_id"] = c.ApiId,
                ["api_hash"] = c.ApiHash,
                ["system_language_code"] = "ru",
                ["device_model"] = "PuntoAI",
                ["application_version"] = "0.1.0",
            });
            var proxy = ParseProxy(c.Proxy);
            await SendAsync(proxy == null
                ? new JsonObject { ["@type"] = "disableProxy" }
                : new JsonObject { ["@type"] = "addProxy", ["proxy"] = proxy, ["enable"] = true, ["comment"] = "PuntoAI" });
        }
        catch (Exception ex)
        {
            Close(); // чтобы можно было исправить данные и подключиться заново
            Failed?.Invoke(ex.Message);
        }
    }

    /// <summary>socks5://[user:pass@]host:port, http://…, либо ссылка tg://proxy / https://t.me/proxy (MTProto).</summary>
    public static JsonObject? ParseProxy(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)) throw new TelegramException("Не удалось разобрать адрес прокси.");
        var user = uri.UserInfo.Split(':', 2).Select(Uri.UnescapeDataString).ToArray();
        string name = user[0], password = user.Length > 1 ? user[1] : "";
        string server = uri.Host;
        int port = uri.Port;
        JsonObject type;
        if (uri.Scheme == "tg" || uri.Host == "t.me")
        {
            var q = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            if (!q.TryGetValue("server", out server!) || !q.TryGetValue("port", out var ps) || !int.TryParse(ps, out port) || !q.TryGetValue("secret", out var secret))
                throw new TelegramException("В ссылке MTProto нужны server, port и secret.");
            type = new JsonObject { ["@type"] = "proxyTypeMtproto", ["secret"] = secret };
        }
        else if (uri.Scheme is "socks5" or "http")
        {
            type = new JsonObject
            {
                ["@type"] = uri.Scheme == "socks5" ? "proxyTypeSocks5" : "proxyTypeHttp",
                ["username"] = name,
                ["password"] = password,
            };
        }
        else throw new TelegramException("Прокси: socks5://, http:// или ссылка tg://proxy.");
        return new JsonObject { ["@type"] = "proxy", ["server"] = server, ["port"] = port, ["type"] = type };
    }

    public async Task<OnlineCheckResult> FixAsync(string text, TelegramConfig config, int timeoutSeconds)
    {
        Start(config);
        // Ждём, пока сохранённая сессия поднимется.
        for (int i = 0; i < 100 && State is "" or "authorizationStateWaitTdlibParameters"; i++) await Task.Delay(100);
        if (State != "authorizationStateReady")
            throw new TelegramException("Нет входа в Telegram: настройки → «Вход в Telegram».");

        string body = text.Trim();
        string head = text[..text.IndexOf(body, StringComparison.Ordinal)];
        string tail = text[(head.Length + body.Length)..];
        var response = await SendAsync(new JsonObject
        {
            ["@type"] = "fixTextWithAi",
            ["text"] = new JsonObject { ["@type"] = "formattedText", ["text"] = body.Replace("\r\n", "\n"), ["entities"] = new JsonArray() },
        }, Math.Max(timeoutSeconds, 30));
        string fixedText = (string)response["text"]!["text"]!;
        if (text.Contains("\r\n")) fixedText = fixedText.Replace("\n", "\r\n");
        return new OnlineCheckResult(head + fixedText + tail, 0, 0, "auto");
    }

    public void Close()
    {
        if (_client == 0) return;
        Post(new JsonObject { ["@type"] = "close" });
        for (int i = 0; i < 30 && _client != 0; i++) Thread.Sleep(100);
    }
}
