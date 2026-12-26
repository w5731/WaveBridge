using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WaveBridge;

/// <summary>
/// Manages standard per-user Windows desktop software integration:
/// - Launch at Windows login (HKCU Run entry with --autostart)
/// - Start Menu and Desktop shortcuts (.lnk)
/// - Opening configuration directory and repository link
/// </summary>
public static class DesktopIntegration
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WaveBridge";
    private const string ShortcutFileName = "WaveBridge.lnk";

    public static string? CurrentExecutablePath => Environment.ProcessPath;

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutFileName);

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: false);
            var val = key?.GetValue(ValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static bool SetAutoStartEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunSubKey, writable: true);
            if (key == null) return false;

            if (enabled)
            {
                string? exe = CurrentExecutablePath;
                if (string.IsNullOrWhiteSpace(exe)) return false;
                key.SetValue(ValueName, $"\"{exe}\" --autostart", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps the HKCU Run entry pointing to the current executable path when auto-start is enabled
    /// (for example after moving or upgrading WaveBridge.exe).
    /// </summary>
    public static void SyncAutoStartPathIfEnabled()
    {
        if (!IsAutoStartEnabled()) return;
        string? exe = CurrentExecutablePath;
        if (string.IsNullOrWhiteSpace(exe)) return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true);
            if (key == null) return;
            string expected = $"\"{exe}\" --autostart";
            string? current = key.GetValue(ValueName) as string;
            if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(ValueName, expected, RegistryValueKind.String);
            }
        }
        catch { }
    }

    public static bool HasDesktopShortcut() => File.Exists(DesktopShortcutPath);

    public static bool HasStartMenuShortcut() => File.Exists(StartMenuShortcutPath);

    public static bool SetDesktopShortcut(bool enabled) =>
        SetShortcut(DesktopShortcutPath, enabled);

    public static bool SetStartMenuShortcut(bool enabled) =>
        SetShortcut(StartMenuShortcutPath, enabled);

    private static bool SetShortcut(string shortcutPath, bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
                return true;
            }

            string? exe = CurrentExecutablePath;
            if (string.IsNullOrWhiteSpace(exe)) return false;

            string? dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;

            object? shellObj = Activator.CreateInstance(shellType);
            if (shellObj == null) return false;
            try
            {
                dynamic shell = shellObj;
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                try
                {
                    shortcut.TargetPath = exe;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty;
                    shortcut.IconLocation = $"{exe},0";
                    shortcut.Description = "WaveBridge — 低延迟局域网双向音频同步";
                    shortcut.Save();
                }
                finally
                {
                    if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
                }
            }
            finally
            {
                if (Marshal.IsComObject(shellObj)) Marshal.ReleaseComObject(shellObj);
            }
            return File.Exists(shortcutPath);
        }
        catch
        {
            return false;
        }
    }

    public static void OpenSettingsDirectory()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.SettingsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppSettings.SettingsDirectory,
                UseShellExecute = true
            });
        }
        catch { }
    }

    public static void OpenRepoUrl()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = AppInfo.RepoUrl,
                UseShellExecute = true
            });
        }
        catch { }
    }
}
