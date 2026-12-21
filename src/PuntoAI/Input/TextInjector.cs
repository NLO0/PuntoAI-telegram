using System.Runtime.InteropServices;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Input;

/// <summary>Отправка клавиш и текста в активное окно через SendInput.</summary>
internal static class TextInjector
{
    private static readonly UIntPtr Marker = new(0x50554E54u); // "PUNT"

    public static void Backspace(int count)
    {
        if (count <= 0) return;
        var list = new List<INPUT>(count * 2);
        for (int i = 0; i < count; i++)
        {
            list.Add(Vk(VK_BACK, false));
            list.Add(Vk(VK_BACK, true));
        }
        Send(list);
    }

    public static void Key(int vk) => Send(new List<INPUT> { Vk(vk, false), Vk(vk, true) });

    /// <summary>Модификатор + клавиша, например Ctrl+C.</summary>
    public static void Chord(int modifierVk, int keyVk) =>
        Send(new List<INPUT> { Vk(modifierVk, false), Vk(keyVk, false), Vk(keyVk, true), Vk(modifierVk, true) });

    /// <summary>
    /// Нажимает физические клавиши (как при ручном наборе): символы получаются в той раскладке, которая сейчас активна.
    /// Это самый совместимый способ ввода — его понимают и те приложения, где Unicode-ввод ломается.
    /// </summary>
    public static void TypeKeys(IReadOnlyList<(int Vk, bool Shift)> keys)
    {
        var list = new List<INPUT>(keys.Count * 4);
        foreach (var (vk, shift) in keys)
        {
            if (shift) list.Add(Vk(VK_SHIFT, false));
            list.Add(Vk(vk, false));
            list.Add(Vk(vk, true));
            if (shift) list.Add(Vk(VK_SHIFT, true));
        }
        Send(list);
    }

    /// <summary>Печатает текст как Unicode-символы (работает при любой текущей раскладке).</summary>
    public static void TypeText(string text)
    {
        var list = new List<INPUT>(text.Length * 2);
        foreach (var c in text)
        {
            if (c == '\r') continue;
            if (c == '\n')
            {
                list.Add(Vk(VK_RETURN, false));
                list.Add(Vk(VK_RETURN, true));
                continue;
            }
            list.Add(Uni(c, false));
            list.Add(Uni(c, true));
        }
        Send(list);
    }

    /// <summary>
    /// Атомарная замена: стереть N символов, при необходимости переключить CapsLock и ввести клавиши — одним вызовом SendInput,
    /// чтобы нажатия пользователя не могли вклиниться посередине.
    /// </summary>
    public static void ReplaceWithKeys(int backspaces, bool toggleCaps, IReadOnlyList<(int Vk, bool Shift)> keys)
    {
        var list = new List<INPUT>(backspaces * 2 + keys.Count * 4 + 4);
        AddBackspaces(list, backspaces, toggleCaps);
        foreach (var (vk, shift) in keys)
        {
            if (shift) list.Add(Vk(VK_SHIFT, false));
            list.Add(Vk(vk, false));
            list.Add(Vk(vk, true));
            if (shift) list.Add(Vk(VK_SHIFT, true));
        }
        Send(list);
    }

    public static void ReplaceWithText(int backspaces, bool toggleCaps, string text)
    {
        var list = new List<INPUT>(backspaces * 2 + text.Length * 2 + 4);
        AddBackspaces(list, backspaces, toggleCaps);
        foreach (var c in text)
        {
            if (c == '\r') continue;
            if (c == '\n') { list.Add(Vk(VK_RETURN, false)); list.Add(Vk(VK_RETURN, true)); continue; }
            list.Add(Uni(c, false));
            list.Add(Uni(c, true));
        }
        Send(list);
    }

    private static void AddBackspaces(List<INPUT> list, int count, bool toggleCaps)
    {
        for (int i = 0; i < count; i++)
        {
            list.Add(Vk(VK_BACK, false));
            list.Add(Vk(VK_BACK, true));
        }
        if (toggleCaps)
        {
            list.Add(Vk(VK_CAPITAL, false));
            list.Add(Vk(VK_CAPITAL, true));
        }
    }

    private static bool IsExtended(int vk) => (vk >= 0x21 && vk <= 0x28) || vk == 0x2D || vk == 0x2E;

    private static INPUT Vk(int vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = (ushort)vk,
                wScan = (ushort)MapVirtualKey((uint)vk, 0),
                dwFlags = (up ? KEYEVENTF_KEYUP : 0u) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0u),
                dwExtraInfo = Marker,
            }
        }
    };

    private static INPUT Uni(char c, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wScan = c,
                dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0u),
                dwExtraInfo = Marker,
            }
        }
    };

    private static void Send(List<INPUT> inputs)
    {
        const int chunk = 1000;
        int size = Marshal.SizeOf<INPUT>();
        for (int i = 0; i < inputs.Count; i += chunk)
        {
            var arr = inputs.GetRange(i, Math.Min(chunk, inputs.Count - i)).ToArray();
            SendInput((uint)arr.Length, arr, size);
        }
    }
}
