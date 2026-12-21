using PuntoAI.Core.Ai;
using PuntoAI.Core.Diff;
using PuntoAI.Core.Layout;
using PuntoAI.Core.Spelling;
using PuntoAI.Core.Settings;
using PuntoAI.Input;
using PuntoAI.Native;
using PuntoAI.UI;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

internal enum CheckKind
{
    /// <summary>Языковая модель (OpenAI-совместимый API).</summary>
    Ai,
    /// <summary>Мгновенная проверка опечаток по встроенному словарю.</summary>
    Offline,
    /// <summary>Онлайн-сервис проверки, выбранный в настройках: LanguageTool или Яндекс Спеллер.</summary>
    Online,
}

/// <summary>Сценарий AI-коррекции: взять текст → получить исправление → показать diff → вставить после подтверждения.</summary>
internal sealed class CorrectionController
{
    private readonly Func<AppSettings> _settings;
    private readonly Action<string, bool> _notify;   // (текст, это ошибка?)
    private readonly Action _openSettings;
    private bool _busy;
    private (string Original, CorrectionResult Result)? _cache;

    public CorrectionController(Func<AppSettings> settings, Action<string, bool> notify, Action openSettings)
    {
        _settings = settings;
        _notify = notify;
        _openSettings = openSettings;
    }

    /// <summary>После смены подключения результаты, подготовленные прежней моделью, не используем.</summary>
    public void ClearCache() => _cache = null;

    private static bool IsConfigured(AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.BaseUrl) || string.IsNullOrWhiteSpace(s.Model)) return false;
        var preset = ProviderPresets.Find(s.Provider);
        bool needsKey = preset?.NeedsKey ?? false;
        return !needsKey || !string.IsNullOrEmpty(s.ApiKeyProtected);
    }

    /// <summary>Проверка выделенного текста выбранным способом: модель, офлайн-словарь или онлайн-сервис (LanguageTool / Яндекс Спеллер).</summary>
    public async Task RunAsync(CheckKind kind = CheckKind.Ai)
    {
        if (_busy) return;
        _busy = true;
        bool selectedByUs = false;
        IntPtr target = IntPtr.Zero;
        try
        {
            var s = _settings();
            if (kind == CheckKind.Ai && !IsConfigured(s))
            {
                _notify("Сначала укажите API-ключ и модель в настройках.", true);
                _openSettings();
                return;
            }

            target = GetForegroundWindow();
            await Native.KeyState.WaitModifiersReleasedAsync();

            var cap = await ClipboardService.CaptureSelectionAsync(s.NoSelection == NoSelectionMode.SelectLine);
            selectedByUs = cap.SelectedLine;
            if (string.IsNullOrWhiteSpace(cap.Text))
            {
                _notify("Нет выделенного текста (или курсор в начале строки).", false);
                return;
            }

            string original = cap.Text;
            if (original.Length > s.MaxChars)
            {
                _notify($"Текст слишком длинный: {original.Length} > {s.MaxChars} символов. Выделите фрагмент поменьше.", true);
                return;
            }

            CorrectionResult? result = null;
            if (kind == CheckKind.Offline)
            {
                string original0 = original;
                result = await Task.Run(() => new CorrectionResult(new SpellFixer().Fix(original0), "офлайн-словарь (только опечатки)"));
            }
            else if (kind == CheckKind.Online)
            {
                try
                {
                    OnlineCheckResult r;
                    string label;
                    if (s.OnlineService == OnlineSpellService.YandexSpeller)
                    {
                        _notify("Проверяю в Яндекс Спеллере…", false);
                        r = await YandexSpellerClient.CheckAsync(original, SettingsStore.ToYandexSpellerOptions(s));
                        label = "Яндекс Спеллер (только орфография, speller.yandex.net)";
                    }
                    else if (s.OnlineService == OnlineSpellService.TelegramAi)
                    {
                        _notify("Проверяю в Telegram AI…", false);
                        r = await TelegramAiClient.Shared.FixAsync(original, TelegramStore.Load().ToConfig(), s.TimeoutSeconds);
                        label = "Telegram AI («Исправить»)";
                    }
                    else
                    {
                        _notify("Проверяю в LanguageTool…", false);
                        r = await LanguageToolClient.CheckAsync(original, SettingsStore.ToLanguageToolOptions(s));
                        label = $"LanguageTool ({r.Language}, онлайн, languagetool.org)";
                    }
                    result = new CorrectionResult(r.Text, r.Note.Length > 0 ? label + " — " + r.Note : label);
                }
                catch (OnlineSpellException ex)
                {
                    Log.Info("online-spell: " + ex.Message);
                    _notify(ex.Message, true);
                    return;
                }
            }
            else if (_cache is { } c && Same(c.Original, original)) result = c.Result;   // уже проверено в фоне
            if (result == null)
            {
                _notify("Проверяю текст…", false);
                result = await CallAsync(s, original, silent: false);
                if (result == null) return;
            }

            var parts = DiffEngine.Compute(original, result.Text);
            if (DiffEngine.CountChanges(parts) == 0)
            {
                if (s.ShowNoChangesToast) _notify("Ошибок не найдено.", false);
                return;
            }

            // Для слабых моделей: рискованные правки показываем, но не отмечаем.
            bool[]? initial = null;
            if (s.GuardRiskyChanges && (kind == CheckKind.Ai || (kind == CheckKind.Online && s.OnlineService == OnlineSpellService.TelegramAi)))
            {
                var dict = WordDictionary.Default;
                initial = parts.Where(p => p.Kind == DiffKind.Change).Select(p => ChangeGuard.IsSafe(p, dict)).ToArray();
            }

            using var dlg = new ConfirmForm(original, parts, $"Модель: {result.Model}", DiffEngine.ChangeRatio(parts), initial);
            var answer = dlg.ShowDialog();
            if (answer != DialogResult.OK || dlg.ResultText == null) return;

            ForegroundHelper.Force(target);
            await Task.Delay(150);
            await ClipboardService.PasteAsync(dlg.ResultText);
            selectedByUs = false;
            _cache = null;
        }
        catch (Exception ex)
        {
            Log.Error("ai-correction", ex);
            _notify("Ошибка: " + ex.Message, true);
        }
        finally
        {
            if (selectedByUs)
            {
                // Отмена: убираем выделение, которое поставили мы (стрелка вправо — курсор остаётся на месте).
                try { ForegroundHelper.Force(target); await Task.Delay(80); TextInjector.Key(VK_RIGHT); } catch { /* ignore */ }
            }
            _busy = false;
        }
    }

    /// <summary>Фоновая проверка завершённого предложения (режим «в реальном времени»). Только готовит результат и уведомляет.</summary>
    public async Task AutoCheckAsync(string text)
    {
        var s = _settings();
        if (_busy || !s.AutoCheckSentences || !IsConfigured(s) || text.Length > s.MaxChars) return;
        try
        {
            var result = await CallAsync(s, text, silent: true);
            if (result == null) return;
            int changes = DiffEngine.CountChanges(DiffEngine.Compute(text, result.Text));
            if (changes == 0) return;
            _cache = (text, result);
            _notify($"Найдено исправлений: {changes}. Нажмите {s.HotkeyAiCorrection}, чтобы посмотреть.", false);
        }
        catch (Exception ex)
        {
            Log.Error("auto-check", ex);
        }
    }

    private async Task<CorrectionResult?> CallAsync(AppSettings s, string text, bool silent)
    {
        try
        {
            // Гибрид: очевидные опечатки исправляем офлайн (мгновенно), модели достаётся меньше работы.
            string input = text;
            if (s.HybridOfflineFirst)
            {
                string t0 = text;
                input = await Task.Run(() => new SpellFixer().Fix(t0));
            }

            using var client = new LlmClient(SettingsStore.ToLlmOptions(s));
            var res = await client.CorrectAsync(input);
            return s.HybridOfflineFirst ? res with { Model = res.Model + " + словарь" } : res;
        }
        catch (LlmException ex)
        {
            Log.Info("llm: " + ex.Message);
            if (!silent) _notify(ex.Message, true);
            return null;
        }
    }

    private static bool Same(string a, string b) => a.TrimEnd() == b.TrimEnd();
}
