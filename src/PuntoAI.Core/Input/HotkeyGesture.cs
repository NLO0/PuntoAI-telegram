namespace PuntoAI.Core.Input;

/// <summary>Горячая клавиша вида "Ctrl+Alt+G", "Pause", "Shift+Pause".</summary>
public readonly record struct HotkeyGesture(bool Ctrl, bool Alt, bool Shift, bool Win, int Vk)
{
    private static readonly (int Vk, string Name)[] Display =
    {
        (0x13, "Pause"), (0x91, "ScrollLock"), (0x2D, "Insert"), (0x2E, "Delete"), (0x24, "Home"), (0x23, "End"),
        (0x21, "PageUp"), (0x22, "PageDown"), (0x20, "Space"), (0x0D, "Enter"), (0x09, "Tab"), (0x1B, "Esc"),
        (0x08, "Backspace"), (0x2C, "PrintScreen"), (0x90, "NumLock"),
    };

    /// <summary>Клавиши знаков препинания (по физической клавише, не зависят от раскладки).</summary>
    private static readonly (int Vk, char Symbol)[] Oem =
    {
        (0xC0, '`'), (0xBD, '-'), (0xBB, '='), (0xDB, '['), (0xDD, ']'), (0xDC, '\\'),
        (0xBA, ';'), (0xDE, '\''), (0xBC, ','), (0xBE, '.'), (0xBF, '/'),
    };

    private static readonly Dictionary<string, int> Named = BuildNamed();

    private static Dictionary<string, int> BuildNamed()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vk, name) in Display) d[name] = vk;
        d["break"] = 0x13; d["scroll"] = 0x91; d["prior"] = 0x21; d["next"] = 0x22;
        foreach (var (vk, symbol) in Oem) d[symbol.ToString()] = vk;
        d["~"] = 0xC0; d["tilde"] = 0xC0; d["grave"] = 0xC0; d["backquote"] = 0xC0; d["oemtilde"] = 0xC0; d["oem3"] = 0xC0;
        d["oem1"] = 0xBA; d["oemsemicolon"] = 0xBA; d["oem2"] = 0xBF; d["oemquestion"] = 0xBF;
        d["oem4"] = 0xDB; d["oemopenbrackets"] = 0xDB; d["oem5"] = 0xDC; d["oempipe"] = 0xDC;
        d["oem6"] = 0xDD; d["oemclosebrackets"] = 0xDD; d["oem7"] = 0xDE; d["oemquotes"] = 0xDE;
        d["oemminus"] = 0xBD; d["minus"] = 0xBD; d["oemplus"] = 0xBB; d["plus"] = 0xBB;
        d["oemcomma"] = 0xBC; d["comma"] = 0xBC; d["oemperiod"] = 0xBE; d["period"] = 0xBE;
        d["return"] = 0x0D; d["escape"] = 0x1B; d["back"] = 0x08; d["snapshot"] = 0x2C;
        return d;
    }

    public bool IsValid => Vk != 0;

    public bool Matches(int vk, bool ctrl, bool alt, bool shift, bool win) =>
        IsValid && vk == Vk && ctrl == Ctrl && alt == Alt && shift == Shift && win == Win;

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        bool ctrl = false, alt = false, shift = false, win = false;
        int vk = 0;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts)
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl": case "control": ctrl = true; continue;
                case "alt": alt = true; continue;
                case "shift": shift = true; continue;
                case "win": case "windows": win = true; continue;
            }
            if (vk != 0 || !TryKey(p, out vk)) return false;
        }
        if (vk == 0) return false;
        gesture = new HotkeyGesture(ctrl, alt, shift, win, vk);
        return true;
    }

    private static bool TryKey(string name, out int vk)
    {
        vk = 0;
        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) { vk = c; return true; }
            return Named.TryGetValue(name, out vk); // знаки препинания: ` ~ - = [ ] \ ; ' , . /
        }
        if ((name[0] == 'F' || name[0] == 'f') && int.TryParse(name.AsSpan(1), out int n) && n >= 1 && n <= 24)
        {
            vk = 0x70 + n - 1;
            return true;
        }
        return Named.TryGetValue(name, out vk);
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(KeyName(Vk));
        return string.Join("+", parts);
    }

    private static string KeyName(int vk)
    {
        if ((vk >= 0x41 && vk <= 0x5A) || (vk >= 0x30 && vk <= 0x39)) return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
        foreach (var (v, n) in Display) if (v == vk) return n;
        foreach (var (v, sym) in Oem) if (v == vk) return sym.ToString();
        return "0x" + vk.ToString("X2");
    }
}
