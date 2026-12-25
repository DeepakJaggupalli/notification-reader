using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace NotificationReader;

/// <summary>All choices. Kept in one small file next to the app. Use from the main thread.</summary>
public sealed class Settings
{
    // Choices that can be copied to and from the phone.
    public bool Otp = true, Headphones, NameOnly, Short, NoEmoji, SkipGroups, Quiet, Remind, CatchUp;
    public int QuietStart = 22 * 60, QuietEnd = 7 * 60, Speed = 100, Volume = 100;
    public Rule Apps = new();
    public Dictionary<string, Rule> Chats = new();
    /// <summary>Chats with a star, by app.</summary>
    public Dictionary<string, SortedSet<string>> Important = new();
    /// <summary>What the user typed: words that are always read, words that are never read, and words to say in another way.</summary>
    public string Words = "", Skip = "", SayAs = Logic.ShortForms;

    /// <summary>What the user typed for an app: chats, groups and people to read when not every chat is read. The phone app does not know these.</summary>
    public Dictionary<string, string> Typed = new();

    // Choices for this laptop only.
    public bool Enabled = true, LeaveChats, QuietDnd = true, QuietLocked = true, QuietMic = true, QuietUsing, ReadKey, LastKey, TrayHintShown;
    public string Voice = "";
    /// <summary>Apps and chats that have sent something, the newest chat at the end. Only used to show choices.</summary>
    public Dictionary<string, List<string>> Seen = new();
    /// <summary>The apps on the phone that were here before. Only a new one starts with the choice for "Phone Link".</summary>
    public List<string> Met = new();

    string? path;

    /// <summary>Raised after every change.</summary>
    public event Action? Saved;

    public bool IsImportant(string app, string chat) => Important.TryGetValue(app, out var chats) && chats.Contains(chat);

    public void SetImportant(string app, string chat, bool on)
    {
        if (!Important.TryGetValue(app, out var chats)) Important[app] = chats = new SortedSet<string>(StringComparer.Ordinal);
        if (on) chats.Add(chat); else chats.Remove(chat);
    }

    public Rule ChatRule(string app) => Chats.TryGetValue(app, out var r) ? r : Chats[app] = new Rule();
    bool ReadsEveryChat(string app) => !Chats.TryGetValue(app, out var r) || r.Default;

    public bool ChatOn(string app, string chat) =>
        !Chats.TryGetValue(app, out var r) || r.IsOn(chat) || IsImportant(app, chat) || IsTyped(app, chat);

    /// <summary>The user typed the name of this chat, group or person. One word is enough, so "Family" also stands for "Family group".</summary>
    public bool IsTyped(string app, string name) =>
        !ReadsEveryChat(app) && Typed.TryGetValue(app, out var names) && Logic.HasWord(name, Logic.Words(names));

    /// <summary>The user picked this very chat, so it is read even when group chats are skipped.</summary>
    public bool IsChosen(string app, string chat) => ReadsEveryChat(app) ? IsImportant(app, chat) : ChatOn(app, chat);

    public bool Remember(string app, string chat)
    {
        if (string.IsNullOrWhiteSpace(app)) return false;
        var changed = false;
        if (!Seen.TryGetValue(app, out var chats))
        {
            if (Seen.Count >= 300) return false;
            Seen[app] = chats = new List<string>();
            changed = true;
        }
        if (string.IsNullOrWhiteSpace(chat)) return changed;
        var isNew = chats.RemoveAll(c => c.Equals(chat, StringComparison.CurrentCultureIgnoreCase)) == 0;
        chats.Add(chat);
        // The one that was quiet for the longest time makes room, but not one the user chose or switched off.
        if (chats.Count > 300 && chats.FindIndex(c => !HasChoice(app, c)) is >= 0 and var old) chats.RemoveAt(old);
        return changed || isNew;
    }

    /// <summary>
    /// A new app on the phone starts with the choice for "Phone Link", which stood for all of them before they had their own switches.
    /// When the laptop has an app of that name, there is one switch for both, and it stays as it is. True when the app was new.
    /// </summary>
    public bool Meet(string phoneApp, bool onLaptop = false)
    {
        if (Met.Contains(phoneApp)) return false;
        if (Met.Count >= 300) Met.RemoveAt(0);
        Met.Add(phoneApp);
        if (onLaptop || Seen.ContainsKey(phoneApp) || Apps.On.Contains(phoneApp) || Apps.Off.Contains(phoneApp)) return true;
        // For both ways of reading: every app, and only those that are switched on. The name of the app used to be the chat.
        var wanted = ChatOn(PhoneApps.Link, phoneApp);
        if (!wanted || Apps.Off.Contains(PhoneApps.Link)) Apps.Off.Add(phoneApp);
        if (wanted && Apps.On.Contains(PhoneApps.Link)) Apps.On.Add(phoneApp);
        return true;
    }

    bool HasChoice(string app, string chat) => IsImportant(app, chat) || Chats.TryGetValue(app, out var r) && (r.On.Contains(chat) || r.Off.Contains(chat));

    public static Settings Load()
    {
        var beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NotificationReader.settings.json");
        var inProfile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotificationReader", "settings.json");
        return Load(File.Exists(inProfile) && !File.Exists(beside) || !CanWrite(Path.GetDirectoryName(beside)!) ? inProfile : beside);
    }

    /// <summary>Throws when the file is there but cannot be opened. Starting with other choices would read what the user does not want to hear.</summary>
    public static Settings Load(string file)
    {
        var s = new Settings();
        var text = File.Exists(file) ? Open(file) : null;
        try { if (text != null) s.Read(text, wholeFile: true); }
        catch (Exception) { TryCopy(file, file + ".damaged"); s = new Settings(); }
        s.path = file;
        return s;
    }

    static string Open(string file)
    {
        for (var tries = 1; ; tries++)
            try { return File.ReadAllText(file); }
            catch (IOException) when (tries < 20) { Thread.Sleep(250); } // another program has it open
    }

    public void Save()
    {
        Saved?.Invoke();
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Written beside the old file first, so a crash cannot leave half a file.
            var draft = path + ".new";
            File.WriteAllText(draft, Write(wholeFile: true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(draft, path, null); else File.Move(draft, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The file the phone app can open. Choices that belong to this laptop are left out.</summary>
    public string Export() => Write(wholeFile: false);

    /// <summary>Throws when the text is not a settings file. Nothing is changed in that case.</summary>
    public void Import(string json)
    {
        new Settings().Read(json, wholeFile: false);
        Read(json, wholeFile: false);
        foreach (var p in Chats) foreach (var chat in p.Value.On.Concat(p.Value.Off)) Remember(p.Key, chat);
        foreach (var p in Important) foreach (var chat in p.Value) Remember(p.Key, chat);
        foreach (var app in Apps.On.Concat(Apps.Off)) Remember(app, "");
        Save();
    }

    string Write(bool wholeFile)
    {
        static object Of(Rule r) => new Dictionary<string, object> { ["default"] = r.Default, ["on"] = r.On.ToArray(), ["off"] = r.Off.ToArray() };
        var o = new Dictionary<string, object>
        {
            ["app"] = "notification-reader",
            ["version"] = 1,
            ["settings"] = new Dictionary<string, object>
            {
                ["otp"] = Otp, ["headphones"] = Headphones, ["nameOnly"] = NameOnly, ["short"] = Short, ["noEmoji"] = NoEmoji, ["skipGroups"] = SkipGroups,
                ["quiet"] = Quiet, ["remind"] = Remind, ["catchUp"] = CatchUp,
                ["quietStart"] = QuietStart, ["quietEnd"] = QuietEnd, ["speed"] = Speed, ["volume"] = Volume,
            },
            ["apps"] = Of(Apps),
            ["chats"] = Chats.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => Of(p.Value)),
            ["important"] = Important.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => (object)p.Value.ToArray()),
            ["words"] = Words, ["skip"] = Skip, ["say"] = SayAs, ["typed"] = Typed,
        };
        if (wholeFile)
        {
            o["laptop"] = new Dictionary<string, object>
            {
                ["enabled"] = Enabled, ["leaveChats"] = LeaveChats, ["quietDnd"] = QuietDnd, ["quietLocked"] = QuietLocked,
                ["quietMic"] = QuietMic, ["quietUsing"] = QuietUsing, ["readKey"] = ReadKey, ["lastKey"] = LastKey, ["trayHintShown"] = TrayHintShown, ["voice"] = Voice,
            };
            o["seen"] = Seen.ToDictionary(p => p.Key, p => (object)p.Value.ToArray());
            o["met"] = Met.ToArray();
        }
        return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o);
    }

    void Read(string json, bool wholeFile)
    {
        var o = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
        if (o == null || !"notification-reader".Equals(Get(o, "app")) || Get(o, "settings") is not Dictionary<string, object> s)
            throw new FormatException("Not a Notification Reader file");
        Otp = Flag(s, "otp", true); Headphones = Flag(s, "headphones", false);
        NameOnly = Flag(s, "nameOnly", false); Short = Flag(s, "short", false); NoEmoji = Flag(s, "noEmoji", false); SkipGroups = Flag(s, "skipGroups", false);
        Quiet = Flag(s, "quiet", false); Remind = Flag(s, "remind", false); CatchUp = Flag(s, "catchUp", false);
        QuietStart = Number(s, "quietStart", 22 * 60, 0, 1439); QuietEnd = Number(s, "quietEnd", 7 * 60, 0, 1439);
        Speed = Number(s, "speed", 100, 50, 200); Volume = Number(s, "volume", 100, 10, 100);
        Apps = RuleOf(Get(o, "apps"));
        Chats = Map(Get(o, "chats")).ToDictionary(p => p.Key, p => RuleOf(p.Value));
        // Older files do not have all of these.
        if (Get(o, "important") is Dictionary<string, object> stars)
            Important = stars.ToDictionary(p => p.Key, p => new SortedSet<string>(Names(p.Value), StringComparer.Ordinal));
        if ((Get(o, "typed") ?? Get(Map(Get(o, "laptop")), "typed")) is Dictionary<string, object> typed)
            Typed = typed.ToDictionary(p => p.Key, p => p.Value as string ?? "");
        Words = Get(o, "words") as string ?? Words; Skip = Get(o, "skip") as string ?? Skip; SayAs = Get(o, "say") as string ?? SayAs;
        if (!wholeFile) return;
        var l = Map(Get(o, "laptop"));
        Enabled = Flag(l, "enabled", true); LeaveChats = Flag(l, "leaveChats", false);
        QuietDnd = Flag(l, "quietDnd", true); QuietLocked = Flag(l, "quietLocked", true);
        QuietMic = Flag(l, "quietMic", true); QuietUsing = Flag(l, "quietUsing", false);
        ReadKey = Flag(l, "readKey", false); LastKey = Flag(l, "lastKey", false); TrayHintShown = Flag(l, "trayHintShown", false);
        Voice = Get(l, "voice") as string ?? "";
        Seen = Map(Get(o, "seen")).ToDictionary(p => p.Key, p => Names(p.Value).ToList());
        Met = Names(Get(o, "met")).ToList();
        // Earlier versions also kept first lines that hold a code.
        foreach (var p in Seen.Where(p => !Reader.HasChatName(p.Key, Logic.IsChatApp(p.Key)))) p.Value.RemoveAll(name => Logic.CodeInTitle(name, ""));
    }

    static object? Get(Dictionary<string, object> o, string key) => o.TryGetValue(key, out var v) ? v : null;
    static Dictionary<string, object> Map(object? o) => o as Dictionary<string, object> ?? new();
    static bool Flag(Dictionary<string, object> o, string key, bool d) => Get(o, key) as bool? ?? d;
    static int Number(Dictionary<string, object> o, string key, int d, int min, int max) =>
        Math.Max(min, Math.Min(max, Get(o, key) as int? ?? d));
    static IEnumerable<string> Names(object? o) => o is IEnumerable list and not string ? list.OfType<string>() : Enumerable.Empty<string>();

    static Rule RuleOf(object? o)
    {
        var m = Map(o);
        var r = new Rule { Default = Flag(m, "default", true) };
        r.On.UnionWith(Names(Get(m, "on")));
        r.Off.UnionWith(Names(Get(m, "off")));
        return r;
    }

    static bool CanWrite(string folder)
    {
        var probe = Path.Combine(folder, "nr-" + Guid.NewGuid().ToString("N") + ".tmp");
        try { using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static void TryCopy(string from, string to)
    {
        try { File.Copy(from, to, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
