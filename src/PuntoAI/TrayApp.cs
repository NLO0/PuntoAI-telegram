using System.Diagnostics;
using PuntoAI.Core.Layout;
using PuntoAI.Core.Settings;
using PuntoAI.Core.Spelling;
using PuntoAI.Input;
using PuntoAI.Native;
using PuntoAI.Services;
using PuntoAI.UI;

namespace PuntoAI;

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly InputProcessor _input = new();
    private readonly CorrectionController _controller;
    private readonly SearchService _search;
    private readonly ClipboardMonitor _clipMonitor;
    private readonly ClipboardController _clip;
    private readonly TextToolsController _textTools;
    private readonly ToolStripMenuItem _autoItem;
    private readonly ToolStripMenuItem _onlineItem = new();
    private readonly ToolStripMenuItem _connMenu = new("Подключение к модели");
    private readonly System.Windows.Forms.Timer _iconTimer = new() { Interval = 300 };
    private AppSettings _settings;
    private bool _settingsOpen;

    private LayoutKind? _lastLayout;
    private string? _lastCode;
    private bool _lastOn;

    public TrayApp()
    {
        _settings = SettingsStore.Load(out bool existed);
        Task.Run(WordDictionary.Preload); // словари слов грузим в фоне
        _controller = new CorrectionController(() => _settings, Notify, OpenSettings);
        _search = new SearchService(() => _settings, Notify);
        _clipMonitor = new ClipboardMonitor(() => _settings);
        _clip = new ClipboardController(_clipMonitor, () => _settings, Notify);
        _textTools = new TextToolsController(Notify);

        _autoItem = new ToolStripMenuItem("Автопереключение раскладки") { CheckOnClick = true, Checked = _settings.EnableLayoutSwitcher };
        _autoItem.CheckedChanged += (_, _) =>
        {
            _settings.EnableLayoutSwitcher = _autoItem.Checked;
            SettingsStore.Save(_settings);
            _input.ApplySettings(_settings);
            RefreshIcon(force: true);
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Проверить текст (AI)", null, (_, _) => _ = _controller.RunAsync());
        menu.Items.Add("Быстрая проверка опечаток (офлайн)", null, (_, _) => _ = _controller.RunAsync(CheckKind.Offline));
        _onlineItem.Click += (_, _) => _ = _controller.RunAsync(CheckKind.Online);
        RefreshOnlineItem();
        menu.Items.Add(_onlineItem);
        menu.Items.Add("Буфер обмена и шаблоны…", null, (_, _) => _clip.Show());
        menu.Items.Add(_connMenu);
        RebuildConnectionMenu();
        menu.Items.Add(_autoItem);
        menu.Items.Add("Настройки…", null, (_, _) => OpenSettings());
        menu.Items.Add("Папка настроек и логов", null, (_, _) => Process.Start("explorer.exe", SettingsStore.Dir));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());

        _tray = new NotifyIcon { Icon = TrayIcons.Get(LayoutKind.English, null, true), Text = "PuntoAI", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => OpenSettings();

        _input.AiCorrectionRequested += () => _ = _controller.RunAsync();
        _input.AutoCheckRequested += text => _ = _controller.AutoCheckAsync(text);
        _input.ToggleAutoRequested += () => _autoItem.Checked = !_autoItem.Checked;
        _input.SearchRequested += engine => _ = _search.RunAsync(engine);
        _input.OfflineCheckRequested += () => _ = _controller.RunAsync(CheckKind.Offline);
        _input.OnlineCheckRequested += () => _ = _controller.RunAsync(CheckKind.Online);
        _input.TextToolsRequested += () => _ = _textTools.ShowAsync();
        _input.ClipboardWindowRequested += _clip.Show;
        _input.NextConnectionRequested += CycleConnection;
        _input.ApplySettings(_settings);

        try
        {
            _input.Start();
        }
        catch (Exception ex)
        {
            Log.Error("hook-install", ex);
            Notify("Не удалось установить перехват клавиатуры.", true);
        }

        _iconTimer.Tick += (_, _) => RefreshIcon();
        _iconTimer.Start();
        RefreshIcon(force: true);

        if (!existed)
        {
            Notify($"PuntoAI запущен. AI-коррекция: {_settings.HotkeyAiCorrection}. Укажите API-ключ в настройках.", false);
            OpenSettings();
        }
    }

    /// <summary>Значок = флаг текущей раскладки активного окна; серый и перечёркнутый, если автопереключение выключено.</summary>
    private void RefreshIcon(bool force = false)
    {
        if (!force && ForegroundInfo.IsOwnWindow()) return;

        var layout = LayoutHelper.GetCurrent();
        string? code = layout == LayoutKind.Other ? LayoutHelper.GetLangCode() : null;
        bool on = _settings.EnableLayoutSwitcher;
        if (!force && layout == _lastLayout && code == _lastCode && on == _lastOn) return;

        _lastLayout = layout;
        _lastCode = code;
        _lastOn = on;
        _tray.Icon = TrayIcons.Get(layout, code, on);

        string name = layout switch { LayoutKind.Russian => "RU", LayoutKind.English => "EN", _ => code ?? "?" };
        _tray.Text = $"PuntoAI: {name}, автопереключение {(on ? "вкл" : "выкл")}";
    }

    private void RefreshOnlineItem() =>
        _onlineItem.Text = "Проверить текст (онлайн: " + (_settings.OnlineService switch { OnlineSpellService.YandexSpeller => "Яндекс Спеллер", OnlineSpellService.TelegramAi => "Telegram AI", _ => "LanguageTool" }) + ")";

    private void RebuildConnectionMenu()
    {
        _connMenu.DropDownItems.Clear();
        foreach (var c in _settings.Connections)
        {
            string id = c.Id;
            var item = new ToolStripMenuItem(c.Name)
            {
                Checked = id == _settings.ActiveConnectionId,
                ToolTipText = $"{c.Model} — {c.BaseUrl}",
            };
            item.Click += (_, _) => SwitchConnection(id);
            _connMenu.DropDownItems.Add(item);
        }
        _connMenu.Text = "Подключение к модели: " + (_settings.ActiveConnection?.Name ?? "—");
    }

    private void SwitchConnection(string id)
    {
        var c = _settings.Connections.FirstOrDefault(x => x.Id == id);
        if (c == null || id == _settings.ActiveConnectionId) return;

        _settings.ApplyConnection(c);
        SettingsStore.Save(_settings);
        _controller.ClearCache();
        RebuildConnectionMenu();
        Notify($"Подключение: {c.Name} ({c.Model})", false);
    }

    private void CycleConnection()
    {
        var list = _settings.Connections;
        if (list.Count < 2) return;
        int i = list.FindIndex(c => c.Id == _settings.ActiveConnectionId);
        SwitchConnection(list[(i + 1) % list.Count].Id);
    }

    private void Notify(string text, bool isError) =>
        _tray.ShowBalloonTip(3500, "PuntoAI", text, isError ? ToolTipIcon.Error : ToolTipIcon.Info);

    private void OpenSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try
        {
            using var form = new SettingsForm(_settings);
            if (form.ShowDialog() != DialogResult.OK) return;

            _settings = form.Result;
            SettingsStore.Save(_settings);
            _input.ApplySettings(_settings);
            _clipMonitor.ApplySettings(_settings);
            _controller.ClearCache();
            RebuildConnectionMenu();
            RefreshOnlineItem();
            _autoItem.Checked = _settings.EnableLayoutSwitcher;
            RefreshIcon(force: true);
            try { Autostart.Set(_settings.StartWithWindows); } catch (Exception ex) { Log.Error("autostart", ex); }
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            PuntoAI.Core.Spelling.TelegramAiClient.Shared.Close();
            _iconTimer.Stop();
            _iconTimer.Dispose();
            _input.Dispose();
            _clip.Dispose();
            _clipMonitor.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }
}
