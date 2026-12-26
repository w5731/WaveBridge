namespace WaveBridge;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\WaveBridge.Desktop.SingleInstance";
    private const string ShowWindowEventName = @"Local\WaveBridge.Desktop.ShowWindow";

    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

        if (!createdNew)
        {
            // Activate the already running WaveBridge instance instead of opening a duplicate.
            try { showEvent.Set(); } catch { }
            return;
        }

        ApplicationConfiguration.Initialize();
        using var app = new TrayApp(showEvent);
        Application.Run(app);
    }
}
