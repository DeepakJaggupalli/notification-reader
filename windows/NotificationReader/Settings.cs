using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace NotificationReader;

/// <summary>All choices. Kept in one small file next to the app. Use from the main thread.</summary>
public sealed class Settings
{
    // Choices that can be copied to and from the phone.
    public bool Otp = true, Headphones, NameOnly, Quiet;
    public int QuietStart = 22 * 60, QuietEnd = 7 * 60, Speed = 100;
    public Rule Apps = new();
    public Dictionary<string, Rule> Chats = new();

    // Choices for this laptop only.
    public bool Enabled = true, LeaveChats, QuietLocked = true, QuietMic = true, QuietFullScreen, TrayHintShown;
    public string Voice = "";
    /// <summary>Apps and chats that have sent something, only used to show choices.</summary>
    public Dictionary<string, SortedSet<string>> Seen = new();

    string? path;

    public Rule ChatRule(string app) => Chats.TryGetValue(app, out var r) ? r : Chats[app] = new Rule();
    public bool ChatOn(string app, string chat) => !Chats.TryGetValue(app, out var r) || r.IsOn(chat);

    public bool Remember(string app, string chat)
    {
        if (string.IsNullOrWhiteSpace(app)) return false;
        var changed = false;
        if (!Seen.TryGetValue(app, out var chats))
        {
            if (Seen.Count >= 300) return false;
            Seen[app] = chats = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(chat) && chats.Count < 300) changed |= chats.Add(chat);
        return changed;
    }

    public static Settings Load()
    {
        var beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "NotificationReader.settings.json");
        var inProfile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NotificationReader", "settings.json");
        return Load(File.Exists(inProfile) && !File.Exists(beside) || !CanWrite(Path.GetDirectoryName(beside)!) ? inProfile : beside);
    }

    public static Settings Load(string file)
    {
        var s = new Settings();
        try { if (File.Exists(file)) s.Read(File.ReadAllText(file), wholeFile: true); }
        catch (Exception) { TryCopy(file, file + ".damaged"); s = new Settings(); }
        s.path = file;
        return s;
    }

    public void Save()
    {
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
                ["otp"] = Otp, ["headphones"] = Headphones, ["nameOnly"] = NameOnly, ["quiet"] = Quiet,
                ["quietStart"] = QuietStart, ["quietEnd"] = QuietEnd, ["speed"] = Speed,
            },
            ["apps"] = Of(Apps),
            ["chats"] = Chats.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => Of(p.Value)),
        };
        if (wholeFile)
        {
            o["laptop"] = new Dictionary<string, object>
            {
                ["enabled"] = Enabled, ["leaveChats"] = LeaveChats, ["quietLocked"] = QuietLocked, ["quietMic"] = QuietMic,
                ["quietFullScreen"] = QuietFullScreen, ["trayHintShown"] = TrayHintShown, ["voice"] = Voice,
            };
            o["seen"] = Seen.ToDictionary(p => p.Key, p => (object)p.Value.ToArray());
        }
        return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o);
    }

    void Read(string json, bool wholeFile)
    {
        var o = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
        if (o == null || !"notification-reader".Equals(Get(o, "app")) || Get(o, "settings") is not Dictionary<string, object> s)
            throw new FormatException("Not a Notification Reader file");
        Otp = Flag(s, "otp", true); Headphones = Flag(s, "headphones", false);
        NameOnly = Flag(s, "nameOnly", false); Quiet = Flag(s, "quiet", false);
        QuietStart = Number(s, "quietStart", 22 * 60, 0, 1439); QuietEnd = Number(s, "quietEnd", 7 * 60, 0, 1439);
        Speed = Number(s, "speed", 100, 50, 200);
        Apps = RuleOf(Get(o, "apps"));
        Chats = Map(Get(o, "chats")).ToDictionary(p => p.Key, p => RuleOf(p.Value));
        if (!wholeFile) return;
        var l = Map(Get(o, "laptop"));
        Enabled = Flag(l, "enabled", true); LeaveChats = Flag(l, "leaveChats", false);
        QuietLocked = Flag(l, "quietLocked", true); QuietMic = Flag(l, "quietMic", true);
        QuietFullScreen = Flag(l, "quietFullScreen", false); TrayHintShown = Flag(l, "trayHintShown", false);
        Voice = Get(l, "voice") as string ?? "";
        Seen = Map(Get(o, "seen")).ToDictionary(p => p.Key, p => new SortedSet<string>(Names(p.Value), StringComparer.CurrentCultureIgnoreCase));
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
