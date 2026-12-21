using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Native;

internal static class ForegroundHelper
{
    /// <summary>
    /// Надёжно выводит окно на передний план. Windows запрещает фоновым программам красть фокус, поэтому на время
    /// вызова присоединяемся к потоку активного окна — так SetForegroundWindow срабатывает.
    /// </summary>
    public static void Force(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var fg = GetForegroundWindow();
        if (fg == hwnd) return;

        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint current = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != current && AttachThreadInput(current, fgThread, true);
        try
        {
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(current, fgThread, false);
        }
    }
}
