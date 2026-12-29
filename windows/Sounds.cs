using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;

enum SoundEffect { click, roll, purr, fall, voice }

static class SoundEffects
{
    public static readonly SoundEffect[] All = (SoundEffect[])Enum.GetValues(typeof(SoundEffect));
    public static string Label(this SoundEffect kind) => Lang.L("sound." + kind);
    public static Act PreviewAct(this SoundEffect kind)
    {
        switch (kind)
        {
            case SoundEffect.click: return Act.leftPaw;
            case SoundEffect.roll: return Act.roll;
            case SoundEffect.purr: return Act.purr;
            case SoundEffect.fall: return Act.fall;
            default: return Act.meow;
        }
    }
    public static SoundEffect? Of(Act a)
    {
        switch (a)
        {
            case Act.leftPaw: case Act.rightPaw: case Act.bothPaws: return SoundEffect.click;
            case Act.roll: return SoundEffect.roll;
            case Act.purr: return SoundEffect.purr;
            case Act.fall: return SoundEffect.fall;
            case Act.meow: return SoundEffect.voice;
            default: return null;
        }
    }
}

/// Short sounds for what the cat does. The files are made by promo/sound.py and live inside the .exe.
static class Sounds
{
    // Store the id, so adding or reordering voices doesn't change anyone's choice.
    public static readonly (string id, string label)[] Voices = {
        ("auto", "Character"), ("voice-natural", "Natural meow"), ("voice-soft", "Soft meow"),
        ("voice-playful", "Playful meow"), ("voice-cat", "Original meow"), ("voice-fox", "Fox"),
        ("voice-bunny", "Bunny"), ("voice-bear", "Bear"), ("voice-dog", "Dog"), ("voice-hamster", "Hamster"),
        ("voice-bird", "Bird"), ("voice-picture", "Pop"), ("off", "Silent")
    };
    public static int VoiceIndex(string id) => Math.Max(0, Array.FindIndex(Voices, v => v.id == id));
    public static readonly string[] Names = new[] { "tap", "tap2", "roll", "purr", "purr-hamster", "fall" }.Concat(Enum.GetNames(typeof(Animal)).Where(a => a != "hedgehog" && a != "godzilla" && a != "vader" && a != "corgi").Select(a => "voice-" + a)).Concat(Voices.Select(v => v.id).Where(id => id.StartsWith("voice-"))).Distinct().ToArray();
    public static string Name(Act a, Animal n, string voice = "auto")
    {
        var kind = SoundEffects.Of(a);
        if (kind == null) return null;
        switch (kind.Value)
        {
            case SoundEffect.click: return a == Act.rightPaw ? "tap2" : "tap";
            case SoundEffect.purr when n == Animal.hamster: return "purr-hamster";
            case SoundEffect.roll: case SoundEffect.purr: case SoundEffect.fall: return a.ToString();
            case SoundEffect.voice:
                var id = Voices[VoiceIndex(voice)].id;
                if (id == "auto") return "voice-" + (n == Animal.godzilla ? Animal.bear : n == Animal.vader ? Animal.picture : n == Animal.hedgehog ? Animal.bunny : n == Animal.corgi ? Animal.dog : n);
                return id == "off" ? null : id;
            default: return null;
        }
    }
    [StructLayout(LayoutKind.Sequential, Pack = 2)] struct Format { public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)] struct Header { public IntPtr data; public uint length, recorded; public IntPtr user; public uint flags, loops; public IntPtr next, reserved; }
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int device, ref Format f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

    sealed class Wave { public Format f; public short[] samples; }
    static readonly Dictionary<string, Wave> cache = new Dictionary<string, Wave>();
    static readonly Dictionary<string, DateTime> began = new Dictionary<string, DateTime>();
    static int playing;

    static Wave Load(string n)
    {
        lock (cache)
        {
            if (cache.TryGetValue(n, out var hit)) return hit;
            using (var r = new BinaryReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(n + ".wav") ?? throw new FileNotFoundException(n)))
            {
                var w = new Wave(); r.ReadBytes(12);
                while (w.samples == null)
                {
                    string id = new string(r.ReadChars(4)); int size = r.ReadInt32();
                    if (id == "fmt ") { w.f = new Format { tag = r.ReadUInt16(), channels = r.ReadUInt16(), rate = r.ReadUInt32(), bytes = r.ReadUInt32(), align = r.ReadUInt16(), bits = r.ReadUInt16() }; r.ReadBytes(size - 16); }
                    else if (id == "data") { var b = r.ReadBytes(size); w.samples = new short[b.Length / 2]; Buffer.BlockCopy(b, 0, w.samples, 0, w.samples.Length * 2); }
                    else r.ReadBytes(size);
                }
                return cache[n] = w;
            }
        }
    }
    public static void Play(Act a, Animal animal, double volume, string voice = "auto")
    {
        var n = Name(a, animal, voice); if (n == null) return;
        lock (began)    // holding a volume key must not stutter
        {
            if (!n.StartsWith("tap") && began.TryGetValue(n, out var t) && (DateTime.UtcNow - t).TotalSeconds < 0.45) return;
            if (playing >= 6) return;
            began[n] = DateTime.UtcNow; playing++;
        }
        ThreadPool.QueueUserWorkItem(_ => { try { Out(n, volume); } finally { lock (began) playing--; } });      // waking the speakers must never stall the cat
    }
    static bool Out(string n, double volume)
    {
        var w = Load(n); var f = w.f; var s = Array.ConvertAll(w.samples, x => (short)(x * volume));
        if (waveOutOpen(out var h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return false;      // no speakers
        var pin = GCHandle.Alloc(s, GCHandleType.Pinned); int size = Marshal.SizeOf(typeof(Header)); var hdr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(new Header { data = pin.AddrOfPinnedObject(), length = (uint)s.Length * 2 }, hdr, false);
            if (waveOutPrepareHeader(h, hdr, size) != 0 || waveOutWrite(h, hdr, size) != 0) return false;
            var end = DateTime.UtcNow.AddSeconds((double)s.Length / f.channels / f.rate + 2);
            while ((((Header)Marshal.PtrToStructure(hdr, typeof(Header))).flags & 1) == 0 && DateTime.UtcNow < end) Thread.Sleep(15);
            return true;
        }
        finally { waveOutReset(h); waveOutUnprepareHeader(h, hdr, size); waveOutClose(h); pin.Free(); Marshal.FreeHGlobal(hdr); }
    }
    // ---- own recordings: anything Windows can play, on a thread of its own because the player needs one with messages.
    static Dispatcher stage; static MediaPlayer player; static readonly object door = new object();
    static Dispatcher Stage()
    {
        lock (door)
        {
            if (stage != null) return stage; var ready = new ManualResetEvent(false);
            var t = new Thread(() => { stage = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); }) { IsBackground = true, Name = "recordings" }; t.SetApartmentState(ApartmentState.STA); t.Start(); ready.WaitOne(); return stage;
        }
    }
    public static void PlayFile(string file, double volume)
    {
        lock (began) { if (began.TryGetValue("own", out var t) && (DateTime.UtcNow - t).TotalSeconds < 0.45) return; began["own"] = DateTime.UtcNow; }
        Stage().BeginInvoke(new Action(() => { player?.Close(); var p = player = new MediaPlayer { Volume = volume }; p.MediaEnded += (o, e) => p.Close(); p.Open(new Uri(file)); p.Play(); }));       // closed at the end, so the file isn't held
    }
    static bool ValidWav(string file)
    {
        try
        {
            using (var r = new BinaryReader(File.OpenRead(file)))
            {
                if (r.BaseStream.Length < 44 || new string(r.ReadChars(4)) != "RIFF") return false;
                r.ReadInt32();
                if (new string(r.ReadChars(4)) != "WAVE") return false;
                bool fmt = false, data = false;
                while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
                {
                    string id = new string(r.ReadChars(4)); int size = r.ReadInt32();
                    if (size < 0 || r.BaseStream.Position + size > r.BaseStream.Length) return false;
                    if (id == "fmt ") { if (size < 16) return false; r.ReadUInt16(); ushort ch = r.ReadUInt16(); uint rate = r.ReadUInt32(); r.ReadBytes(6); ushort bits = r.ReadUInt16(); if (ch == 0 || rate == 0 || bits == 0) return false; r.BaseStream.Seek(size - 16, SeekOrigin.Current); fmt = true; }
                    else if (id == "data") { data = size > 0; r.BaseStream.Seek(Math.Min(r.BaseStream.Length - r.BaseStream.Position, size + (size & 1)), SeekOrigin.Current); }
                    else r.BaseStream.Seek(Math.Min(r.BaseStream.Length - r.BaseStream.Position, size + (size & 1)), SeekOrigin.Current);
                }
                return fmt && data;
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }
    /// Whether Windows can play it, and it has sound.
    public static bool Playable(string file)
    {
        if (string.Equals(Path.GetExtension(file), ".wav", StringComparison.OrdinalIgnoreCase) && ValidWav(file)) return true;
        var done = new ManualResetEvent(false); bool good = false; MediaPlayer p = null; var s = Stage();
        s.BeginInvoke(new Action(() => { p = new MediaPlayer { IsMuted = true }; p.MediaOpened += (o, e) => { good = p.HasAudio; done.Set(); }; p.MediaFailed += (o, e) => done.Set(); p.Open(new Uri(file)); }));
        done.WaitOne(8000); s.Invoke(new Action(() => p?.Close())); return good;
    }

    /// For the tests: the sounds that are missing or empty.
    public static string[] Broken() => Names.Where(n => { try { var w = Load(n); return w.samples.Length < 1000 || w.f.bits != 16; } catch (IOException) { return true; } }).ToArray();
}
