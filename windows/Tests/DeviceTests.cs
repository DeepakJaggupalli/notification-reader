using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using NotificationReader;
using Xunit;

public class DeviceTests
{
    [Theory]
    [InlineData("WhatsApp Business", "Sita", "hello", null, "WhatsApp Business")]
    [InlineData("Phone Link", "Your phone is connected", "Tap to open", "now", null)]
    [InlineData(null, "WhatsApp Business", "Sita", "hello", "WhatsApp Business")] // Windows does not say, but Phone Link writes it
    [InlineData(null, "Swiggy", "Hungry?", "order now", "Swiggy")]
    [InlineData(null, "Teams", "You have a new message", null, "Teams")]
    [InlineData(null, "Sita", "Incoming call", null, null)]
    [InlineData(null, "Your code is 482910", "Tap to copy", "now", null)] // never as the name of an app
    public void TheAppOnThePhone(string? name, string first, string second, string? third, string? app) =>
        Assert.Equal(app, PhoneApps.Which(name, new[] { first, second, third }.OfType<string>().ToList()));

    /// <summary>This computer may have a phone, or none. Either way, asking must not fail.</summary>
    [Fact]
    public async Task PhoneAppsCanBeAsked()
    {
        Assert.DoesNotContain("", PhoneApps.All());
        Assert.Empty(await PhoneApps.Names(new uint[] { 4_000_000_001, 4_000_000_002 }));
    }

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
