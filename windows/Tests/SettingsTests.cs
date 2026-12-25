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
    public void CodesThatOlderVersionsKeptAreDropped()
    {
        var s = Settings.Load(At("codes.json"));
        s.Remember("Phone Link", "Your code is 482910"); s.Remember("Phone Link", "Ravi");
        s.Remember("Gmail", "Password: sunrise"); s.Remember("WhatsApp", "Flat 482910 code");
        s.Save();
        var again = Settings.Load(At("codes.json"));
        Assert.Equal("Ravi", Assert.Single(again.Seen["Phone Link"]));
        Assert.Empty(again.Seen["Gmail"]);
        Assert.Equal("Flat 482910 code", Assert.Single(again.Seen["WhatsApp"])); // the name of a chat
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

        // The names are part of the file for another laptop. Without them it would say that nothing is read.
        var other = Settings.Load(At("o.json"));
        other.Import(s.Export());
        Assert.True(other.ChatOn("WhatsApp", "My family group") && !other.ChatOn("WhatsApp", "Old friends"));
    }

    [Fact]
    public void NamesFromVersion1_2_30AreKept()
    {
        File.WriteAllText(At("p.json"), "{\"app\":\"notification-reader\",\"version\":1,\"settings\":{},\"chats\":{\"WhatsApp\":{\"default\":false}},\"laptop\":{\"typed\":{\"WhatsApp\":\"Family\"}}}");
        Assert.True(Settings.Load(At("p.json")).ChatOn("WhatsApp", "Family"));
    }

    [Fact]
    public void ANewAppOnThePhoneStartsLikePhoneLink()
    {
        var s = Settings.Load(At("t.json"));
        Assert.True(s.Meet("Gmail")); // no choice for Phone Link, so it is like any other new app
        Assert.Empty(s.Seen);
        s.ChatRule("Phone Link").Set("Teams", false); // the name of the app used to be the first line, so it was in the list of chats
        Assert.True(s.Meet("Teams") && !s.Apps.IsOn("Teams") && s.Apps.IsOn("Gmail"));
        s.Remember("WhatsApp", "Ravi");
        s.Apps.Set("Phone Link", false);
        s.Save();

        s = Settings.Load(At("t.json"));
        Assert.False(s.Meet("Gmail") || !s.Apps.IsOn("Gmail")); // it was here before Phone Link was switched off
        foreach (var app in new[] { "WhatsApp", "Slack" }) // one switch for the app on the laptop and the one on the phone
            Assert.True(s.Meet(app, onLaptop: app == "Slack") && s.Apps.IsOn(app), app);
        Assert.True(s.Meet("Swiggy") && !s.Apps.IsOn("Swiggy"));
        for (var i = 0; i < 400; i++) s.Meet($"app {i}");
        Assert.Equal(300, s.Met.Count);

        // The choice counts both ways: when every app is read, and when only the chosen ones are.
        s = new Settings();
        s.Apps.Set("Phone Link", false);
        s.Apps.Default = false;
        Assert.True(s.Meet("Zomato"));
        s.Apps.Default = true;
        Assert.False(s.Apps.IsOn("Zomato"));

        s = new Settings();
        s.Apps.Default = false;
        s.Apps.Set("Phone Link", true);
        Assert.True(s.Meet("WhatsApp Business") && s.Apps.IsOn("WhatsApp Business"));
        s.Apps.Set("WhatsApp Business", false);
        Assert.False(s.Meet("WhatsApp Business") || s.Apps.IsOn("WhatsApp Business")); // the user's own choice stays
    }

    [Fact]
    public void StarsAreReplacedLikeTheSwitches()
    {
        var s = Settings.Load(At("q.json"));
        s.SetImportant("WhatsApp", "Office", true);
        s.Import(LogicTests.Shared("settings-example.json"));
        Assert.False(s.IsImportant("WhatsApp", "Office") || s.ChatOn("WhatsApp", "Office"));
    }

    [Fact]
    public void ALongListMakesRoomForNewOnes()
    {
        var s = Settings.Load(At("r.json"));
        s.SetImportant("Outlook", "sender 0", true);
        s.ChatRule("Outlook").Set("sender 1", false);
        for (var i = 0; i < 300; i++) Assert.True(s.Remember("Outlook", $"sender {i}"));
        Assert.False(s.Remember("Outlook", "sender 2")); // known, and now the newest
        Assert.True(s.Remember("Outlook", "New boss"));
        Assert.Equal(300, s.Seen["Outlook"].Count);
        foreach (var name in new[] { "New boss", "sender 0", "sender 1", "sender 2" }) Assert.Contains(name, s.Seen["Outlook"]);
        Assert.DoesNotContain("sender 3", s.Seen["Outlook"]);
    }

    /// <summary>Another program, such as a backup, has the file open while the app starts.</summary>
    [Fact]
    public void WaitsForAFileThatIsInUse()
    {
        var s = Settings.Load(At("s.json"));
        s.Apps.Default = false;
        s.Save();
        var other = new FileStream(At("s.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        System.Threading.Tasks.Task.Delay(700).ContinueWith(_ => other.Dispose());
        Assert.False(Settings.Load(At("s.json")).Apps.Default);
        Assert.False(File.Exists(At("s.json.damaged")));
    }
}
