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
        return app?.GetValue("LastUsedTimeStart") is long and > 0 && app.GetValue("LastUsedTimeStop") is long and 0;
    });

    /// <summary>True while a presentation, full-screen video or game is showing.</summary>
    public static bool FullScreen() => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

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
