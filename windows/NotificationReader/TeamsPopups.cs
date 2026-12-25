using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace NotificationReader;

/// <summary>
/// Microsoft Teams draws its own pop-ups and leaves nothing in the notification centre,
/// so this reads them from the screen, the way a screen reader does.
/// </summary>
sealed class TeamsPopups
{
    public const string App = "Microsoft Teams";
    const string WindowType = "TeamsWebView";
    const RegexOptions NoCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>A bar or a small window of a running call has one of these buttons. It is not a message.</summary>
    static readonly Regex InCall = new(@"\b(leave|hang up|stop (sharing|presenting))\b", NoCase);
    /// <summary>The time of a message, behind the name or below it.</summary>
    static readonly Regex Time = new(@"^now$|(^|\s+)(just now|[0-9]+ ?(s|sec|m|min|h|hr)s?( ago)?|[0-9]{1,2}[:.][0-9]{2}( ?[ap]\.?m\.?)?)$", NoCase);
    /// <summary>Teams marks the name and the text of a message with the id of its chat.</summary>
    static readonly Regex Part = new("notification-(?:toast-title|main-text)-(?<chat>.+)$");
    static readonly Regex OnlyEmoji = new("^(?:[\uD83C-\uD83E][\uDC00-\uDFFF]|[\u2600-\u27BF\u2B00-\u2BFF\uFE0F\u200D])+$");

    /// <summary>What each pop-up said at the last look.</summary>
    readonly Dictionary<IntPtr, Dictionary<string, List<string>>> before = new();
    bool busy;

    /// <summary>The messages that are new since the last look: the name of the chat, and what it says.</summary>
    public async Task<List<(string Title, string Text, bool IsGroup)>> Look()
    {
        var messages = new List<(string, string, bool)>();
        if (busy) return messages;
        busy = true;
        try
        {
            var open = Open();
            foreach (var closed in before.Keys.Except(open).ToList()) before.Remove(closed);
            foreach (var window in open)
            {
                if (await Task.Run(() => Settled(window)) is not { } now) continue;
                before.TryGetValue(window, out var old);
                // A pop-up without any text is still worth telling.
                if (now.Count == 0 && old == null) messages.Add(("", "new message", false));
                if (now.Count > 0 || old == null) before[window] = now;
                foreach (var chat in now)
                {
                    var fresh = NewIn(old != null && old.TryGetValue(chat.Key, out var lines) ? lines : new(), chat.Value);
                    if (fresh.Count == 0) continue;
                    // Teams marked the name, so a time at the end belongs to it: "Stand-up 10:30".
                    var (title, text) = chat.Key.Length > 0 && fresh.Count > 1 ? (fresh[0], string.Join(". ", fresh.Skip(1))) : Split(fresh);
                    messages.Add((title, text, IsGroup(chat.Key)));
                }
            }
        }
        finally { busy = false; }
        return messages;
    }

    /// <summary>True while the user has a window of Teams in front.</summary>
    public static bool InFront()
    {
        var type = new StringBuilder(WindowType.Length + 2);
        GetClassName(GetForegroundWindow(), type, type.Capacity);
        return type.ToString() == WindowType;
    }

    /// <summary>The pop-ups on the screen: Teams windows without a frame that stay on top and are not in the taskbar.</summary>
    static List<IntPtr> Open()
    {
        const int style = -16, extraStyle = -20, frame = 0x00C00000, onTopAndNotInTaskbar = 0x88;
        var open = new List<IntPtr>();
        for (var h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, WindowType, null)) != IntPtr.Zero;)
            if (IsWindowVisible(h) && (GetWindowLong(h, extraStyle) & onTopAndNotInTaskbar) == onTopAndNotInTaskbar && (GetWindowLong(h, style) & frame) == 0) open.Add(h);
        return open;
    }

    /// <summary>
    /// What a pop-up says, as soon as it stops changing: Teams fills it in while it appears.
    /// Null when it went away or belongs to a running call.
    /// </summary>
    static async Task<Dictionary<string, List<string>>?> Settled(IntPtr window)
    {
        Dictionary<string, List<string>> last = new();
        for (var i = 0; i < 15; i++)
        {
            Dictionary<string, List<string>>? now;
            try { now = Chats(AutomationElement.FromHandle(window)); }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or TimeoutException or InvalidOperationException) { now = null; }
            if (now == null) return null;
            if (now.Count > 0 && Same(now, last)) return now;
            // It is closing. What was seen of it counts, but an empty one says nothing.
            if (!IsWindowVisible(window)) return last.Count > 0 ? last : null;
            last = now;
            await Task.Delay(200).ConfigureAwait(false);
        }
        return last;
    }

    static bool Same(Dictionary<string, List<string>> a, Dictionary<string, List<string>> b) =>
        a.Count == b.Count && a.All(chat => b.TryGetValue(chat.Key, out var lines) && lines.SequenceEqual(chat.Value));

    /// <summary>
    /// The lines of each chat in a pop-up, the name first. When Teams did not mark them, all lines are together
    /// and there is no id. Null when it belongs to a running call.
    /// </summary>
    static Dictionary<string, List<string>>? Chats(AutomationElement window)
    {
        var all = new CacheRequest { TreeScope = TreeScope.Subtree, TreeFilter = Automation.RawViewCondition, AutomationElementMode = AutomationElementMode.None };
        all.Add(AutomationElement.NameProperty);
        all.Add(AutomationElement.ControlTypeProperty);
        all.Add(AutomationElement.BoundingRectangleProperty);
        all.Add(AutomationElement.AutomationIdProperty);
        var page = window.GetUpdatedCache(all);
        List<string> lines = new(), buttons = new();
        Read(page, lines, buttons);
        if (buttons.Any(b => InCall.IsMatch(b))) return null;
        var chats = new Dictionary<string, List<string>>();
        Find(page);
        if (chats.Count == 0 && lines.Where(l => l != App).ToList() is { Count: > 0 } rest) chats[""] = rest;
        return chats;

        void Find(AutomationElement parent)
        {
            foreach (AutomationElement e in parent.CachedChildren)
            {
                if (Part.Match(e.Cached.AutomationId ?? "") is not { Success: true } part) { Find(e); continue; }
                var texts = new List<string>();
                Read(e, texts, buttons);
                if (texts.Count == 0) continue;
                var id = part.Groups["chat"].Value;
                if (!chats.TryGetValue(id, out var chat)) chats[id] = chat = new();
                chat.Add(string.Join(" ", texts));
            }
        }
    }

    /// <summary>Chats of two people have an id that ends in another way or, with someone from outside, starts with "uni01".</summary>
    internal static bool IsGroup(string id) => id.EndsWith("@thread.v2", StringComparison.Ordinal) && !id.Contains(":uni01_");

    /// <summary>Collects the texts under an element, as lines. Buttons and boxes to type in are left out.</summary>
    static void Read(AutomationElement parent, List<string> lines, List<string> buttons)
    {
        var line = "";
        var bottom = double.NaN;
        void End()
        {
            if (line.Trim() is { Length: > 0 } done) lines.Add(done);
            (line, bottom) = ("", double.NaN);
        }
        void Add(string text, Rect place)
        {
            if (!place.IsEmpty && place.Top >= bottom - 2) End();
            line = Join(line, text);
            if (!place.IsEmpty) bottom = place.Bottom;
        }
        foreach (AutomationElement e in parent.CachedChildren)
        {
            var type = e.Cached.ControlType;
            var name = e.Cached.Name ?? "";
            var place = e.Cached.BoundingRectangle;
            // Teams repeats the whole message in a tiny text that only screen readers see.
            if (!place.IsEmpty && (place.Width < 5 || place.Height < 5)) continue;
            if (type == ControlType.Text || type == ControlType.Hyperlink) Add(Inline(e), place);
            else if (type == ControlType.Image) { if (OnlyEmoji.IsMatch(name)) Add(name, place); }
            else
            {
                End();
                if (type == ControlType.Edit) continue;
                // A pop-up can be one large button with all the texts inside.
                if (type == ControlType.Button && Texts(e) < 2) buttons.Add(name);
                else Read(e, lines, buttons);
            }
        }
        End();
    }

    static string Inline(AutomationElement e) =>
        e.Cached.Name is { Length: > 0 } name ? name : e.CachedChildren.Cast<AutomationElement>().Aggregate("", (all, child) => Join(all, Inline(child)));

    static int Texts(AutomationElement e) =>
        e.CachedChildren.Cast<AutomationElement>().Sum(child => child.Cached.ControlType == ControlType.Text ? 1 : Texts(child));

    static string Join(string a, string b) =>
        a.Length > 0 && b.Length > 0 && char.IsLetterOrDigit(a[a.Length - 1]) && char.IsLetterOrDigit(b[0]) ? a + " " + b : a + b;

    /// <summary>What was added to a pop-up that was already on the screen. It starts with who it is from.</summary>
    internal static List<string> NewIn(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        var rest = now.ToList();
        foreach (var line in old) rest.Remove(line);
        // The same person wrote again, or another person wrote the same.
        if (rest.Count == 1 && now.Count > 1) return rest[0] == now[0] ? now.ToList() : new() { now[0], rest[0] };
        return rest;
    }

    internal static (string Title, string Text) Split(IReadOnlyList<string> lines)
    {
        if (lines.Count == 1) return ("", lines[0]);
        var text = lines.Skip(lines.Count > 2 && Time.Replace(lines[1], "").Length == 0 ? 2 : 1);
        return (Time.Replace(lines[0], ""), string.Join(". ", text));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder type, int size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int what);
}
