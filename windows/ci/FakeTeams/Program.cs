using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Web;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Stands in for Microsoft Teams in the tests. Like Teams, it has one hidden window for its pop-ups, with a web page inside,
/// and leaves nothing in the notification centre. Usage: FakeTeams.exe FOLDER
/// The page.html in that folder is on the screen for as long as it exists.
/// </summary>
static class Program
{
    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style; public WindowProc Proc; public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background; public string? Menu; public string Name;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClass(ref WindowClass type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(uint extra, string type, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);

    static readonly WindowProc Proc = DefWindowProc;

    [STAThread]
    static void Main(string[] args)
    {
        var folder = Path.GetFullPath(args[0]);
        var type = new WindowClass { Name = "TeamsWebView", Proc = Proc };
        if (RegisterClass(ref type) == 0) throw new InvalidOperationException("RegisterClass " + Marshal.GetLastWin32Error());
        // The same kind of window as the real one: it stays on top, has no frame and is not in the taskbar.
        var window = CreateWindowEx(0x00200088, "TeamsWebView", "Microsoft Teams", 0x84020000, 40, 40, 372, 176, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx " + Marshal.GetLastWin32Error());
        Application.Idle += Start;
        Application.Run();

        async void Start(object sender, EventArgs e)
        {
            Application.Idle -= Start;
            try
            {
                var browser = await CoreWebView2Environment.CreateAsync(null, Path.Combine(folder, "browser"));
                var view = await browser.CreateCoreWebView2ControllerAsync(window);
                view.Bounds = new System.Drawing.Rectangle(0, 0, 372, 176);
                view.CoreWebView2.NavigateToString("<body></body>");
                File.WriteAllText(Path.Combine(folder, "ready.txt"), browser.BrowserVersionString);
                var page = Path.Combine(folder, "page.html");
                string? shown = null;
                var timer = new Timer { Interval = 50 };
                timer.Tick += async (_, _) =>
                {
                    string? now;
                    try { now = File.Exists(page) ? File.ReadAllText(page) : null; } catch (IOException) { return; }
                    if (now == shown) return;
                    shown = now;
                    if (now == null) { ShowWindow(window, 0); view.IsVisible = false; return; }
                    view.IsVisible = true;
                    ShowWindow(window, 4); // without taking the keyboard away from the user
                    await view.CoreWebView2.ExecuteScriptAsync("document.body.innerHTML = " + HttpUtility.JavaScriptStringEncode(now, addDoubleQuotes: true));
                };
                timer.Start();
            }
            catch (Exception problem) { File.WriteAllText(Path.Combine(folder, "ready.txt"), "FAILED " + problem); }
        }
    }
}
