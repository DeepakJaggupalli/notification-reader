using System;
using Microsoft.Win32;
using NotificationReader;
using Xunit;

public class DeviceTests
{
    [Theory]
    [InlineData(0, false, true)]     // started just now and still running
    [InlineData(0, true, false)]     // stopped
    [InlineData(-9000, false, false)] // left open by a crash, long before Windows was started
    public void MicrophoneInUse(int startedHours, bool stopped, bool expected)
    {
        const string path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged\NotificationReaderTest";
        using (var key = Registry.CurrentUser.CreateSubKey(path))
        {
            key.SetValue("LastUsedTimeStart", DateTime.UtcNow.AddHours(startedHours).ToFileTimeUtc(), RegistryValueKind.QWord);
            key.SetValue("LastUsedTimeStop", stopped ? DateTime.UtcNow.ToFileTimeUtc() : 0L, RegistryValueKind.QWord);
        }
        try { Assert.Equal(expected, Device.MicrophoneInUse()); }
        finally { Registry.CurrentUser.DeleteSubKey(path); }
    }
}
