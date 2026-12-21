using PuntoAI.Core.Ai;
using PuntoAI.Core.Input;
using PuntoAI.Core.Settings;
using PuntoAI.Core.Spelling;
using PuntoAI.Services;

namespace PuntoAI.UI;

internal sealed class SettingsForm : Form
{
    private readonly AppSettings _original;
    public AppSettings Result { get; private set; }

    private readonly CheckBox _layout = new() { Text = "Автоматически исправлять раскладку при наборе слова", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "Запускать вместе с Windows", AutoSize = true };
    private readonly HotkeyBox _hkAi = new(), _hkLast = new(), _hkSel = new(), _hkToggle = new(), _hkYandex = new(), _hkGoogle = new();
    private readonly CheckBox _rctrl = new() { Text = "Переключать раскладку по правому Ctrl", AutoSize = true };
    private readonly HotkeyBox _hkOffline = new(), _hkTools = new(), _hkClip = new();
    private static readonly (string Code, string Title)[] OnlineLanguages =
    {
        ("auto", "Авто (по буквам: русский / украинский / английский)"),
        ("ru-RU", "Русский (ru-RU)"),
        ("en-US", "English (en-US)"),
        ("en-GB", "English (en-GB)"),
        ("uk-UA", "Українська (uk-UA)"),
    };
    private static readonly (OnlineSpellService Service, string Title)[] OnlineServices =
    {
        (OnlineSpellService.LanguageTool, "LanguageTool (орфография, пунктуация, грамматика)"),
        (OnlineSpellService.YandexSpeller, "Яндекс Спеллер (только орфография, с учётом контекста)"),
        (OnlineSpellService.TelegramAi, "Telegram AI (режим «Исправить»)"),
    };
    private readonly Button _tgLogin = new() { Text = "Вход в Telegram…", AutoSize = true };
    private readonly HotkeyBox _hkOnline = new();
    private readonly ComboBox _onlineService = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _ltUrl = new(), _ltRules = new() { Multiline = true, Height = 40, ScrollBars = ScrollBars.Vertical };
    private readonly ComboBox _onlineLang = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _ltSkipStyle = new() { Text = "Не применять стилистические подсказки (только ошибки)", AutoSize = true };
    private readonly Label _ltHint = new() { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText };

    private const string LtHintText =
        "LanguageTool (languagetool.org): текст отправляется на их сервер только по горячей клавише. " +
        "Публичный API бесплатный, но с лимитами (20 запросов и 75 КБ в минуту) — автопроверка по паузе для него не используется. " +
        "Для своего сервера укажите его адрес /v2/check. Запросы идут через прокси из настроек подключения, если он задан.";
    private const string YandexHintText =
        "Яндекс Спеллер (speller.yandex.net): текст отправляется на сервер Яндекса только по горячей клавише. " +
        "Исправляет только орфографию (не пунктуацию и грамматику), опираясь на контекст. Условия использования: yandex.ru/legal/speller_api — " +
        "Яндекс может ограничить или закрыть доступ в любой момент. Запросы идут через прокси из настроек подключения, если он задан.";
    private readonly CheckBox _fixTwo = new() { Text = "Исправлять «ПРивет» → «Привет» (две заглавные в начале слова)", AutoSize = true };
    private readonly CheckBox _fixStuck = new() { Text = "Исправлять набор при залипшем CapsLock («pРИВЕТ» → «Привет») и выключать его", AutoSize = true };
    private readonly CheckBox _clipEnabled = new() { Text = "Вести историю буфера обмена", AutoSize = true };
    private readonly CheckBox _clipPersist = new() { Text = "Сохранять историю на диск (в зашифрованном виде)", AutoSize = true };
    private readonly CheckBox _clipNewestBottom = new() { Text = "В истории новые записи внизу, старые вверху", AutoSize = true };
    private readonly CheckBox _clipImages = new() { Text = "Сохранять в истории изображения", AutoSize = true };
    private readonly NumericUpDown _clipLimit = new() { Minimum = 20, Maximum = 5000, Increment = 50 };
    private readonly CheckBox _hybrid = new() { Text = "Сначала исправлять опечатки по словарю (офлайн), затем отправлять в модель", AutoSize = true };
    private readonly CheckBox _guard = new() { Text = "Не отмечать рискованные правки модели (подмена слов, добавление/удаление слов)", AutoSize = true };
    private readonly CheckBox _race = new() { Text = "Спрашивать несколько моделей одновременно (быстрее ответ)", AutoSize = true };
    private readonly ComboBox _provider = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _baseUrl = new(), _model = new(), _fallback = new(), _proxy = new();
    private readonly TextBox _apiKey = new() { UseSystemPasswordChar = true };
    private readonly TextBox _extra = new() { Multiline = true, Height = 54, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox _ignored = new() { Multiline = true, Height = 54, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox _excluded = new() { Multiline = true, Height = 40, ScrollBars = ScrollBars.Vertical };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _noSel = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown _timeout = new() { Minimum = 5, Maximum = 180 };
    private readonly NumericUpDown _maxChars = new() { Minimum = 200, Maximum = 20000, Increment = 500 };
    private readonly NumericUpDown _idle = new() { Minimum = 500, Maximum = 10000, Increment = 250 };
    private readonly CheckBox _auto = new() { Text = "Проверять предложения автоматически после паузы (текст отправляется в сеть сам!)", AutoSize = true };
    private readonly Label _hint = new() { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText };
    private readonly Button _test = new() { Text = "Проверить подключение", AutoSize = true };
    private bool _loading;

    // подключения к моделям
    private readonly ComboBox _conn = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly FlowLayoutPanel _connButtons = new() { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
    private readonly HotkeyBox _hkNextConn = new();
    private List<LlmConnection> _conns = new();
    private string _activeConnId = "";
    private bool _switchingConn;

    public SettingsForm(AppSettings settings)
    {
        _original = settings;
        Result = settings;

        Text = "PuntoAI — настройки";
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(820, 720);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;

        _provider.Items.AddRange(ProviderPresets.All.Select(p => (object)p.Name).ToArray());
        _mode.Items.AddRange(new object[] { "Орфография и пунктуация (минимум правок)", "+ явные грамматические ошибки" });
        _onlineLang.Items.AddRange(OnlineLanguages.Select(l => (object)l.Title).ToArray());
        _onlineService.Items.AddRange(OnlineServices.Select(x => (object)x.Title).ToArray());
        _noSel.Items.AddRange(new object[] { "Ничего не делать", "Брать строку до курсора (Shift+Home)" });

        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 570));

        void Section(string title)
        {
            table.Controls.Add(new Label { Text = title, Font = new Font(Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 12, 0, 4) }, 0, table.RowCount);
            table.SetColumnSpan(table.GetControlFromPosition(0, table.RowCount)!, 2);
            table.RowCount++;
        }
        void Row(string label, Control c)
        {
            c.Margin = new Padding(0, 3, 0, 3);
            if (c is TextBox or ComboBox) c.Width = 560;
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 8, 8, 0) }, 0, table.RowCount);
            table.Controls.Add(c, 1, table.RowCount);
            table.RowCount++;
        }
        void Wide(Control c)
        {
            table.Controls.Add(c, 0, table.RowCount);
            table.SetColumnSpan(c, 2);
            table.RowCount++;
        }

        Section("Раскладка");
        Wide(_layout);
        Wide(_rctrl);
        Wide(_fixTwo);
        Wide(_fixStuck);
        Row("Вкл/выкл автопереключение", _hkToggle);
        Row("Конвертировать последнее слово", _hkLast);
        Row("Конвертировать выделенный текст", _hkSel);
        Row("Искать выделенное в Яндексе", _hkYandex);
        Row("Искать выделенное в Google", _hkGoogle);
        Row("Не слушать приложения (по одному в строке)", _excluded);
        Row("Слова-исключения (не менять раскладку)", _ignored);

        Section("Быстрые инструменты и буфер обмена");
        Row("Офлайн-проверка опечаток (мгновенно)", _hkOffline);
        Row("Меню операций над выделенным текстом", _hkTools);
        Row("Окно буфера обмена и шаблонов", _hkClip);
        Wide(_clipEnabled);
        Wide(_clipPersist);
        Wide(_clipImages);
        Wide(_clipNewestBottom);
        Row("Размер истории, элементов", _clipLimit);

        Section("Онлайн-проверка (LanguageTool / Яндекс Спеллер)");
        Row("Горячая клавиша", _hkOnline);
        Row("Сервис", _onlineService);
        Row("Язык (для обоих сервисов)", _onlineLang);
        Row("LanguageTool: адрес API", _ltUrl);
        Wide(_ltSkipStyle);
        Row("LanguageTool: игнорировать правила (ID, по одному в строке)", _ltRules);
        Wide(_tgLogin);
        Wide(_ltHint);

        Section("AI-коррекция");
        Row("Горячая клавиша", _hkAi);
        Row("Подключение к модели", _conn);
        _connButtons.Controls.Add(MakeConnButton("Сохранить как новое…", OnAddConnection));
        _connButtons.Controls.Add(MakeConnButton("Переименовать…", OnRenameConnection));
        _connButtons.Controls.Add(MakeConnButton("Удалить", OnDeleteConnection));
        Wide(_connButtons);
        Row("Переключить на следующее подключение", _hkNextConn);
        Row("Сервис", _provider);
        Wide(_hint);
        Row("Адрес API", _baseUrl);
        Row("API-ключ", _apiKey);
        Row("Модель", _model);
        Row("Запасные модели (через запятую)", _fallback);
        Wide(_race);
        Wide(_hybrid);
        Wide(_guard);
        Row("Режим исправлений", _mode);
        Row("Если ничего не выделено", _noSel);
        Row("Макс. длина текста, символов", _maxChars);
        Row("Таймаут запроса, сек", _timeout);
        Row("Прокси (http:// или socks5://)", _proxy);
        Row("Доп. инструкции модели", _extra);
        Wide(_auto);
        Row("Пауза перед автопроверкой, мс", _idle);
        Wide(_test);

        Section("Система");
        Wide(_startup);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(table);

        var ok = new Button { Text = "Сохранить", DialogResult = DialogResult.None, Width = 110, Height = 32 };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Width = 110, Height = 32 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        Controls.Add(scroll);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;

        LoadSettings(settings);

        _onlineService.SelectedIndexChanged += (_, _) => UpdateOnlineUi();
        _provider.SelectedIndexChanged += (_, _) => OnProviderChanged();
        _conn.SelectedIndexChanged += (_, _) => OnConnectionSelected();
        _test.Click += OnTestClick;
        _tgLogin.Click += (_, _) => { using var f = new TelegramLoginForm(); f.ShowDialog(this); };
        ok.Click += (_, _) => OnSave();
    }

    /// <summary>Настройки, которые относятся только к LanguageTool, доступны, пока выбран он; подсказка под ними меняется вместе с сервисом.</summary>
    private void UpdateOnlineUi()
    {
        bool lt = _onlineService.SelectedIndex <= 0 || OnlineServices[_onlineService.SelectedIndex].Service == OnlineSpellService.LanguageTool;
        _ltUrl.Enabled = lt;
        _ltSkipStyle.Enabled = lt;
        _ltRules.Enabled = lt;
        bool tg = _onlineService.SelectedIndex >= 0 && OnlineServices[_onlineService.SelectedIndex].Service == OnlineSpellService.TelegramAi;
        _onlineLang.Enabled = !tg;
        _tgLogin.Enabled = tg;
        _ltHint.Text = lt ? LtHintText : tg
            ? "Текст отправляется в Telegram только по горячей клавише. Нужен вход в аккаунт, есть дневной лимит. Прокси задаётся в окне входа."
            : YandexHintText;
    }

    private void LoadSettings(AppSettings s)
    {
        _loading = true;
        _layout.Checked = s.EnableLayoutSwitcher;
        _startup.Checked = s.StartWithWindows;
        _hkAi.Text = s.HotkeyAiCorrection;
        _hkLast.Text = s.HotkeyConvertLastWord;
        _hkSel.Text = s.HotkeyConvertSelection;
        _hkToggle.Text = s.HotkeyToggleAuto;
        _hkYandex.Text = s.HotkeySearchYandex;
        _hkGoogle.Text = s.HotkeySearchGoogle;
        _rctrl.Checked = s.SwitchLayoutByRightCtrl;
        _race.Checked = s.RaceModels;
        _hybrid.Checked = s.HybridOfflineFirst;
        _guard.Checked = s.GuardRiskyChanges;
        _hkOffline.Text = s.HotkeyOfflineCheck;
        _hkOnline.Text = s.HotkeyOnlineCheck;
        int svcIdx = Array.FindIndex(OnlineServices, x => x.Service == s.OnlineService);
        _onlineService.SelectedIndex = svcIdx >= 0 ? svcIdx : 0;
        _ltUrl.Text = s.LanguageToolUrl;
        _ltSkipStyle.Checked = s.LanguageToolSkipStyle;
        _ltRules.Text = string.Join(Environment.NewLine, s.LanguageToolIgnoredRules);
        int ltIdx = Array.FindIndex(OnlineLanguages, l => l.Code.Equals(s.OnlineLanguage, StringComparison.OrdinalIgnoreCase));
        _onlineLang.SelectedIndex = ltIdx >= 0 ? ltIdx : 0;
        UpdateOnlineUi();
        _hkTools.Text = s.HotkeyTextTools;
        _hkClip.Text = s.HotkeyClipboard;
        _fixTwo.Checked = s.FixTwoInitialCaps;
        _fixStuck.Checked = s.FixStuckCapsLock;
        _clipEnabled.Checked = s.ClipboardEnabled;
        _clipPersist.Checked = s.ClipboardPersist;
        _clipImages.Checked = s.ClipboardSaveImages;
        _clipNewestBottom.Checked = s.ClipboardNewestAtBottom;
        _clipLimit.Value = Math.Clamp(s.ClipboardHistoryLimit, 20, 5000);
        _provider.SelectedItem = ProviderPresets.Find(s.Provider)?.Name ?? ProviderPresets.CustomName;
        _baseUrl.Text = s.BaseUrl;
        _model.Text = s.Model;
        _apiKey.Text = SettingsStore.GetApiKey(s);
        _fallback.Text = string.Join(", ", s.FallbackModels);
        _proxy.Text = s.ProxyUrl;
        _extra.Text = s.ExtraInstructions;
        _ignored.Text = string.Join(Environment.NewLine, s.IgnoredWords);
        _excluded.Text = string.Join(Environment.NewLine, s.ExcludedProcesses);
        _mode.SelectedIndex = s.Mode == CorrectionMode.Conservative ? 0 : 1;
        _noSel.SelectedIndex = s.NoSelection == NoSelectionMode.Off ? 0 : 1;
        _timeout.Value = Math.Clamp(s.TimeoutSeconds, 5, 180);
        _maxChars.Value = Math.Clamp(s.MaxChars, 200, 20000);
        _idle.Value = Math.Clamp(s.AutoCheckIdleMs, 500, 10000);
        _auto.Checked = s.AutoCheckSentences;
        _hint.Text = ProviderPresets.Find(s.Provider)?.Hint ?? "";
        _hkNextConn.Text = s.HotkeyNextConnection;
        _loading = false;

        _conns = s.Connections.Select(c => c.Clone()).ToList();
        _activeConnId = s.ActiveConnectionId;
        if (_conns.Count == 0) { _conns.Add(s.ToConnection("Основное")); _activeConnId = _conns[0].Id; }
        RefillConnectionCombo();
    }

    // ---------------------------------------------------------------- подключения к моделям

    private static Button MakeConnButton(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 6, 4) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void RefillConnectionCombo()
    {
        _switchingConn = true;
        _conn.Items.Clear();
        foreach (var c in _conns) _conn.Items.Add(c.Name);
        int i = _conns.FindIndex(c => c.Id == _activeConnId);
        _conn.SelectedIndex = i >= 0 ? i : 0;
        _activeConnId = _conns[_conn.SelectedIndex].Id;
        _switchingConn = false;
    }

    /// <summary>Поля формы → выбранное подключение.</summary>
    private void CommitFields()
    {
        var c = _conns.FirstOrDefault(x => x.Id == _activeConnId);
        if (c == null) return;
        c.Provider = _provider.SelectedItem as string ?? ProviderPresets.CustomName;
        c.BaseUrl = _baseUrl.Text.Trim();
        c.Model = _model.Text.Trim();
        c.FallbackModels = _fallback.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        c.ApiKeyProtected = SettingsStore.ProtectKey(_apiKey.Text);
        c.ProxyUrl = _proxy.Text.Trim();
        c.RaceModels = _race.Checked;
        c.TimeoutSeconds = (int)_timeout.Value;
    }

    /// <summary>Выбранное подключение → поля формы.</summary>
    private void LoadConnectionFields(LlmConnection c)
    {
        bool was = _loading;
        _loading = true;
        _provider.SelectedItem = ProviderPresets.Find(c.Provider)?.Name ?? ProviderPresets.CustomName;
        _baseUrl.Text = c.BaseUrl;
        _model.Text = c.Model;
        _apiKey.Text = SettingsStore.UnprotectKey(c.ApiKeyProtected);
        _fallback.Text = string.Join(", ", c.FallbackModels);
        _proxy.Text = c.ProxyUrl;
        _race.Checked = c.RaceModels;
        _timeout.Value = Math.Clamp(c.TimeoutSeconds, 5, 180);
        _hint.Text = ProviderPresets.Find(c.Provider)?.Hint ?? "";
        _loading = was;
    }

    private void OnConnectionSelected()
    {
        if (_switchingConn || _conn.SelectedIndex < 0) return;
        CommitFields();                                   // правки прежнего подключения сохраняем в него
        var next = _conns[_conn.SelectedIndex];
        _activeConnId = next.Id;
        LoadConnectionFields(next);
    }

    private string UniqueName(string name)
    {
        string candidate = name;
        for (int n = 2; _conns.Any(c => string.Equals(c.Name, candidate, StringComparison.CurrentCultureIgnoreCase)); n++)
            candidate = $"{name} ({n})";
        return candidate;
    }

    /// <summary>Создаёт новое подключение из текущих значений полей; прежнее остаётся таким, каким было сохранено.</summary>
    private void OnAddConnection()
    {
        var name = TextPrompt.Ask(this, "Новое подключение", "Название подключения:", _model.Text.Trim().Length > 0 ? _model.Text.Trim() : "Новое");
        if (name == null) return;

        var c = new LlmConnection { Name = UniqueName(name) };
        _conns.Add(c);
        _activeConnId = c.Id;
        CommitFields();                                   // заполняем новое подключение значениями из формы
        RefillConnectionCombo();
    }

    private void OnRenameConnection()
    {
        var c = _conns.FirstOrDefault(x => x.Id == _activeConnId);
        if (c == null) return;
        var name = TextPrompt.Ask(this, "Переименовать подключение", "Название подключения:", c.Name);
        if (name == null) return;
        c.Name = name;
        RefillConnectionCombo();
    }

    private void OnDeleteConnection()
    {
        if (_conns.Count <= 1)
        {
            MessageBox.Show(this, "Нельзя удалить единственное подключение.", "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var c = _conns.First(x => x.Id == _activeConnId);
        if (MessageBox.Show(this, $"Удалить подключение «{c.Name}»?", "PuntoAI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        _conns.Remove(c);
        _activeConnId = _conns[0].Id;
        RefillConnectionCombo();
        LoadConnectionFields(_conns[0]);
    }

    private void OnProviderChanged()
    {
        if (_loading) return;
        var preset = ProviderPresets.Find(_provider.SelectedItem as string);
        if (preset == null) return;
        _hint.Text = preset.Hint;
        if (preset.Name != ProviderPresets.CustomName)
        {
            _baseUrl.Text = preset.BaseUrl;
            _model.Text = preset.Model;
            _fallback.Text = string.Join(", ", preset.FallbackList);
        }
    }

    private static string[] Lines(string text) =>
        text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private AppSettings Collect()
    {
        var s = _original.Clone();
        s.EnableLayoutSwitcher = _layout.Checked;
        s.StartWithWindows = _startup.Checked;
        s.HotkeyAiCorrection = _hkAi.Text.Trim();
        s.HotkeyConvertLastWord = _hkLast.Text.Trim();
        s.HotkeyConvertSelection = _hkSel.Text.Trim();
        s.HotkeyToggleAuto = _hkToggle.Text.Trim();
        s.HotkeySearchYandex = _hkYandex.Text.Trim();
        s.HotkeySearchGoogle = _hkGoogle.Text.Trim();
        s.SwitchLayoutByRightCtrl = _rctrl.Checked;
        s.RaceModels = _race.Checked;
        s.HybridOfflineFirst = _hybrid.Checked;
        s.GuardRiskyChanges = _guard.Checked;
        s.HotkeyOfflineCheck = _hkOffline.Text.Trim();
        s.HotkeyOnlineCheck = _hkOnline.Text.Trim();
        s.OnlineService = OnlineServices[Math.Max(0, _onlineService.SelectedIndex)].Service;
        s.LanguageToolUrl = string.IsNullOrWhiteSpace(_ltUrl.Text) ? LanguageToolClient.PublicUrl : _ltUrl.Text.Trim();
        s.OnlineLanguage = OnlineLanguages[Math.Max(0, _onlineLang.SelectedIndex)].Code;
        s.LanguageToolSkipStyle = _ltSkipStyle.Checked;
        s.LanguageToolIgnoredRules = Lines(_ltRules.Text);
        s.HotkeyTextTools = _hkTools.Text.Trim();
        s.HotkeyClipboard = _hkClip.Text.Trim();
        s.FixTwoInitialCaps = _fixTwo.Checked;
        s.FixStuckCapsLock = _fixStuck.Checked;
        s.ClipboardEnabled = _clipEnabled.Checked;
        s.ClipboardPersist = _clipPersist.Checked;
        s.ClipboardSaveImages = _clipImages.Checked;
        s.ClipboardNewestAtBottom = _clipNewestBottom.Checked;
        s.ClipboardHistoryLimit = (int)_clipLimit.Value;
        s.Provider = _provider.SelectedItem as string ?? ProviderPresets.CustomName;
        s.BaseUrl = _baseUrl.Text.Trim();
        s.Model = _model.Text.Trim();
        SettingsStore.SetApiKey(s, _apiKey.Text);
        s.FallbackModels = _fallback.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        s.ProxyUrl = _proxy.Text.Trim();
        s.ExtraInstructions = _extra.Text.Trim();
        s.IgnoredWords = Lines(_ignored.Text);
        s.ExcludedProcesses = Lines(_excluded.Text);
        s.Mode = _mode.SelectedIndex == 0 ? CorrectionMode.Conservative : CorrectionMode.WithGrammar;
        s.NoSelection = _noSel.SelectedIndex == 0 ? NoSelectionMode.Off : NoSelectionMode.SelectLine;
        s.TimeoutSeconds = (int)_timeout.Value;
        s.MaxChars = (int)_maxChars.Value;
        s.AutoCheckIdleMs = (int)_idle.Value;
        s.AutoCheckSentences = _auto.Checked;
        s.HotkeyNextConnection = _hkNextConn.Text.Trim();

        // Подключения: правки текущего сохраняем в него и делаем его рабочим.
        CommitFields();
        s.Connections = _conns.Select(c => c.Clone()).ToList();
        s.ApplyConnection(s.Connections.First(c => c.Id == _activeConnId));
        return s;
    }

    private void OnSave()
    {
        var s = Collect();
        var hotkeys = new (string Name, string Value, bool Required)[]
        {
            ("AI-коррекция", s.HotkeyAiCorrection, true),
            ("конвертация слова", s.HotkeyConvertLastWord, true),
            ("конвертация выделения", s.HotkeyConvertSelection, true),
            ("вкл/выкл автопереключения", s.HotkeyToggleAuto, false),
            ("поиск в Яндексе", s.HotkeySearchYandex, false),
            ("поиск в Google", s.HotkeySearchGoogle, false),
            ("офлайн-проверка опечаток", s.HotkeyOfflineCheck, false),
            ("онлайн-проверка (LanguageTool / Яндекс Спеллер)", s.HotkeyOnlineCheck, false),
            ("меню операций над текстом", s.HotkeyTextTools, false),
            ("окно буфера обмена", s.HotkeyClipboard, false),
            ("следующее подключение", s.HotkeyNextConnection, false),
        };
        foreach (var (name, value, required) in hotkeys)
        {
            if (value.Length == 0 && !required) continue; // необязательные можно очистить (Esc в поле)
            if (!HotkeyGesture.TryParse(value, out _))
            {
                MessageBox.Show(this, $"Горячая клавиша «{name}» задана неверно или пуста.", "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        var used = hotkeys.Where(h => h.Value.Length > 0).Select(h => h.Value.ToLowerInvariant()).ToList();
        if (used.Count != used.Distinct().Count())
        {
            MessageBox.Show(this, "Горячие клавиши не должны совпадать.", "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (s.AutoCheckSentences && !_original.AutoCheckSentences)
        {
            var answer = MessageBox.Show(this,
                "Автопроверка будет отправлять набираемые предложения стороннему сервису без нажатия горячей клавиши.\n" +
                "Не включайте её, если вы вводите пароли или конфиденциальные данные (для этого есть список «не слушать приложения»).\n\nВключить?",
                "PuntoAI", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
        }
        Result = s;
        DialogResult = DialogResult.OK;
    }

    private async void OnTestClick(object? sender, EventArgs e)
    {
        _test.Enabled = false;
        try
        {
            var tmp = Collect();
            using var client = new LlmClient(SettingsStore.ToLlmOptions(tmp));
            var r = await client.CorrectAsync("Превет, как дила?");
            MessageBox.Show(this, $"Подключение работает.\nМодель: {r.Model}\nОтвет на тест: {r.Text}", "PuntoAI", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PuntoAI — ошибка подключения", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _test.Enabled = true;
        }
    }
}
