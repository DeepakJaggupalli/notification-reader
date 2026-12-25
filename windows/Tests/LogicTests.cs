using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using NotificationReader;
using Xunit;
using Json = System.Collections.Generic.Dictionary<string, object>;

/// <summary>Runs every case in shared/cases.json, the same list the Android tests use.</summary>
public class LogicTests
{
    internal static string Shared(string file) => File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shared", file));
    static readonly Json Cases = (Json)new JavaScriptSerializer().DeserializeObject(Shared("cases.json"));

    static object[] All(string key) { var a = (object[])Cases[key]; Assert.NotEmpty(a); return a; }
    static IEnumerable<Json> Objects(string key) => All(key).Cast<Json>();
    static IEnumerable<object[]> Pairs(string key) => All(key).Cast<object[]>();
    static string[] Strings(object a) => ((object[])a).Cast<string>().ToArray();
    static bool Flag(Json o, string key) => o.TryGetValue(key, out var v) && (bool)v;
    static string Show(Json o) => new JavaScriptSerializer().Serialize(o);

    [Fact] public void Codes() { foreach (var c in Objects("codes")) Assert.True((bool)c["hidden"] == Logic.HidesCode((string)c["title"], (string)c["text"], (bool)c["chat"]), Show(c)); }
    [Fact] public void Titles() { foreach (var c in Objects("titles")) Assert.True((bool)c["code"] == Logic.CodeInTitle((string)c["title"], (string)c["text"]), Show(c)); }
    [Fact] public void QuietHours() { foreach (var c in Objects("quiet")) Assert.True((bool)c["quiet"] == Logic.InQuietHours((int)c["now"], (int)c["start"], (int)c["end"]), Show(c)); }
    [Fact] public void Names() { foreach (var c in Pairs("names")) Assert.Equal(c[1], Logic.ChatName((string)c[0])); }
    [Fact] public void Clean() { foreach (var c in Pairs("clean")) Assert.Equal(c[1], Logic.CleanText((string)c[0])); }
    [Fact] public void Languages() { foreach (var c in Pairs("languages")) Assert.Equal(c[1], Logic.Language((string)c[0]) ?? ""); }
    [Fact] public void ChatApps() { foreach (var c in Pairs("chatApps")) Assert.True((bool)c[1] == Logic.IsChatApp((string)c[0]), (string)c[0]); }

    [Fact]
    public void Sentences()
    {
        foreach (var c in Objects("sentences"))
        {
            var voices = c.TryGetValue("voices", out var v) ? Strings(v) : Array.Empty<string>();
            var before = c.TryGetValue("after", out var b) ? Of((Json)b) : null;
            var style = new SpeechStyle(Flag(c, "short"), !Flag(c, "noEmoji"), Logic.SayAs(c.TryGetValue("saying", out var s) ? (string)s : ""));
            Assert.Equal(c["say"], Logic.Sentence(Of(c), voices.Contains, before, style));
        }
    }

    static Announcement Of(Json c) => new(
        (string)c["app"], (string)c["chat"], (string)c["sender"], c.TryGetValue("text", out var t) ? (string)t : "", Flag(c, "nameOnly"), Flag(c, "hidden"))
        { IsChat = Flag(c, "isChat"), Asked = Flag(c, "asked") };

    [Fact] public void ShortForms() => Assert.Equal(Strings(Cases["shortForms"]), Logic.ShortForms.Split('\n'));
    [Fact] public void TypedWords() { foreach (var c in Pairs("typed")) Assert.Equal(Strings(c[1]), Logic.Words((string)c[0])); }
    [Fact] public void Words() { foreach (var c in Objects("words")) Assert.True((bool)c["has"] == Logic.HasWord((string)c["text"], Strings(c["words"])), Show(c)); }
    [Fact] public void Missed() { foreach (var c in Objects("missed")) Assert.Equal(c["say"], Logic.Missed(Strings(c["apps"]))); }

    [Fact]
    public void Queues()
    {
        foreach (var c in Objects("queues"))
        {
            var queue = ((object[])c["queue"]).Select(Strings)
                .Select((m, i) => new Announcement(m[0], m[1], m[2], m[3]) { IsChat = m[0] == "WhatsApp", Asked = Flag(c, "asked"), Important = c.TryGetValue("important", out var n) && i.Equals(n) }).ToList();
            Assert.Equal(c["next"], Logic.Sentence(Logic.Next(queue, (bool)c["short"]), _ => true));
            Assert.Equal(c["left"], queue.Count);
        }
    }

    [Fact]
    public void CutOffMessagesAreCountedWithTheNewOnes()
    {
        Announcement Message(string text) => new("WhatsApp", "Family", "Ravi", text) { IsChat = true };
        var queue = new List<Announcement> { Message("4 messages") with { Sender = "", Count = 4 }, Message("one"), Message("two"), Message("three") };
        var next = Logic.Next(queue, keepShort: true);
        Assert.Equal(("7 messages", 7, 0), (next.Text, next.Count, queue.Count));
    }

    [Fact]
    public void RemindersSayWhatTheyAre()
    {
        var a = new Announcement("Outlook", "Outlook", "", "the server is down") { Reminder = 7 };
        Assert.Equal("Reminder, Outlook: the server is down", Logic.Sentence(a, _ => true));
        var chat = new Announcement("WhatsApp", "Family", "Ravi", "call me") { IsChat = true };
        Assert.Equal("Reminder, WhatsApp, Ravi in Family: call me", Logic.Sentence(chat with { Reminder = 7 }, _ => true, before: chat));
    }

    /// <summary>Nothing else is read while the app looks at a text, so a strange one must not take minutes.</summary>
    [Fact]
    public void StrangeTextsAreQuick()
    {
        var watch = Stopwatch.StartNew();
        foreach (var start in new[] { "verification", "password", "your code is", "the code", "code for", "cvv", "enter", "https://", "~", "(3" })
            foreach (var part in new[] { " ", "a", "9", "a ", "9 ", ": ", "- ", "*", "😀", "అ " })
            {
                var text = start + string.Concat(Enumerable.Repeat(part, 2000)) + "x";
                Logic.HidesCode(text, text, isChat: false);
                Logic.Sentence(new Announcement(Logic.ChatName(text), text, "", Logic.FromGroup(text).Text, Hidden: true) { IsChat = true }, _ => true);
                Logic.Sentence(new Announcement("WhatsApp", "Family", "", text) { IsChat = true }, _ => false, style: new SpeechStyle(true, false, Logic.SayAs(Logic.ShortForms)));
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"'{start}' and many '{part}' took too long");
            }
    }

    /// <summary>WhatsApp for Windows writes "~ Ravi", an invisible mark, a colon and then the message. Teams writes only "Ravi: ", but says that it is a group.</summary>
    [Theory]
    [InlineData("~ Ravi Kumar\u200E: hello there", false, "Ravi Kumar", "hello there")]
    [InlineData("Ravi\u200E: see: this\nand that", false, "Ravi", "see: this\nand that")]
    [InlineData("~ Ravi: hello", false, "Ravi", "hello")]
    [InlineData("Note: buy milk", false, "", "Note: buy milk")]
    [InlineData("\u200E\u2764\uFE0F", false, "", "\u2764\uFE0F")]
    [InlineData("Ravi Kumar: see: this", true, "Ravi Kumar", "see: this")]
    [InlineData("Ravi:", true, "Ravi", "")] // only a picture
    [InlineData("see you at 10:30", true, "", "see you at 10:30")]
    [InlineData("https://a.b/c", true, "", "https://a.b/c")]
    public void Groups(string text, bool isGroup, string sender, string message) => Assert.Equal((sender, message), Logic.FromGroup(text, isGroup));

    /// <summary>Android writes the group and the sender above the message.</summary>
    [Theory]
    [InlineData("Family: Ravi Kumar", "Family", "Ravi Kumar")]
    [InlineData("Family (3 messages): Ravi", "Family", "Ravi")]
    [InlineData("Project: Phase 2: Ravi", "Project: Phase 2", "Ravi")]
    [InlineData("Ravi Kumar", "Ravi Kumar", "")]
    [InlineData("Ravi (2 messages)", "Ravi", "")]
    [InlineData("Stand-up 10:30", "Stand-up 10:30", "")]
    [InlineData("", "", "")]
    public void GroupsOfAPhone(string title, string chat, string sender) => Assert.Equal((chat, sender), Logic.FromTitle(title));

    /// <summary>Above the message of a chat app is a name, also when a group is called "Code review". "Your login code" is no name.</summary>
    [Theory]
    [InlineData("Your login code", "4829. Do not share it", true)]
    [InlineData("Your login code", "Enter 4829 to continue", true)]
    [InlineData("Login code", "K3P-9XQ", true)]
    [InlineData("Login code: 4829", "Tap to copy", true)]
    [InlineData("Login code: K3P-9XQ", "Tap to copy", true)]
    [InlineData("Your code is 482910", "Tap to copy", true)]
    [InlineData("Your code is 2024", "Tap to copy", true)]
    [InlineData("Your login code 2024", "Tap to copy", true)]
    [InlineData("482910 is your code: tap to copy", "", true)]
    [InlineData("Instagram: Your login code", "4829", true)]
    [InlineData("Slack: 482910 is your login code", "Tap to copy", true)]
    [InlineData("Slack: Confirmation code", "ABC-XYZ", true)]
    [InlineData("आपका कोड: 482910 है", "Tap to copy", true)]
    [InlineData("Verification: 482910", "Tap to copy", true)]
    [InlineData("482910 to log in", "Tap to copy", true)]
    [InlineData("4829", "is your code for the lift", true)]
    [InlineData("Code review: Ravi", "PR 4821 is ready for you", false)]
    [InlineData("Code review: +91 98765 43210", "good morning", false)]
    [InlineData("Pin group: Ravi", "I paid 1500 for the tickets", false)]
    [InlineData("Dress code 2024: Ravi", "good morning", false)]
    [InlineData("Pin code 500081: Ravi", "good morning", false)]
    [InlineData("Wifi password: Ravi", "good morning", false)]
    [InlineData("Code Club 2024", "good morning", false)]
    [InlineData("Batch 2024: Ravi", "password: sunrise", false)]
    [InlineData("57575", "Use code SAVE for 20% off your next order", false)]
    [InlineData("575757", "Your parcel arrives today", false)]
    [InlineData("Code review: ravi_92", "good morning", false)]
    [InlineData("Ravi", "my OTP is 482910", false)]
    [InlineData("विपिन", "I will send 1500 today", false)]
    public void ATitleThatIsNoName(string title, string text, bool code) => Assert.Equal(code, Logic.CodeWithTitle(title, text));

    [Theory]
    [InlineData("WhatsApp Business", "5 messages from 3 chats", true)]
    [InlineData("WhatsApp Business", "2 new messages", true)]
    [InlineData("", "Checking for new messages…", true)]
    [InlineData("Ravi", "2 new messages", false)] // somebody can write this
    [InlineData("WhatsApp Business", "Your backup could not be finished", false)]
    public void WhatAChatAppSaysAboutItself(string title, string text, bool noMessage) => Assert.Equal(noMessage, Logic.IsNoMessage("WhatsApp Business", title, text));

    [Theory]
    [InlineData("Family", "Ravi", "dinner is ready", "Family", "Ravi", "dinner is ready", true)]
    [InlineData("Family", "Ravi", "dinner is ready!", "Family", "", "Ravi: dinner  is ready", true)]
    [InlineData("Family \U0001F3E0", "Ravi", "ok", "Family", "Ravi", "ok", true)]
    [InlineData("Family", "Ravi", "ok", "Family", "Ravi", "okay", false)]
    [InlineData("Family", "Ravi", "ok", "Office", "Ravi", "ok", false)]
    [InlineData("Ravi", "", "\U0001F44D", "Ravi", "", "\U0001F44D", true)]
    [InlineData("Ravi", "", "\U0001F44D", "Ravi", "", "\u2764\uFE0F", false)]
    [InlineData("Ravi", "", "\U0001F44D", "Ravi", "", "ok", false)]
    [InlineData("Ravi", "", "are you coming to the office today or do you want to work from home like last week", "Ravi", "", "are you coming to the office today or do you want to work from home like…", true)]
    [InlineData("Ravi", "", "are you coming", "Ravi", "", "are you coming to the office today", false)]
    [InlineData("Weekly plan", "Ravi Kumar", "are you coming to the meeting?", "Ravi Kumar in Weekly plan", "", "are you coming to the meeting?", true)]
    [InlineData("Weekly plan", "Ravi Kumar", "are you coming to the meeting?", "Weekly plan", "", "Ravi Kumar: are you coming to the meeting?", true)]
    [InlineData("Family", "Ravi", "ok", "Ravi", "", "ok", false)] // in the group and to you alone
    [InlineData("Family", "Ravi", "please bring the papers", "Office", "Sita", "please bring the papers", false)]
    [InlineData("Family", "Ravi", "Happy birthday Sita", "Family", "Anil", "Happy birthday Sita", false)] // two people
    [InlineData("Family", "Ravi", "Happy birthday Sita", "Family", "Ravi Kumar", "Happy birthday Sita", true)]
    [InlineData("Sri Venkateswara Nilayam Residents Association", "Ravi", "yes", "Sri Venkateswara Nilayam Residents Association", "Ravi", "yes but only after 8", false)]
    [InlineData("Ravi", "", "\u0906\u091C", "Ravi", "", "\u0906\u091C\u093E", false)] // "today" and "come"
    [InlineData("Ravi", "", "\u0C26\u0C42\u0C30\u0C02", "Ravi", "", "\u0C26\u0C3E\u0C30\u0C3F", false)] // "far" and "way"
    [InlineData("Ravi Kumar", "", "Budget. The new numbers for March are in the file", "Ravi Kumar", "", "Budget The new numbers for March are in the file, please have a look", true)]
    public void TheSameMessageFromBoth(string chat1, string sender1, string text1, string chat2, string sender2, string text2, bool same)
    {
        Announcement laptop = new("WhatsApp", chat1, sender1, text1) { IsChat = true }, phone = new("WhatsApp Business", chat2, sender2, text2) { IsChat = true };
        Assert.Equal(same, Logic.IsSameMessage(laptop, phone));
        Assert.Equal(same, Logic.IsSameMessage(phone, laptop));
    }

    [Theory]
    [InlineData("WhatsApp", "WhatsApp Business", true)]
    [InlineData("Microsoft Teams", "Teams", true)]
    [InlineData("Telegram Desktop", "Telegram X", true)]
    [InlineData("Google Chrome", "WhatsApp Business", true)] // the website of WhatsApp
    [InlineData("WhatsApp", "Phone Link", true)] // Windows did not say which app
    [InlineData("Microsoft Teams", "WhatsApp Business", false)]
    [InlineData("WhatsApp", "Messages", false)]
    public void TheSameWordsInAnotherApp(string laptop, string phone, bool same) =>
        Assert.Equal(same, Logic.IsSameMessage(new(laptop, "Ravi", "", "hi"), new(phone, "Ravi", "", "hi")));

    [Fact]
    public void Rules()
    {
        foreach (var c in Objects("rules"))
        {
            var r = new Rule { Default = (bool)c["default"] };
            r.On.UnionWith(Strings(c["on"]));
            r.Off.UnionWith(Strings(c["off"]));
            var name = (string)c["name"];
            Assert.True((bool)c["is"] == r.IsOn(name), Show(c));
            r.Set(name, false); Assert.False(r.IsOn(name));
            r.Set(name, true); Assert.True(r.IsOn(name));
        }
    }

    [Fact]
    public void LongTextIsCutAtAWord()
    {
        var s = Logic.CleanText(string.Concat(Enumerable.Repeat("word ", 400)));
        Assert.True(s.Length <= 1010);
        Assert.EndsWith("word, and more", s);
    }

    [Fact]
    public void RepeatsAreRemembered()
    {
        var r = new Repeats(TimeSpan.FromSeconds(1));
        var t = new DateTime(2026, 1, 1);
        Assert.False(r.Seen("a", t));
        Assert.True(r.Seen("a", t.AddMilliseconds(900)));
        Assert.True(r.Seen("a", t.AddMilliseconds(1800)));
        Assert.False(r.Seen("b", t.AddMilliseconds(1800)));
        Assert.False(r.Seen("a", t.AddMilliseconds(3000)));
    }
}
