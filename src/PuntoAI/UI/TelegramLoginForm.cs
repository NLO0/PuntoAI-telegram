using System.Text.Json.Nodes;
using PuntoAI.Core.Spelling;
using PuntoAI.Services;

namespace PuntoAI.UI;

internal sealed class TelegramLoginForm : Form
{
    private readonly TelegramAiClient _tg = TelegramAiClient.Shared;
    private readonly TextBox _apiId = new(), _apiHash = new() { UseSystemPasswordChar = true }, _proxy = new(), _input = new();
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(420, 0) };
    private readonly Button _next = new() { Text = "Подключиться", AutoSize = true };
    private readonly Button _logout = new() { Text = "Выйти из аккаунта", AutoSize = true };

    public TelegramLoginForm()
    {
        Text = "Вход в Telegram";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;

        var store = TelegramStore.Load();
        _apiId.Text = store.ApiId > 0 ? store.ApiId.ToString() : "";
        _apiHash.Text = SettingsStore.UnprotectKey(store.ApiHashProtected);
        _proxy.Text = SettingsStore.UnprotectKey(store.ProxyProtected);

        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(12) };
        void Add(string? label, Control c)
        {
            if (label != null) panel.Controls.Add(new Label { Text = label, AutoSize = true });
            if (c is TextBox) c.Width = 420;
            panel.Controls.Add(c);
        }
        Add("api_id (my.telegram.org)", _apiId);
        Add("api_hash", _apiHash);
        Add("Прокси: socks5://, http:// или ссылка tg://proxy (пусто — напрямую)", _proxy);
        Add(null, _status);
        Add("Телефон / код / пароль — по подсказке выше", _input);
        Add(null, _next);
        Add(null, _logout);
        Controls.Add(panel);
        AcceptButton = _next;

        _next.Click += async (_, _) => await NextAsync();
        _logout.Click += async (_, _) => await RunAsync(() => _tg.SendAsync(new JsonObject { ["@type"] = "logOut" }));
        _tg.StateChanged += OnState;
        _tg.Failed += OnFailed;
        FormClosed += (_, _) => { _tg.StateChanged -= OnState; _tg.Failed -= OnFailed; };
        Show(_tg.State);
    }

    private void OnState(string state) { if (IsHandleCreated) BeginInvoke(() => Show(state)); }
    private void OnFailed(string message) { if (IsHandleCreated) BeginInvoke(() => _status.Text = message); }

    private void Show(string state)
    {
        _status.Text = state switch
        {
            "" => "Заполните поля и нажмите «Подключиться».",
            "authorizationStateWaitPhoneNumber" => "Введите номер телефона в формате +7…",
            "authorizationStateWaitCode" => "Введите код из Telegram или SMS.",
            "authorizationStateWaitPassword" => "Введите пароль двухэтапной аутентификации.",
            "authorizationStateWaitEmailAddress" => "Введите адрес электронной почты.",
            "authorizationStateWaitEmailCode" => "Введите код из письма.",
            "authorizationStateReady" => "Вход выполнен. Выберите сервис «Telegram AI» в настройках.",
            _ => "Подождите… (" + state + ")",
        };
        _next.Text = state == "" ? "Подключиться" : state == "authorizationStateReady" ? "Применить настройки" : "Далее";
        _input.Clear();
        _input.UseSystemPasswordChar = state == "authorizationStateWaitPassword";
        _logout.Enabled = state == "authorizationStateReady";
    }

    private async Task NextAsync()
    {
        string v = _input.Text.Trim();
        await RunAsync(async () =>
        {
            // Изменили api_id, api_hash или прокси — перезапускаем клиент с новыми данными.
            var saved = TelegramStore.Load();
            bool changed = _apiId.Text.Trim() != saved.ApiId.ToString()
                || _apiHash.Text.Trim() != SettingsStore.UnprotectKey(saved.ApiHashProtected)
                || _proxy.Text.Trim() != SettingsStore.UnprotectKey(saved.ProxyProtected);
            if (changed && _tg.State != "") await Task.Run(_tg.Close);
            if (_tg.State == "")
            {
                TelegramAiClient.ParseProxy(_proxy.Text);
                var store = TelegramStore.Load();
                store.ApiId = int.TryParse(_apiId.Text.Trim(), out var id) ? id : 0;
                store.ApiHashProtected = SettingsStore.ProtectKey(_apiHash.Text);
                store.ProxyProtected = SettingsStore.ProtectKey(_proxy.Text);
                store.Save();
                _tg.Start(store.ToConfig());
                return;
            }
            JsonObject? request = _tg.State switch
            {
                "authorizationStateWaitPhoneNumber" => new() { ["@type"] = "setAuthenticationPhoneNumber", ["phone_number"] = v },
                "authorizationStateWaitCode" => new() { ["@type"] = "checkAuthenticationCode", ["code"] = v },
                "authorizationStateWaitPassword" => new() { ["@type"] = "checkAuthenticationPassword", ["password"] = _input.Text },
                "authorizationStateWaitEmailAddress" => new() { ["@type"] = "setAuthenticationEmailAddress", ["email_address"] = v },
                "authorizationStateWaitEmailCode" => new() { ["@type"] = "checkAuthenticationEmailCode", ["code"] = new JsonObject { ["@type"] = "emailAddressAuthenticationCode", ["code"] = v } },
                _ => null,
            };
            if (request != null) await _tg.SendAsync(request);
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        UseWaitCursor = true;
        try { await action(); }
        catch (Exception ex) { _status.Text = ex.Message; }
        finally { UseWaitCursor = false; }
    }
}
