using System;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NotificationReader;

/// <summary>What the laptop is doing right now. Every check answers "no" when Windows cannot tell.</summary>
public static class Device
{
    /// <summary>True when sound goes to headphones, earphones or a headset.</summary>
    public static bool HasHeadphones()
    {
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0 || device == null) return false;
            if (device.OpenPropertyStore(0, out var store) != 0) return false;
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
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return false; }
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
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr options, out IntPtr result);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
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
