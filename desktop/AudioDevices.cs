using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace WaveBridge;

/// <summary>A render endpoint; a null Id means "follow the system default output".</summary>
public sealed record AudioDeviceOption(string? Id, string Name);

/// <summary>
/// WASAPI render endpoint lookup plus change notifications (default device switched,
/// device unplugged / disabled). The same device is used for playing phone audio and for
/// the loopback capture that is streamed to the phone.
/// </summary>
[ComVisible(true)]
public sealed class AudioDeviceWatcher : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private bool _registered;
    private bool _disposed;

    /// <summary>Raised on a COM thread; handlers must not block.</summary>
    public event Action? DevicesChanged;

    public AudioDeviceWatcher()
    {
        try { _registered = _enumerator.RegisterEndpointNotificationCallback(this) >= 0; } catch { }
    }

    public static List<AudioDeviceOption> GetRenderDevices()
    {
        var list = new List<AudioDeviceOption> { new(null, DefaultLabel()) };
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (d) list.Add(new AudioDeviceOption(d.ID, d.FriendlyName));
            }
        }
        catch { }
        return list;
    }

    public static string GetDisplayName(string? id)
    {
        if (!string.IsNullOrEmpty(id))
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                using var d = en.GetDevice(id);
                if (d.State == DeviceState.Active) return d.FriendlyName;
            }
            catch { }
        }
        return DefaultLabel();
    }

    /// <summary>Opens the chosen device, falling back to the current default when it is unavailable.</summary>
    public static MMDevice? OpenRenderDevice(string? id)
    {
        using var en = new MMDeviceEnumerator();
        if (!string.IsNullOrEmpty(id))
        {
            try
            {
                var d = en.GetDevice(id);
                if (d.State == DeviceState.Active) return d;
                d.Dispose();
            }
            catch { }
        }
        try { return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch { return null; }
    }

    public static string? ResolveRenderDeviceId(string? id)
    {
        using var d = OpenRenderDevice(id);
        return d?.ID;
    }

    private static string DefaultLabel()
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            using var def = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return $"跟随系统默认 · {def.FriendlyName}";
        }
        catch
        {
            return "跟随系统默认";
        }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) DevicesChanged?.Invoke();
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => DevicesChanged?.Invoke();
    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => DevicesChanged?.Invoke();
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => DevicesChanged?.Invoke();
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_registered)
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
        }
        try { _enumerator.Dispose(); } catch { }
    }
}
