using System;
using System.IO;
using NotificationReader;
using Xunit;

public class SettingsTests : IDisposable
{
    readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nr-" + Guid.NewGuid().ToString("N"))).FullName;
    string At(string name) => Path.Combine(folder, name);
    public void Dispose() => Directory.Delete(folder, true);

    static void AssertExample(Settings s)
    {
        Assert.False(s.Otp); Assert.True(s.Headphones); Assert.True(s.NameOnly); Assert.True(s.Quiet);
        Assert.Equal((1350, 390, 125), (s.QuietStart, s.QuietEnd, s.Speed));
        Assert.True(s.Apps.IsOn("WhatsApp")); Assert.False(s.Apps.IsOn("YouTube"));
        Assert.False(s.ChatOn("WhatsApp", "Office")); Assert.True(s.ChatOn("WhatsApp", "Family"));
        Assert.True(s.ChatOn("Telegram", "రవి")); Assert.False(s.ChatOn("Telegram", "Someone else"));
    }

    [Fact]
    public void PhoneFileIsLoadedKeptAndExported()
    {
        var s = Settings.Load(At("a.json"));
        s.LeaveChats = true;
        s.Import(LogicTests.Shared("settings-example.json"));
        AssertExample(s);
        Assert.True(s.LeaveChats); // belongs to this laptop, so the phone's file does not change it
        Assert.Contains("Office", s.Seen["WhatsApp"]);

        var again = Settings.Load(At("a.json"));
        AssertExample(again);
        Assert.True(again.LeaveChats);

        var other = Settings.Load(At("b.json"));
        other.Import(s.Export());
        AssertExample(other);
        Assert.False(other.LeaveChats);
        Assert.DoesNotContain("seen", s.Export());
    }

    [Fact]
    public void OtherFilesAreRefusedAndChangeNothing()
    {
        var s = Settings.Load(At("c.json"));
        s.Speed = 150;
        foreach (var bad in new[] { "", "hello", "{}", "[]", "{\"app\":\"other\",\"settings\":{}}" })
            Assert.ThrowsAny<Exception>(() => s.Import(bad));
        Assert.Equal(150, s.Speed);
    }

    [Fact]
    public void DamagedFileStartsFreshAndIsKept()
    {
        File.WriteAllText(At("d.json"), "{ not json");
        Assert.True(Settings.Load(At("d.json")).Enabled);
        Assert.Equal("{ not json", File.ReadAllText(At("d.json.damaged")));
    }

    [Fact]
    public void NewSettingsReadEverythingAndHideCodes()
    {
        var s = Settings.Load(At("e.json"));
        Assert.True(s.Enabled && s.Otp && s.Apps.IsOn("Anything") && s.ChatOn("Anything", "Anyone"));
    }
}
