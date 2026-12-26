namespace WaveBridge;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\WaveBridge.Desktop.SingleInstance";
    private const string ShowWindowEventName = @"Local\WaveBridge.Desktop.ShowWindow";

    [STAThread]
    private static void Main(string[] args)
    {
        bool launchedByAutostart = args.Any(a =>
            string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
        bool forceMinimized = args.Any(a =>
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

        if (!createdNew)
        {
            // Activate the already running WaveBridge instance unless silently auto-started.
            if (!launchedByAutostart && !forceMinimized)
            {
                try { showEvent.Set(); } catch { }
            }
            return;
        }

        ApplicationConfiguration.Initialize();
        using var app = new TrayApp(showEvent, launchedByAutostart, forceMinimized);
        Application.Run(app);
    }
}
