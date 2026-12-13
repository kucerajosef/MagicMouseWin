namespace MagicMouse.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\MagicMouseWin", out bool first);
        if (!first) return; // already running (the driver only allows one client)

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
