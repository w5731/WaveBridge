using System.Reflection;

namespace WaveBridge;

public static class AppInfo
{
    public const string ProductName = "WaveBridge";
    public const string RepoUrl = "https://github.com/w5731/WaveBridge";

    public static string Version { get; } = ResolveVersion();
    public static string DisplayVersion => $"v{Version}";
    public static string MachineDisplayName =>
        string.IsNullOrWhiteSpace(Environment.MachineName) ? "Windows 电脑" : Environment.MachineName.Trim();

    private static string ResolveVersion()
    {
        var asm = Assembly.GetExecutingAssembly();
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIdx = info.IndexOf('+');
            return plusIdx > 0 ? info[..plusIdx] : info;
        }
        var v = asm.GetName().Version;
        return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "1.0.0";
    }
}
