namespace PuntoAI;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\PuntoAI.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("PuntoAI уже запущен — ищите значок в области уведомлений.", "PuntoAI",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("ui-thread", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("domain", (Exception)e.ExceptionObject);

        Application.Run(new TrayApp());
    }
}
