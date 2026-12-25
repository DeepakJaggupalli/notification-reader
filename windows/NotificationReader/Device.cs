using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NotificationReader;

/// <summary>What the laptop is doing right now. Every check answers "no" when Windows cannot tell.</summary>
public static class Device
{
    /// <summary>Where sound goes now: the speaker or the headphones. Null when there is nothing.</summary>
    static IMMDevice? Output() => ((IMMDeviceEnumerator)new MMDeviceEnumerator()).GetDefaultAudioEndpoint(0, 1, out var device) == 0 ? device : null;

    /// <summary>True when the sound is switched off, so nobody would hear a message.</summary>
    public static bool Muted()
    {
        try
        {
            var volume = typeof(IAudioEndpointVolume).GUID;
            return Output() is { } device && device.Activate(ref volume, 23, IntPtr.Zero, out var part) == 0 && part is IAudioEndpointVolume sound
                && (sound.GetMute(out var off) == 0 && off || sound.GetMasterVolumeLevelScalar(out var level) == 0 && level == 0);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    /// <summary>True when sound goes to headphones, earphones or a headset.</summary>
    public static bool HasHeadphones()
    {
        try
        {
            if (Output() is not { } device || device.OpenPropertyStore(0, out var store) != 0) return false;
            var key = new PropertyKey { Set = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Id = 0 };
            if (store.GetValue(ref key, out var value) != 0) return false;
            return value.Type == 19 && value.Number is 3 or 5; // form factor: headphones or headset
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    /// <summary>True while any app is using the microphone, which usually means a call.</summary>
    public static bool MicrophoneInUse()
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(path);
            using var desktop = root?.OpenSubKey("NonPackaged");
            return InUse(root) || InUse(desktop);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    static bool InUse(RegistryKey? parent) => parent != null && parent.GetSubKeyNames().Any(name =>
    {
        using var app = parent.OpenSubKey(name);
        return app?.GetValue("LastUsedTimeStart") is long start && start > WindowsStarted && app.GetValue("LastUsedTimeStop") is long and 0;
    });

    /// <summary>A crash during a call leaves the microphone marked as in use for ever, so older marks do not count.</summary>
    static readonly long WindowsStarted = DateTime.UtcNow.AddMilliseconds(-(double)GetTickCount64()).ToFileTimeUtc();

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

    /// <summary>
    /// True while "Do not disturb" is on, also when Windows turned it on by itself for a full-screen app.
    /// Windows has no documented way to ask. If a later version stops answering, the app carries on as if it were off.
    /// </summary>
    public static bool DoNotDisturb()
    {
        var name = 0x0D83063EA3BF1C75ul; // the state Windows keeps for this: 0 off, 1 priority only, 2 alarms only
        uint size = 4;
        try { return NtQueryWnfStateData(ref name, IntPtr.Zero, IntPtr.Zero, out _, out var mode, ref size) == 0 && mode is 1 or 2; }
        catch (EntryPointNotFoundException) { return false; }
    }

    static readonly string Kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db-wal");

    /// <summary>
    /// When Windows last wrote to the file where it keeps the notifications: a quick sign that one came or went.
    /// The file itself is not opened for this. Where it is missing, the time always stays the same.
    /// </summary>
    public static DateTime NotificationsChanged()
    {
        try { return File.GetLastWriteTimeUtc(Kept); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>True while the screen is locked.</summary>
    public static bool Locked()
    {
        const int session = -1, sessionInfo = 25; // this session, and what Windows calls WTSSessionInfoEx
        if (!WTSQuerySessionInformationW(IntPtr.Zero, session, sessionInfo, out var info, out var size)) return false;
        try { return size >= 20 && Marshal.ReadInt32(info) == 1 && Marshal.ReadInt32(info, 16) == 0; }
        finally { WTSFreeMemory(info); }
    }

    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(IntPtr server, int session, int what, out IntPtr info, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr memory);

    /// <summary>True when a key was pressed or the mouse was moved in the last minute.</summary>
    public static bool InUse()
    {
        var last = new LastInput { Size = 8 };
        return GetLastInputInfo(ref last) && unchecked((uint)Environment.TickCount - last.Time) < 60_000;
    }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput last);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }

    [DllImport("ntdll.dll")]
    static extern int NtQueryWnfStateData(ref ulong name, IntPtr type, IntPtr scope, out uint changes, out uint value, ref uint size);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    }

    /// <summary>Only two of its functions are used. The others keep them at their places.</summary>
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void Other1(); void Other2(); void Other3(); void Other4(); void Other5(); void Other6();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        void Other8(); void Other9(); void Other10(); void Other11(); void Other12();
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool off);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropertyKey { public Guid Set; public int Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropertyValue { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public uint Number; }
}
