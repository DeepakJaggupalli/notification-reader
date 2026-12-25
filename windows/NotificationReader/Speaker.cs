using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    readonly struct Job(Announcement what, int speed, string voice, int round)
    {
        public readonly Announcement What = what;
        public readonly int Speed = speed, Round = round;
        public readonly string Voice = voice;
    }

    readonly BlockingCollection<Job> jobs = new();
    readonly ManualResetEventSlim stop = new(false);
    readonly bool silent;
    int round;

    /// <summary>Called from another thread when Windows cannot speak.</summary>
    public event Action<string>? Failed;

    /// <param name="silent">Does everything except playing the sound. Used for testing.</param>
    public Speaker(bool silent)
    {
        this.silent = silent;
        new Thread(Run) { IsBackground = true, Name = "Speaker" }.Start();
    }

    public static IReadOnlyList<VoiceInformation> Voices() => SpeechSynthesizer.AllVoices;

    public void Say(Announcement a, Settings s) => jobs.Add(new Job(a, s.Speed, s.Voice, Volatile.Read(ref round)));

    /// <summary>Stops the current sentence and forgets the waiting ones.</summary>
    public void Stop()
    {
        Interlocked.Increment(ref round);
        while (jobs.TryTake(out _)) { }
        stop.Set();
    }

    void Run()
    {
        SpeechSynthesizer? synth = null;
        while (!jobs.IsCompleted)
        {
            // A voice needs much memory, so it is only kept while there is something to say.
            if (!jobs.TryTake(out var job, synth == null ? Timeout.Infinite : 30_000))
            {
                synth?.Dispose();
                synth = null;
                continue;
            }
            try
            {
                stop.Reset();
                if (job.Round != Volatile.Read(ref round)) continue;
                synth ??= NewVoice();
                Speak(synth, job);
            }
            catch (Exception e)
            {
                synth = null;
                Log.Write("ERROR " + e.Message);
                Failed?.Invoke("Windows could not play the voice. Check that a speaker and a Windows voice are available.");
            }
        }
    }

    static SpeechSynthesizer NewVoice()
    {
        var synth = new SpeechSynthesizer();
        // Shorter pause after each message. Older versions of Windows 10 cannot change it.
        if (Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Media.SpeechSynthesis.SpeechSynthesizerOptions", "AppendedSilence"))
            synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
        return synth;
    }

    void Speak(SpeechSynthesizer synth, Job job)
    {
        var voices = SpeechSynthesizer.AllVoices;
        VoiceInformation? For(string tag) =>
            voices.FirstOrDefault(v => v.Language.Equals(tag, StringComparison.OrdinalIgnoreCase)) ??
            voices.FirstOrDefault(v => v.Language.StartsWith(tag.Substring(0, 3), StringComparison.OrdinalIgnoreCase));

        var text = Logic.Sentence(job.What, tag => For(tag) != null);
        var language = Logic.Language(text);
        synth.Voice = (language != null ? For(language) : null)
            ?? voices.FirstOrDefault(v => v.Id == job.Voice)
            // An Indian English voice says Indian names better than an American one.
            ?? voices.FirstOrDefault(v => v.Language.Equals(CultureInfo.CurrentCulture.Name, StringComparison.OrdinalIgnoreCase))
            ?? SpeechSynthesizer.DefaultVoice;
        synth.Options.SpeakingRate = Math.Max(0.5, Math.Min(2.0, job.Speed / 100.0));

        using var stream = synth.SynthesizeTextToStreamAsync(text).AsTask().GetAwaiter().GetResult();
        using var wave = new MemoryStream();
        using (var input = stream.AsStreamForRead()) input.CopyTo(wave);
        var length = Length(wave.GetBuffer(), (int)wave.Length);
        Log.Write($"SPEAK {text} | {synth.Voice.DisplayName} | {length.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s");
        if (silent || stop.IsSet) return;
        wave.Position = 0;
        using var player = new SoundPlayer(wave);
        player.Play();
        if (stop.Wait(length + TimeSpan.FromMilliseconds(150))) player.Stop();
    }

    /// <summary>Playing time of a wave file, from its header.</summary>
    static TimeSpan Length(byte[] wave, int size) =>
        TimeSpan.FromSeconds(Math.Max(0, size - 44) / (double)Math.Max(1, BitConverter.ToInt32(wave, 28)));

    public void Dispose() { Stop(); jobs.CompleteAdding(); }
}

/// <summary>Writes what the app does to a file. Only used when the app is started with --log.</summary>
public static class Log
{
    static string? file;
    static readonly object gate = new();
    public static void To(string path) => file = path;
    public static void Write(string line)
    {
        if (file == null) return;
        lock (gate) File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
    }
}
