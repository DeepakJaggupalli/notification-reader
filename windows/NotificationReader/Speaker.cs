using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading;
using Windows.Media.SpeechSynthesis;

namespace NotificationReader;

/// <summary>Speaks announcements one after another with the voices that are part of Windows.</summary>
public sealed class Speaker : IDisposable
{
    sealed record Options(int Speed, int Volume, string Voice, SpeechStyle Style);

    /// <summary>What still has to be said. Also the lock for everything the two threads share.</summary>
    readonly List<Announcement> queue = new();
    readonly ManualResetEventSlim stop = new(false);
    readonly Thread thread;
    readonly bool silent;
    Options options = new(100, 100, "", new SpeechStyle());
    /// <summary>What is being said right now.</summary>
    Announcement? current;
    /// <summary>What was said last, or is being said.</summary>
    public Announcement? Last { get; private set; }
    bool talking, closed;
    string? problem;

    /// <summary>Called from another thread with what is wrong when Windows cannot speak, and with null when it can again.</summary>
    public event Action<string?>? VoiceChanged;
    /// <summary>Called from another thread when the talking starts and when it ends.</summary>
    public event Action<bool>? TalkingChanged;

    /// <param name="silent">Does everything, and takes as long, but plays no sound. Used for testing.</param>
    public Speaker(bool silent)
    {
        this.silent = silent;
        thread = new Thread(Run) { IsBackground = true, Name = "Speaker" };
        thread.Start();
    }

    /// <summary>True while something is being said or waits for it.</summary>
    public bool Busy { get { lock (queue) return current != null || queue.Count > 0; } }

    public static IReadOnlyList<VoiceInformation> Voices() => SpeechSynthesizer.AllVoices;

    public void Say(Announcement a, Settings s)
    {
        lock (queue)
        {
            options = new Options(s.Speed, s.Volume, s.Voice, new SpeechStyle(s.Short, !s.NoEmoji, Logic.SayAs(s.SayAs)));
            var place = a.Important ? queue.FindIndex(b => !b.Important) : -1;
            queue.Insert(place < 0 ? queue.Count : place, a);
            Monitor.Pulse(queue);
        }
    }

    /// <summary>Stops the current sentence and forgets the waiting ones, or only those that match. Returns what was not said to the end.</summary>
    public List<Announcement> Stop(Predicate<Announcement>? which = null)
    {
        which ??= _ => true;
        lock (queue)
        {
            var left = queue.FindAll(which);
            queue.RemoveAll(which);
            if (current == null || !which(current)) return left;
            left.Insert(0, current);
            current = null;
            stop.Set();
            return left;
        }
    }

    /// <summary>Waits for the next one. Null when the app closes.</summary>
    Announcement? Next(out Options how)
    {
        lock (queue)
        {
            current = null;
            if (queue.Count == 0) Tell(false);
            while (queue.Count == 0 && !closed) Monitor.Wait(queue);
            how = options;
            if (closed) return null;
            Tell(true);
            stop.Reset();
            return Last = current = Logic.Next(queue, how.Style.Short);
        }
    }

    void Tell(bool now)
    {
        if (now == talking) return;
        talking = now;
        TalkingChanged?.Invoke(now);
    }

    void Run()
    {
        SpeechSynthesizer? synth = null;
        Announcement? before = null;
        var silence = Stopwatch.StartNew();
        while (Next(out var how) is { } a)
        {
            try
            {
                synth ??= NewVoice();
                Speak(synth, a, how, silence.ElapsedMilliseconds < 10_000 ? before : null);
                // After a stop, the next one starts with the full name again.
                before = stop.IsSet ? null : a;
                silence.Restart();
                Report(null);
            }
            catch (Exception e)
            {
                synth = null;
                Log.Write("ERROR " + e.Message);
                Report("Windows could not play the voice. Check that a speaker and a Windows voice are available.");
            }
        }
    }

    void Report(string? now)
    {
        if (now == problem) return;
        problem = now;
        VoiceChanged?.Invoke(now);
    }

    static SpeechSynthesizer NewVoice()
    {
        var synth = new SpeechSynthesizer();
        // Shorter pause after each message. Older versions of Windows 10 cannot change it.
        if (Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Media.SpeechSynthesis.SpeechSynthesizerOptions", "AppendedSilence"))
            synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
        return synth;
    }

    void Speak(SpeechSynthesizer synth, Announcement a, Options how, Announcement? before)
    {
        var voices = SpeechSynthesizer.AllVoices;
        VoiceInformation? For(string tag) =>
            voices.FirstOrDefault(v => v.Language.Equals(tag, StringComparison.OrdinalIgnoreCase)) ??
            voices.FirstOrDefault(v => v.Language.StartsWith(tag.Substring(0, 3), StringComparison.OrdinalIgnoreCase));

        var text = Logic.Sentence(a, tag => For(tag) != null, before, how.Style);
        var language = Logic.Language(text);
        synth.Voice = (language != null ? For(language) : null)
            ?? voices.FirstOrDefault(v => v.Id == how.Voice)
            // An Indian English voice says Indian names better than an American one.
            ?? voices.FirstOrDefault(v => v.Language.Equals(CultureInfo.CurrentCulture.Name, StringComparison.OrdinalIgnoreCase))
            ?? SpeechSynthesizer.DefaultVoice;
        synth.Options.SpeakingRate = how.Speed / 100.0;
        synth.Options.AudioVolume = how.Volume / 100.0;

        using var stream = synth.SynthesizeTextToStreamAsync(text).AsTask().GetAwaiter().GetResult();
        using var wave = new MemoryStream();
        using (var input = stream.AsStreamForRead()) input.CopyTo(wave);
        var length = Length(wave.GetBuffer(), (int)wave.Length);
        Log.Write($"SPEAK {text} | {synth.Voice.DisplayName} | {length.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s");
        wave.Position = 0;
        using var player = new SoundPlayer(wave);
        if (!silent && !stop.IsSet) player.Play();
        if (!stop.Wait(length + TimeSpan.FromMilliseconds(150))) return;
        player.Stop();
        Log.Write("STOPPED");
    }

    /// <summary>Playing time of a wave file, from its header.</summary>
    static TimeSpan Length(byte[] wave, int size) =>
        TimeSpan.FromSeconds(Math.Max(0, size - 44) / (double)Math.Max(1, BitConverter.ToInt32(wave, 28)));

    /// <summary>Waits for the end, because the speech engine of Windows crashes when two voices work at the same time.</summary>
    public void Dispose()
    {
        lock (queue) { closed = true; queue.Clear(); stop.Set(); Monitor.Pulse(queue); }
        thread.Join(5000);
    }
}

/// <summary>Writes what the app does to a file. Only used when the app is started with --log.</summary>
public static class Log
{
    static string? file;
    static readonly object gate = new();
    public static bool IsOn => file != null;
    public static void To(string path) => file = path;
    public static void Write(string line)
    {
        if (file == null) return;
        lock (gate) File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
