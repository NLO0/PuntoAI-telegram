using System.Diagnostics;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Native;

internal static class ForegroundInfo
{
    private static readonly uint OwnPid = (uint)Environment.ProcessId;

    public static bool IsOwnWindow()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        return pid == OwnPid;
    }

    public static string? ProcessName() => ProcessNameOf(GetForegroundWindow());

    public static string? ProcessNameOf(IntPtr h)
    {
        try
        {
            if (h == IntPtr.Zero) return null;
            GetWindowThreadProcessId(h, out var pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }
}
