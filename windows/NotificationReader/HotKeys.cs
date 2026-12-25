using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace NotificationReader;

/// <summary>
/// Keys that work in every program: Ctrl+Alt+S stops the voice, Ctrl+Alt+L says the last one again, and Ctrl+Alt+R reads the notifications now.
/// Other programs may use the same keys, so S is only taken while it is talking, and the others only when the user asks for it.
/// </summary>
sealed class HotKeys : IDisposable
{
    const int KeyPressed = 0x0312, CtrlAlt = 0x4003; // 0x4000: once, also when the key is held down
    readonly HashSet<char> taken = new();
    readonly Dispatcher window = Dispatcher.CurrentDispatcher;
    readonly Settings settings;
    readonly Speaker speaker;
    readonly Reader reader;

    public HotKeys(Settings settings, Speaker speaker, Reader reader)
    {
        (this.settings, this.speaker, this.reader) = (settings, speaker, reader);
        ComponentDispatcher.ThreadPreprocessMessage += Pressed;
        settings.Saved += Update;
        speaker.TalkingChanged += Talking;
        Update();
    }

    void Update() { Take('R', settings.ReadKey); Take('L', settings.LastKey); }
    void Talking(bool now) => window.BeginInvoke(new Action(() => Take('S', now)));

    void Take(char key, bool on)
    {
        if (on == taken.Contains(key)) return;
        if (!on) { UnregisterHotKey(IntPtr.Zero, key); taken.Remove(key); }
        else if (RegisterHotKey(IntPtr.Zero, key, CtrlAlt, key)) taken.Add(key);
        else Log.Write($"KEY {key} is used by another program");
    }

    void Pressed(ref MSG message, ref bool handled)
    {
        if (message.message != KeyPressed) return;
        handled = true;
        var key = (char)(int)message.wParam;
        Log.Write("KEY " + key);
        if (key == 'S') reader.Stop();
        if (key == 'L') reader.ReadLast();
        if (key == 'R') _ = reader.ReadDrawer();
    }

    public void Dispose()
    {
        speaker.TalkingChanged -= Talking;
        settings.Saved -= Update;
        ComponentDispatcher.ThreadPreprocessMessage -= Pressed;
        foreach (var key in "RLS") Take(key, false);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
}
