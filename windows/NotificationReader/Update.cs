using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace NotificationReader;

/// <summary>
/// A new version is opened where the browser saved it. The old one is in another folder, together with the choices,
/// so the new one offers to take its place there.
/// </summary>
static class Update
{
    /// <summary>An older version in another folder: the one that is running, or the one that starts with Windows.</summary>
    public static string? OlderCopy() =>
        Running().Select(PathOf).Append(Program.StartsFrom).FirstOrDefault(file => file != null && File.Exists(file) && !Is(file, Program.Exe) && VersionOf(file) < VersionOf(Program.Exe));

    public static bool IsWanted(string old) => MessageBox.Show(
        $"Version {VersionOf(old).ToString(3)} is in {Path.GetDirectoryName(old)}.\n\nPut version {VersionOf(Program.Exe).ToString(3)} in its place? Your choices stay as they are.",
        "Notification Reader", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>Puts this version in the place of the old one and starts it there.</summary>
    public static void Replace(string old, string[] args)
    {
        try
        {
            // Written beside the old one first: when the disk is full, the old one goes on.
            var draft = old + ".new";
            File.WriteAllBytes(draft, File.ReadAllBytes(Program.Exe));
            foreach (var p in Running().Where(p => PathOf(p) is { } file && Is(file, old))) Close(p);
            for (var tries = 1; ; tries++)
                try { File.Replace(draft, old, null); break; }
                catch (IOException) when (tries < 20) { Thread.Sleep(250); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            MessageBox.Show("The new version could not be put there. The old one goes on.\n\n" + e.Message, "Notification Reader");
        }
        try { Process.Start(old, string.Join(" ", args)); }
        catch (Win32Exception e) { MessageBox.Show($"Windows did not start it. Please open {old} yourself.\n\n{e.Message}", "Notification Reader"); }
    }

    static List<Process> Running()
    {
        using var me = Process.GetCurrentProcess();
        // A browser calls the second download "NotificationReader (1)".
        return Process.GetProcesses().Where(p => p.ProcessName.StartsWith("NotificationReader", StringComparison.OrdinalIgnoreCase) && p.Id != me.Id && p.SessionId == me.SessionId).ToList();
    }

    /// <summary>Ends it like its own Exit, so that its icon near the clock goes away too.</summary>
    static void Close(Process p)
    {
        const int quit = 0x12;
        for (var tries = 0; tries < 25; tries++)
        {
            // Again and again, because a message that comes while the app is still starting is lost.
            p.Refresh();
            foreach (ProcessThread t in p.Threads) PostThreadMessage(t.Id, quit, IntPtr.Zero, IntPtr.Zero);
            if (p.WaitForExit(400)) return;
        }
        p.Kill();
        p.WaitForExit(5000);
    }

    static string? PathOf(Process p)
    {
        try { return p.MainModule.FileName; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return null; }
    }

    static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    static Version VersionOf(string file) => Version.TryParse(FileVersionInfo.GetVersionInfo(file).FileVersion, out var v) ? v : new Version(0, 0, 0);

    [DllImport("user32.dll")] static extern bool PostThreadMessage(int thread, int message, IntPtr w, IntPtr l);
}
