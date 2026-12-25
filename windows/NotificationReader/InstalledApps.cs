using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace NotificationReader;

/// <summary>The apps in the start menu and the apps on a linked phone. Windows uses the same names for their notifications.</summary>
static class InstalledApps
{
    const RegexOptions NoCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex NotAnApp = new(@"^https?:|\.(txt|chm|html?|url|pdf|rtf|md|msc|bat|cmd)$", NoCase);
    static readonly Regex Extra = new(@"\b(uninstall|readme|release notes|documentation|manuals?|help|faqs?|website)\b", NoCase);

    /// <summary>The names of the laptop's apps. Empty until they were looked up.</summary>
    public static ICollection<string> Names { get; private set; } = Array.Empty<string>();

    /// <summary>The name of every app on the laptop, and whether it has sent a notification before, and the names of the phone's apps.</summary>
    public static Task<(Dictionary<string, bool> Laptop, List<string> Phone)> Find()
    {
        var done = new TaskCompletionSource<(Dictionary<string, bool>, List<string>)>();
        // Windows only gives this list to a thread of this kind.
        var thread = new Thread(() =>
        {
            Dictionary<string, bool> apps = new();
            List<string> phone = new();
            try { phone = PhoneApps.All(); apps = Read(); Names = apps.Keys; }
            catch (Exception e) { Log.Write("APPS " + e.Message); }
            done.SetResult((apps, phone));
        }) { IsBackground = true, Name = "Apps" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    static Dictionary<string, bool> Read()
    {
        using var known = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
        var senders = new HashSet<string>(known?.GetSubKeyNames() ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var apps = new Dictionary<string, bool>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        var items = shell.NameSpace("shell:AppsFolder").Items();
        for (int i = 0, count = items.Count; i < count; i++)
        {
            var item = items.Item(i);
            string name = item.Name ?? "", id = item.Path ?? "";
            name = name.Trim();
            var sent = senders.Contains(id);
            if (name.Length == 0 || name == "Notification Reader" || NotAnApp.IsMatch(id) || (!sent && Extra.IsMatch(name))) continue;
            apps[name] = sent || (apps.TryGetValue(name, out var before) && before);
        }
        return apps;
    }
}
