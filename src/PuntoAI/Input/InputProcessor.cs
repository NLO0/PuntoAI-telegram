using System.Text;
using PuntoAI.Core.Input;
using PuntoAI.Core.Layout;
using PuntoAI.Core.Settings;
using PuntoAI.Native;
using PuntoAI.Services;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Input;

/// <summary>
/// Следит за набором: ведёт буфер текущего слова, автоматически исправляет раскладку по пробелу,
/// обрабатывает горячие клавиши (ручная смена раскладки, вызов AI-коррекции).
/// Работает целиком в UI-потоке (колбэк хука приходит туда же).
/// </summary>
internal sealed class InputProcessor : IDisposable
{
    private readonly KeyboardHook _hook = new();
    private readonly Control _ui = new();

    // Слово как последовательность символов EN-раскладки (по физическим клавишам).
    private readonly StringBuilder _word = new();
    private readonly List<(int Vk, bool Upper)> _wmeta = new();   // клавиши слова и регистр букв (как видит пользователь)
    private List<(int Vk, bool Upper)> _lastMeta = new();
    private string _last = "";      // последнее законченное слово
    private string _delims = "";    // пробелы после него

    // Фактический текст текущей строки — только для режима автопроверки предложений.
    private readonly StringBuilder _line = new();
    private string _lastChecked = "";
    private System.Windows.Forms.Timer? _idle;

    private long _keys;
    private AppSettings _s = new();
    private WordDetector _detector = new();
    private HotkeyGesture _hkAi, _hkLast, _hkSel, _hkToggle, _hkYandex, _hkGoogle, _hkOffline, _hkOnline, _hkTools, _hkClip, _hkNextConn;
    private PendingAuto? _pending;
    private bool _rctrlArmed;

    public event Action? AiCorrectionRequested;
    public event Action<string>? AutoCheckRequested;
    public event Action? ToggleAutoRequested;
    public event Action<SearchEngine>? SearchRequested;
    public event Action? OfflineCheckRequested;
    public event Action? OnlineCheckRequested;
    public event Action? TextToolsRequested;
    public event Action? ClipboardWindowRequested;
    public event Action? NextConnectionRequested;

    /// <summary>Нажатия, сделанные пользователем, пока шла автозамена предыдущего слова.</summary>
    private sealed class PendingAuto
    {
        public bool Broken;
        public readonly List<(int Vk, bool Shift)> Extra = new();
    }

    public InputProcessor()
    {
        _ = _ui.Handle; // принудительно создаём дескриптор, чтобы работал BeginInvoke
        _hook.KeyDown = OnKeyDown;
        _hook.MouseClick = () => { _rctrlArmed = false; if (_pending != null) _pending.Broken = true; ResetAll(); };
        _hook.KeyUp = OnKeyUp;
    }

    public void Start() => _hook.Install();

    public void ApplySettings(AppSettings s)
    {
        _s = s;
        _detector = new WordDetector(s.IgnoredWords);
        HotkeyGesture.TryParse(s.HotkeyAiCorrection, out _hkAi);
        HotkeyGesture.TryParse(s.HotkeyConvertLastWord, out _hkLast);
        HotkeyGesture.TryParse(s.HotkeyConvertSelection, out _hkSel);
        HotkeyGesture.TryParse(s.HotkeyToggleAuto, out _hkToggle);
        HotkeyGesture.TryParse(s.HotkeySearchYandex, out _hkYandex);
        HotkeyGesture.TryParse(s.HotkeySearchGoogle, out _hkGoogle);
        HotkeyGesture.TryParse(s.HotkeyOfflineCheck, out _hkOffline);
        HotkeyGesture.TryParse(s.HotkeyOnlineCheck, out _hkOnline);
        HotkeyGesture.TryParse(s.HotkeyTextTools, out _hkTools);
        HotkeyGesture.TryParse(s.HotkeyClipboard, out _hkClip);
        HotkeyGesture.TryParse(s.HotkeyNextConnection, out _hkNextConn);
        if (!s.AutoCheckSentences)
        {
            _idle?.Stop();
            _line.Clear();
        }
    }

    private void Post(Action a) => _ui.BeginInvoke(a);

    private bool TryHotkey(HotkeyGesture g, KeyEvent k, Action action)
    {
        if (!g.Matches(k.Vk, k.Ctrl, k.Alt, k.Shift, k.Win)) return false;
        bool alt = g.Alt;
        // Alt, отпущенный без другой клавиши, активирует меню приложения — гасим это «пустой» клавишей.
        Post(() => { if (alt) TextInjector.Key(VK_MASK); action(); });
        return true;
    }

    private void OnKeyUp(KeyEvent k)
    {
        // Одиночное нажатие правого Ctrl (без других клавиш и кликов между нажатием и отпусканием).
        if (k.Vk != 0xA3 || !_rctrlArmed) return;
        _rctrlArmed = false;
        if (_s.SwitchLayoutByRightCtrl) Post(ToggleLayout);
    }

    private static void ToggleLayout() =>
        LayoutHelper.Switch(LayoutHelper.GetCurrent() == LayoutKind.Russian ? LayoutKind.English : LayoutKind.Russian);

    private static bool IsModifier(int vk) =>
        vk is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5) or 0x5B or 0x5C or 0x14 or 0x90;

    private static bool IsResetKey(int vk) =>
        vk is 0x09 or 0x0D or 0x1B or (>= 0x21 and <= 0x28) or 0x2D or 0x2E or (>= 0x70 and <= 0x87);

    // ---------------------------------------------------------------- обработка клавиш

    private bool OnKeyDown(KeyEvent k)
    {
        if (k.Vk == 0xA3) // правый Ctrl: запоминаем, что он нажат «в одиночку»
        {
            if (!ForegroundInfo.IsOwnWindow()) _rctrlArmed = true;
            return false;
        }
        _rctrlArmed = false;

        if (IsModifier(k.Vk)) return false;
        if (ForegroundInfo.IsOwnWindow()) return false; // свои окна (настройки, диалог) не трогаем
        _keys++;

        if (TryHotkey(_hkAi, k, () => AiCorrectionRequested?.Invoke())) return true;
        if (TryHotkey(_hkSel, k, ConvertSelectionAsync)) return true;
        if (TryHotkey(_hkLast, k, ConvertLastWordAsync)) return true;
        if (TryHotkey(_hkToggle, k, () => ToggleAutoRequested?.Invoke())) return true;
        if (TryHotkey(_hkYandex, k, () => SearchRequested?.Invoke(SearchEngine.Yandex))) return true;
        if (TryHotkey(_hkGoogle, k, () => SearchRequested?.Invoke(SearchEngine.Google))) return true;
        if (TryHotkey(_hkOffline, k, () => OfflineCheckRequested?.Invoke())) return true;
        if (TryHotkey(_hkOnline, k, () => OnlineCheckRequested?.Invoke())) return true;
        if (TryHotkey(_hkTools, k, () => TextToolsRequested?.Invoke())) return true;
        if (TryHotkey(_hkClip, k, () => ClipboardWindowRequested?.Invoke())) return true;
        if (TryHotkey(_hkNextConn, k, () => NextConnectionRequested?.Invoke())) return true;

        if (_pending != null) TrackPending(k);

        // Любые Ctrl/Alt/Win-сочетания меняют текст непредсказуемо — сбрасываем буферы.
        if (k.Ctrl || k.Alt || k.Win) { ResetAll(); return false; }

        TrackLine(k);

        if (k.Vk == VK_BACK) { OnBackspace(); return false; }
        if (k.Vk == VK_SPACE) { OnSpace(); return false; }
        if (IsResetKey(k.Vk)) { ResetWord(); return false; }

        if (KeyChars.IsWordKey(k.Vk) && KeyChars.TryGetLatin(k.Vk, k.Shift, k.Caps, out var ch))
        {
            if (_delims.Length > 0) { _last = ""; _lastMeta = new(); _delims = ""; } // началось новое слово
            _word.Append(ch);
            bool upper = (k.Vk is >= 0x41 and <= 0x5A) ? char.IsUpper(ch) : (k.Shift ^ k.Caps);
            _wmeta.Add((k.Vk, upper));
        }
        else
        {
            ResetWord(); // цифры, дефис, скобки и т.п. — граница, слово не конвертируем
        }
        return false;
    }

    private void OnBackspace()
    {
        if (_word.Length > 0) { _word.Length--; _wmeta.RemoveAt(_wmeta.Count - 1); return; }
        if (_delims.Length > 0)
        {
            _delims = _delims[..^1];
            if (_delims.Length == 0)
            {
                _word.Append(_last);          // стёрли пробел — снова правим слово
                _wmeta.AddRange(_lastMeta);
                _last = "";
                _lastMeta = new();
            }
            return;
        }
        ResetWord();
    }

    private void TrackPending(KeyEvent k)
    {
        var p = _pending!;
        if (k.Ctrl || k.Alt || k.Win) { p.Broken = true; return; }
        if (KeyChars.IsWordKey(k.Vk) && KeyChars.TryGetLatin(k.Vk, k.Shift, k.Caps, out _)) p.Extra.Add((k.Vk, k.Shift));
        else p.Broken = true; // пробел, Backspace, цифры и т.д. — слишком сложно, ничего не стираем
    }

    private void OnSpace()
    {
        if (_word.Length == 0)
        {
            if (_last.Length > 0) _delims += " ";
            return;
        }

        string word = _word.ToString();
        var meta = new List<(int Vk, bool Upper)>(_wmeta);
        bool capsOn = (GetKeyState(VK_CAPITAL) & 1) != 0;
        _last = word;
        _lastMeta = meta;
        _delims = " ";
        _word.Clear();
        _wmeta.Clear();

        bool wantSwitch = _s.EnableLayoutSwitcher && _s.AutoSwitchOnSpace;
        bool wantCase = _s.FixTwoInitialCaps || _s.FixStuckCapsLock;
        if (!(wantSwitch || wantCase) || IsExcludedProcess()) return;
        if (!WordDictionary.IsReady) return; // словари ещё грузятся — не задерживаем нажатие клавиши

        var layout = LayoutHelper.GetCurrent();
        if (layout == LayoutKind.Other) return;

        var decision = wantSwitch ? _detector.Analyze(word, layout) : SwitchDecision.None;
        LayoutKind lang = decision.ShouldSwitch ? decision.Target : layout;
        int coreLen = decision.ShouldSwitch ? decision.CoreKeys.Length : WordDetector.SplitTail(word).Core.Length;
        var caseFix = wantCase ? TryCaseFix(meta, coreLen, lang, capsOn) : null;
        if (!decision.ShouldSwitch && caseFix == null) return;

        var pending = new PendingAuto();
        _pending = pending;
        Post(() => ApplyAutoAsync(word, meta, decision, caseFix, layout, capsOn, pending));
    }

    /// <summary>«ПРивет» / залипший CapsLock — только если слово в исправленном виде есть в словаре своего языка.</summary>
    private CaseFixResult? TryCaseFix(List<(int Vk, bool Upper)> meta, int coreLen, LayoutKind lang, bool capsOn)
    {
        if (coreLen < CaseFixer.MinLetters || coreLen > meta.Count) return null;
        var upper = meta.Take(coreLen).Select(m => m.Upper).ToArray();
        var fix = CaseFixer.Analyze(upper, capsOn, _s.FixTwoInitialCaps, _s.FixStuckCapsLock);
        if (fix == null) return null;

        string latinLower = BuildLatin(meta, coreLen, new bool[coreLen]);
        if (_s.IgnoredWords.Contains(latinLower, StringComparer.OrdinalIgnoreCase)) return null;
        string screen = lang == LayoutKind.Russian ? LayoutMap.EnToRu(latinLower) : latinLower;
        return WordDictionary.Default.IsKnown(screen, russian: lang == LayoutKind.Russian) ? fix : null;
    }

    /// <summary>Слово в символах EN-раскладки с заданным регистром (для словаря и запасного Unicode-ввода).</summary>
    private static string BuildLatin(List<(int Vk, bool Upper)> meta, int length, bool[]? upperOverride)
    {
        var sb = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            bool upper = upperOverride != null && i < upperOverride.Length ? upperOverride[i] : meta[i].Upper;
            sb.Append(KeyChars.TryGetLatin(meta[i].Vk, upper, false, out var c) ? c : '?');
        }
        return sb.ToString();
    }

    private async void ApplyAutoAsync(string word, List<(int Vk, bool Upper)> meta, SwitchDecision d, CaseFixResult? caseFix,
                                      LayoutKind layout, bool capsOn, PendingAuto pending)
    {
        try
        {
            bool switchLayout = d.ShouldSwitch;
            LayoutKind target = switchLayout ? d.Target : layout;
            int coreLen = switchLayout ? d.CoreKeys.Length : WordDetector.SplitTail(word).Core.Length;
            string tail = word[coreLen..];
            bool toggleCaps = caseFix?.ToggleCaps == true;
            bool capsAfter = toggleCaps ? !capsOn : capsOn;

            // Нажатия повторяем с тем же регистром (или исправленным); CapsLock учитывается через capsAfter.
            var coreKeys = new List<(int Vk, bool Shift)>(coreLen);
            for (int i = 0; i < coreLen; i++)
            {
                bool upper = caseFix != null && i < caseFix.Upper.Length ? caseFix.Upper[i] : meta[i].Upper;
                coreKeys.Add((meta[i].Vk, upper ^ capsAfter));
            }

            string latin = BuildLatin(meta, coreLen, caseFix?.Upper);
            string fallback = (target == LayoutKind.Russian ? LayoutMap.EnToRu(latin) : latin) + tail + " ";

            await RetypeAsync(word.Length + 1, coreKeys, tail, 1, target, switchLayout, toggleCaps, fallback, pending);
        }
        catch (Exception ex) { Log.Error("auto-fix", ex); }
        finally { if (_pending == pending) _pending = null; }
    }

    /// <summary>
    /// Стирает набранное и вводит то же самое заново. При смене раскладки сначала переключает её, затем «нажимает»
    /// те же физические клавиши. Стирание и ввод — одним атомарным вызовом SendInput. Если раскладка не переключилась
    /// (или клавиши не удалось сопоставить) — вводит готовый текст как Unicode.
    /// </summary>
    private async Task RetypeAsync(int deleteCount, IReadOnlyList<(int Vk, bool Shift)>? coreKeys, string tail, int spaces,
                                   LayoutKind target, bool switchLayout, bool toggleCaps, string fallbackText, PendingAuto? pending)
    {
        bool switched = !switchLayout;
        if (switchLayout)
        {
            LayoutHelper.Switch(target);
            for (int i = 0; i < 40 && !switched; i++)   // до ~200 мс ждём, пока приложение примет новую раскладку
            {
                await Task.Delay(5);
                switched = LayoutHelper.GetCurrent() == target;
            }
        }

        // Пользователь нажал что-то кроме букв (или кликнул) — ничего не стираем, раскладка уже переключена.
        if (pending is { Broken: true }) return;
        if (KeyState.AnyModifierDown()) return;

        // Буквы, набранные пока шла замена, переносим вместе со словом — иначе они окажутся «перед» ним.
        var extra = pending?.Extra.ToArray() ?? Array.Empty<(int Vk, bool Shift)>();

        bool mappable = switched && coreKeys != null;
        var keys = new List<(int Vk, bool Shift)>();
        if (mappable)
        {
            keys.AddRange(coreKeys!);
            foreach (var c in tail)
            {
                int vk; bool sh;
                if (!KeyChars.TryGetPunctuationKey(c, target == LayoutKind.Russian, out vk, out sh)
                    && !KeyChars.TryGetKey(c, false, out vk, out sh)) { mappable = false; break; }
                keys.Add((vk, sh));
            }
            for (int i = 0; i < spaces; i++) keys.Add((VK_SPACE, false));
            keys.AddRange(extra);
        }

        if (mappable)
        {
            TextInjector.ReplaceWithKeys(deleteCount + extra.Length, toggleCaps, keys);
        }
        else
        {
            Log.Info("retype: fallback to Unicode input");
            string extraText = string.Concat(extra.Select(e => KeyChars.TryGetLatin(e.Vk, e.Shift, false, out var c) ? c : '?'));
            if (target == LayoutKind.Russian) extraText = LayoutMap.EnToRu(extraText);
            TextInjector.ReplaceWithText(deleteCount + extra.Length, toggleCaps, fallbackText + extraText);
        }
    }

    private static List<(int Vk, bool Shift)>? KeysFromLatin(string latin, bool caps)
    {
        var list = new List<(int Vk, bool Shift)>(latin.Length);
        foreach (var c in latin)
        {
            if (!KeyChars.TryGetKey(c, caps, out var vk, out var sh)) return null;
            list.Add((vk, sh));
        }
        return list;
    }

    private bool IsExcludedProcess()
    {
        if (_s.ExcludedProcesses.Length == 0) return false;
        var name = ForegroundInfo.ProcessName();
        if (name == null) return false;
        return _s.ExcludedProcesses.Any(p =>
            string.Equals(p.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase), name, StringComparison.OrdinalIgnoreCase));
    }

    private void ResetWord() { _word.Clear(); _wmeta.Clear(); _last = ""; _lastMeta = new(); _delims = ""; }

    private void ResetLine() { _line.Clear(); _idle?.Stop(); }

    private void ResetAll() { ResetWord(); ResetLine(); }

    // ---------------------------------------------------------------- ручная конвертация

    private async void ConvertLastWordAsync()
    {
        try
        {
            string keys, delims;
            if (_word.Length > 0) { keys = _word.ToString(); delims = ""; }
            else if (_last.Length > 0) { keys = _last; delims = _delims; }
            else { ConvertSelectionAsync(); return; }

            var layout = LayoutHelper.GetCurrent();
            if (layout == LayoutKind.Other) return;
            bool toRu = layout != LayoutKind.Russian;

            await KeyState.WaitModifiersReleasedAsync();
            var (core, tail) = WordDetector.SplitTail(keys);
            var target = toRu ? LayoutKind.Russian : LayoutKind.English;
            bool caps = (GetKeyState(VK_CAPITAL) & 1) != 0;
            string fallback = (toRu ? LayoutMap.EnToRu(core) : core) + tail + delims;
            await RetypeAsync(keys.Length + delims.Length, KeysFromLatin(core, caps), tail, delims.Length, target,
                              switchLayout: true, toggleCaps: false, fallback, pending: null);
        }
        catch (Exception ex) { Log.Error("convert-last-word", ex); }
    }

    private async void ConvertSelectionAsync()
    {
        try
        {
            await KeyState.WaitModifiersReleasedAsync();
            var cap = await ClipboardService.CaptureSelectionAsync(selectLineIfEmpty: false);
            if (string.IsNullOrEmpty(cap.Text)) return;

            bool toRu = LayoutMap.DetectDirection(cap.Text) == ConversionDirection.ToRussian;
            await ClipboardService.PasteAsync(LayoutMap.Convert(cap.Text, toRu));
            LayoutHelper.Switch(toRu ? LayoutKind.Russian : LayoutKind.English);
        }
        catch (Exception ex) { Log.Error("convert-selection", ex); }
    }

    // ---------------------------------------------------------------- автопроверка предложений

    private void TrackLine(KeyEvent k)
    {
        if (!_s.AutoCheckSentences) return;

        if (k.Vk == VK_BACK) { if (_line.Length > 0) _line.Length--; }
        else if (IsResetKey(k.Vk)) { ResetLine(); return; }
        else
        {
            var c = KeyToChar(k);
            if (c == null) return;
            _line.Append(c.Value);
        }
        ScheduleIdleCheck();
    }

    private static char? KeyToChar(KeyEvent k)
    {
        var state = new byte[256];
        if (k.Shift) state[0x10] = 0x80;
        if (k.Caps) state[0x14] = 0x01;
        var sb = new StringBuilder(8);
        // флаг 0x4: не менять состояние клавиатуры (не «съедать» мёртвые клавиши)
        int n = ToUnicodeEx((uint)k.Vk, k.Scan, state, sb, sb.Capacity, 0x4, LayoutHelper.GetCurrentHkl());
        return n == 1 && !char.IsControl(sb[0]) ? sb[0] : null;
    }

    private void ScheduleIdleCheck()
    {
        _idle?.Stop();
        var text = _line.ToString().TrimEnd();
        if (text.Length < 8 || (text[^1] != '.' && text[^1] != '!' && text[^1] != '?')) return;

        _idle ??= new System.Windows.Forms.Timer();
        _idle.Interval = Math.Max(500, _s.AutoCheckIdleMs);
        _idle.Tick -= OnIdle;
        _idle.Tick += OnIdle;
        _idle.Start();
    }

    private void OnIdle(object? sender, EventArgs e)
    {
        _idle?.Stop();
        if (IsExcludedProcess()) return;
        var text = _line.ToString();
        if (text.Trim().Length < 8 || text == _lastChecked) return;
        _lastChecked = text;
        AutoCheckRequested?.Invoke(text);
    }

    public void Dispose()
    {
        _hook.Dispose();
        _idle?.Dispose();
        _ui.Dispose();
    }
}
