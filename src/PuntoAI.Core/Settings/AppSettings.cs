using System.Text.Json;
using PuntoAI.Core.Ai;

namespace PuntoAI.Core.Settings;

public enum NoSelectionMode
{
    /// <summary>Если ничего не выделено — ничего не делать.</summary>
    Off,
    /// <summary>Если ничего не выделено — взять текст от начала строки до курсора (Shift+Home).</summary>
    SelectLine
}

public sealed class AppSettings
{
    // --- Раскладка ---
    public bool EnableLayoutSwitcher { get; set; } = true;
    public bool AutoSwitchOnSpace { get; set; } = true;
    public string HotkeyConvertLastWord { get; set; } = "Pause";
    public string HotkeyConvertSelection { get; set; } = "Shift+Pause";
    /// <summary>Вкл/выкл автопереключение. Пусто — без горячей клавиши.</summary>
    public string HotkeyToggleAuto { get; set; } = "Ctrl+Alt+Insert";
    /// <summary>Одиночное нажатие правого Ctrl переключает раскладку EN↔RU.</summary>
    public bool SwitchLayoutByRightCtrl { get; set; } = true;
    // --- Быстрые инструменты ---
    public string HotkeyOfflineCheck { get; set; } = "Ctrl+Alt+F";
    public string HotkeyTextTools { get; set; } = "Ctrl+Alt+T";

    // --- Буфер обмена и шаблоны ---
    public bool ClipboardEnabled { get; set; } = true;
    public string HotkeyClipboard { get; set; } = "Ctrl+`";
    public int ClipboardHistoryLimit { get; set; } = 500;
    /// <summary>В окне истории новые записи внизу списка, старые вверху (как в чате). Несколько записей склеиваются в порядке списка.</summary>
    public bool ClipboardNewestAtBottom { get; set; } = true;
    public bool ClipboardSaveImages { get; set; } = true;
    /// <summary>Хранить историю на диске (в зашифрованном виде, DPAPI). Иначе история живёт только до выхода из программы.</summary>
    public bool ClipboardPersist { get; set; } = true;
    public string[] ClipboardIgnoredProcesses { get; set; } = ["keepass", "keepassxc", "bitwarden", "1password"];

    // --- Поиск выделенного текста ---
    public string HotkeySearchYandex { get; set; } = "Alt+Shift+G";
    public string HotkeySearchGoogle { get; set; } = "Ctrl+Alt+Shift+G";
    public string SearchUrlYandex { get; set; } = "https://yandex.ru/search/?text={0}";
    public string SearchUrlGoogle { get; set; } = "https://www.google.com/search?q={0}";
    public string[] IgnoredWords { get; set; } =
    [
        "http", "https", "html", "css", "sql", "cmd", "ctrl", "npm", "ssh", "git", "pdf", "php", "xml",
        "json", "www", "com", "ftp", "dll", "exe", "api", "gpt", "lan", "wan", "dns", "vpn",
    ];
    /// <summary>Исправлять «ПРивет» → «Привет».</summary>
    public bool FixTwoInitialCaps { get; set; } = true;
    /// <summary>Исправлять слова, набранные при случайно включённом CapsLock («pРИВЕТ» → «Привет»).</summary>
    public bool FixStuckCapsLock { get; set; } = true;
    public string[] ExcludedProcesses { get; set; } = ["explorer", "keepass", "keepassxc", "bitwarden", "1password"];

    // --- Онлайн-проверка (LanguageTool или Яндекс Спеллер) ---
    public string HotkeyOnlineCheck { get; set; } = "Ctrl+Alt+L";
    /// <summary>Какой сервис вызывает горячая клавиша онлайн-проверки.</summary>
    public PuntoAI.Core.Spelling.OnlineSpellService OnlineService { get; set; } = PuntoAI.Core.Spelling.OnlineSpellService.LanguageTool;
    /// <summary>"auto" (по буквам текста) или код языка: ru-RU, en-US, en-GB, uk-UA. Общий для обоих сервисов.</summary>
    public string OnlineLanguage { get; set; } = "auto";
    /// <summary>LanguageTool: адрес /v2/check. Публичный API или свой сервер (например, http://localhost:8081/v2/check).</summary>
    public string LanguageToolUrl { get; set; } = PuntoAI.Core.Spelling.LanguageToolClient.PublicUrl;
    /// <summary>LanguageTool: не применять стилистические подсказки — только ошибки.</summary>
    public bool LanguageToolSkipStyle { get; set; } = true;
    /// <summary>LanguageTool: идентификаторы правил, которые не применяются (например, UPPERCASE_SENTENCE_START).</summary>
    public string[] LanguageToolIgnoredRules { get; set; } = [];

    // --- Подключения к моделям ---
    /// <summary>Сохранённые подключения. Поля Provider/BaseUrl/Model/... ниже — копия активного подключения (их читает остальной код).</summary>
    public List<LlmConnection> Connections { get; set; } = new();
    public string ActiveConnectionId { get; set; } = "";
    /// <summary>Переключить активное подключение на следующее по кругу. Пусто — без горячей клавиши.</summary>
    public string HotkeyNextConnection { get; set; } = "";

    // --- AI-коррекция ---
    public string HotkeyAiCorrection { get; set; } = "Ctrl+Shift+F";
    public bool AutoCheckSentences { get; set; }
    public int AutoCheckIdleMs { get; set; } = 1500;
    public string Provider { get; set; } = ProviderPresets.Default.Name;
    public string BaseUrl { get; set; } = ProviderPresets.Default.BaseUrl;
    public string Model { get; set; } = ProviderPresets.Default.Model;
    public string[] FallbackModels { get; set; } = ProviderPresets.Default.FallbackList;
    /// <summary>Спрашивать основную и запасные модели одновременно — берётся самый быстрый ответ.</summary>
    public bool RaceModels { get; set; } = true;
    /// <summary>Для OpenRouter отключать «рассуждения» модели (быстрее).</summary>
    public bool DisableReasoning { get; set; } = true;
    /// <summary>Перед отправкой в модель исправить очевидные опечатки по словарю — моделям (особенно маленьким) остаётся меньше работы.</summary>
    public bool HybridOfflineFirst { get; set; } = true;
    /// <summary>Рискованные правки модели (подмена слов, добавление/удаление слов, смена языка) в окне подтверждения не отмечаются.</summary>
    public bool GuardRiskyChanges { get; set; } = true;
    /// <summary>Ключ, зашифрованный DPAPI (base64). Открытым текстом на диск не пишется.</summary>
    public string ApiKeyProtected { get; set; } = "";
    public double Temperature { get; set; }
    public int TimeoutSeconds { get; set; } = 25;
    public string ProxyUrl { get; set; } = "";
    public CorrectionMode Mode { get; set; } = CorrectionMode.WithGrammar;
    public string ExtraInstructions { get; set; } = "";
    public NoSelectionMode NoSelection { get; set; } = NoSelectionMode.SelectLine;
    public int MaxChars { get; set; } = 4000;
    public bool ShowNoChangesToast { get; set; } = true;

    // --- Система ---
    public bool StartWithWindows { get; set; }

    public LlmConnection ToConnection(string name, string? id = null) => new()
    {
        Id = id ?? Guid.NewGuid().ToString("N"),
        Name = name,
        Provider = Provider,
        BaseUrl = BaseUrl,
        Model = Model,
        FallbackModels = (string[])FallbackModels.Clone(),
        ApiKeyProtected = ApiKeyProtected,
        ProxyUrl = ProxyUrl,
        RaceModels = RaceModels,
        TimeoutSeconds = TimeoutSeconds,
    };

    /// <summary>Делает подключение рабочим: копирует его поля туда, откуда их читает остальной код.</summary>
    public void ApplyConnection(LlmConnection c)
    {
        ActiveConnectionId = c.Id;
        Provider = c.Provider;
        BaseUrl = c.BaseUrl;
        Model = c.Model;
        FallbackModels = (string[])c.FallbackModels.Clone();
        ApiKeyProtected = c.ApiKeyProtected;
        ProxyUrl = c.ProxyUrl;
        RaceModels = c.RaceModels;
        TimeoutSeconds = c.TimeoutSeconds;
    }

    public LlmConnection? ActiveConnection => Connections.FirstOrDefault(c => c.Id == ActiveConnectionId);

    /// <summary>
    /// Миграция и согласование: если подключений ещё нет (старый файл настроек) — создаётся одно из текущих полей;
    /// иначе рабочие поля синхронизируются с активным подключением.
    /// </summary>
    public void EnsureConnections()
    {
        if (Connections.Count == 0)
        {
            var first = ToConnection(string.IsNullOrWhiteSpace(Provider) ? "Основное" : Provider);
            Connections.Add(first);
            ActiveConnectionId = first.Id;
            return;
        }
        ApplyConnection(ActiveConnection ?? Connections[0]);
    }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this)) ?? new AppSettings();
}
