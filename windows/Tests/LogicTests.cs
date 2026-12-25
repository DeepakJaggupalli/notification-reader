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
