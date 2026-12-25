using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.UI.Notifications;

namespace NotificationReader;

/// <summary>
/// The apps on the user's phone, whose notifications Microsoft's Phone Link shows on the laptop. Windows tells other apps only "Phone Link",
/// but it keeps the name of the phone app in its own list. That is where the name is looked up: only names, never a message, and nothing is changed.
/// </summary>
static class PhoneApps
{
    public const string Link = "Phone Link";
    const string Package = "Microsoft.YourPhone_8wekyb3d8bbwe!", OneApp = Package + "YourPhoneNotifications_";
    static readonly string Kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
    const string NameOf = "(select AssetValue from HandlerAssets a where a.HandlerId = h.RecordId and a.AssetKey = 'DisplayName')";

    /// <summary>True when Phone Link showed this one.</summary>
    public static bool Sent(UserNotification n)
    {
        try { return n.AppInfo.AppUserModelId.StartsWith(Package, StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is COMException or NullReferenceException or ArgumentException) { return false; }
    }

    /// <summary>Which phone app each notification is from, such as "WhatsApp Business". Phone Link itself stays "Phone Link". Without an entry, Windows does not say.</summary>
    public static async Task<Dictionary<uint, string>> Names(IReadOnlyCollection<uint> notifications)
    {
        var names = new Dictionary<uint, string>();
        // Windows may write its list a moment later.
        for (var tries = 0; names.Count < notifications.Count && tries < 5; tries++)
        {
            if (tries > 0) await Task.Delay(100);
            names = Ask($"select n.Id, {NameOf} from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Id in ({string.Join(",", notifications)})")
                .GroupBy(row => uint.Parse(row[0])).ToDictionary(g => g.Key, g => g.First()[1] is { Length: > 0 } name ? name : Link);
        }
        if (names.Count < notifications.Count) Log.Write($"PHONE {notifications.Count - names.Count} without a name");
        return names;
    }

    /// <summary>
    /// The app on the phone, or null when Phone Link speaks for itself. Phone Link usually writes the name of the app above the message.
    /// That line is only used when Windows does not say the name.
    /// </summary>
    public static string? Which(string? name, IReadOnlyList<string> texts)
    {
        if (name != null) return name == Link ? null : name;
        var first = Logic.Plain(texts[0]);
        return (texts.Count > 2 || texts.Count == 2 && Logic.IsChatApp(first)) && !Logic.CodeInTitle(first, string.Join(" ", texts.Skip(1))) ? first : null;
    }

    /// <summary>Every phone app that has sent something to this laptop. Empty when no phone was ever linked.</summary>
    public static List<string> All() => Ask($"select '', {NameOf} from NotificationHandler h where h.ParentId = '{Package}App'")
        .Select(row => row[1]).Where(name => name.Length > 0 && name != Link).Distinct().ToList();

    /// <summary>When an app on the phone last sent something to this laptop. Null when no phone was ever linked.</summary>
    public static DateTime? Last()
    {
        using var senders = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
        long last = 0;
        foreach (var name in senders?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            if (!name.StartsWith(OneApp, StringComparison.OrdinalIgnoreCase)) continue;
            using var app = senders!.OpenSubKey(name);
            if (app?.GetValue("LastNotificationAddedTime") is long time && time > last) last = time;
        }
        return last > 0 ? DateTime.FromFileTime(last) : null;
    }

    /// <summary>The first two columns of the answer. Empty when this version of Windows keeps its list in another way.</summary>
    static List<string[]> Ask(string question)
    {
        const int readOnly = 1, row = 100, done = 101;
        var rows = new List<string[]>();
        IntPtr list = default, answer = default;
        try
        {
            if (!File.Exists(Kept)) return rows;
            var result = sqlite3_open_v2(Encoding.UTF8.GetBytes(Kept + "\0"), out list, readOnly, IntPtr.Zero);
            if (result == 0) { sqlite3_busy_timeout(list, 200); result = sqlite3_prepare16_v2(list, question, -1, out answer, IntPtr.Zero); }
            if (result == 0)
                while ((result = sqlite3_step(answer)) == row)
                    rows.Add(new[] { Text(answer, 0), Logic.Plain(Text(answer, 1)) });
            if (result != done) Log.Write($"PHONE the list of Windows cannot be read: {result}");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or IOException) { Log.Write("PHONE " + e.Message); }
        finally
        {
            if (answer != default) sqlite3_finalize(answer);
            if (list != default) sqlite3_close_v2(list);
        }
        return rows;
    }

    static string Text(IntPtr answer, int column) => Marshal.PtrToStringUni(sqlite3_column_text16(answer, column)) ?? "";

    // The database functions that are part of Windows.
    [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] file, out IntPtr list, int how, IntPtr system);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_busy_timeout(IntPtr list, int milliseconds);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr list, string question, int bytes, out IntPtr answer, IntPtr rest);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr answer);
    [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_text16(IntPtr answer, int column);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr answer);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close_v2(IntPtr list);
}
