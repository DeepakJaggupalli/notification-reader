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
        Assert.False(s.Otp);
        Assert.True(s.Headphones && s.NameOnly && s.Short && s.NoEmoji && s.SkipGroups && s.Quiet && s.Remind && s.CatchUp);
        Assert.Equal((1350, 390, 125, 80), (s.QuietStart, s.QuietEnd, s.Speed, s.Volume));
        Assert.Equal(("urgent, Ravi", "sale", "brb = be right back"), (s.Words, s.Skip, s.SayAs));
        Assert.True(s.IsImportant("WhatsApp", "Mom")); Assert.False(s.IsImportant("WhatsApp", "Office"));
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
        Assert.Contains("Mom", s.Seen["WhatsApp"]);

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
    public void FileOfAnOlderVersionKeepsWhatItDoesNotKnow()
    {
        var s = Settings.Load(At("f.json"));
        s.Words = "urgent";
        s.SetImportant("WhatsApp", "Mom", true);
        s.Import("{\"app\":\"notification-reader\",\"version\":1,\"settings\":{\"otp\":false,\"speed\":900}}");
        Assert.Equal((false, 200, 100, "urgent"), (s.Otp, s.Speed, s.Volume, s.Words));
        Assert.True(s.IsImportant("WhatsApp", "Mom"));
        Assert.Equal(Logic.ShortForms, Settings.Load(At("f.json")).SayAs);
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

    [Fact]
    public void OnlyTheChatsTheUserChose()
    {
        var s = Settings.Load(At("n.json"));
        s.Typed["WhatsApp"] = "family, Project team";
        s.SetImportant("WhatsApp", "Mom", true);
        Assert.True(s.ChatOn("WhatsApp", "Old friends") && !s.IsChosen("WhatsApp", "Old friends")); // every chat is still read
        Assert.True(s.IsChosen("WhatsApp", "Mom"));
        s.ChatRule("WhatsApp").Default = false;
        s.ChatRule("WhatsApp").Set("Office", true);
        s.Save();

        s = Settings.Load(At("n.json"));
        foreach (var chat in new[] { "Family \u2764\uFE0F", "My family group", "PROJECT TEAM", "Office", "Mom" })
            Assert.True(s.ChatOn("WhatsApp", chat) && s.IsChosen("WhatsApp", chat), chat);
        foreach (var chat in new[] { "Project", "Families", "Old friends", "" })
            Assert.False(s.ChatOn("WhatsApp", chat) || s.IsChosen("WhatsApp", chat), chat);
        Assert.True(s.ChatOn("Telegram", "Old friends"));
    }
}
