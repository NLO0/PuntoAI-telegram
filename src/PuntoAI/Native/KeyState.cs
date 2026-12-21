using System.Diagnostics;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Native;

internal static class KeyState
{
    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static bool AnyModifierDown() =>
        IsDown(VK_SHIFT) || IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_LWIN) || IsDown(VK_RWIN);

    /// <summary>Ждёт, пока пользователь отпустит Ctrl/Alt/Shift/Win, иначе наши Ctrl+C / Ctrl+V склеятся с ними.</summary>
    public static async Task WaitModifiersReleasedAsync(int timeoutMs = 1500)
    {
        var sw = Stopwatch.StartNew();
        while (AnyModifierDown() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(20);
    }
}
