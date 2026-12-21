using System.Runtime.InteropServices;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Input;

internal readonly record struct KeyEvent(int Vk, uint Scan, bool Shift, bool Ctrl, bool Alt, bool Win, bool Caps);

/// <summary>Глобальный низкоуровневый перехват клавиатуры и кликов мыши. Колбэки вызываются в UI-потоке.</summary>
internal sealed class KeyboardHook : IDisposable
{
    private IntPtr _kb = IntPtr.Zero;
    private IntPtr _ms = IntPtr.Zero;
    private readonly HookProc _kbProc;
    private readonly HookProc _msProc;

    /// <summary>Вернуть true, чтобы «съесть» нажатие.</summary>
    public Func<KeyEvent, bool>? KeyDown;
    public Action<KeyEvent>? KeyUp;
    public Action? MouseClick;

    public KeyboardHook()
    {
        // Делегаты храним в полях, иначе их соберёт GC и хук упадёт.
        _kbProc = KeyboardCallback;
        _msProc = MouseCallback;
    }

    public void Install()
    {
        var module = GetModuleHandle(null);
        _kb = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, module, 0);
        if (_kb == IntPtr.Zero)
            throw new InvalidOperationException("SetWindowsHookEx(WH_KEYBOARD_LL) failed: " + Marshal.GetLastWin32Error());
        _ms = SetWindowsHookEx(WH_MOUSE_LL, _msProc, module, 0);
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            if (down || up)
            {
                var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                // Собственные (и чужие синтетические) события не обрабатываем — так нет петли обратной связи.
                if ((kb.flags & LLKHF_INJECTED) == 0)
                {
                    var ev = new KeyEvent(
                        (int)kb.vkCode, kb.scanCode,
                        Down(VK_SHIFT), Down(VK_CONTROL), Down(VK_MENU),
                        Down(VK_LWIN) || Down(VK_RWIN),
                        (GetKeyState(VK_CAPITAL) & 1) != 0);
                    try
                    {
                        if (down) { if (KeyDown?.Invoke(ev) == true) return (IntPtr)1; }
                        else KeyUp?.Invoke(ev);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("keyboard-hook", ex);
                    }
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN)
            {
                try { MouseClick?.Invoke(); } catch (Exception ex) { Log.Error("mouse-hook", ex); }
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_kb != IntPtr.Zero) { UnhookWindowsHookEx(_kb); _kb = IntPtr.Zero; }
        if (_ms != IntPtr.Zero) { UnhookWindowsHookEx(_ms); _ms = IntPtr.Zero; }
    }
}
