using System.IO;
using System.Runtime.InteropServices;

namespace Typewriter;

// A continuously running, short-buffer PCM mixer avoids opening or seeking a
// media player on every key. Each strike has its own voice and complete tail.
sealed class TypewriterSound : IDisposable
{
    const int Rate = 48000, Frames = 480; // 10 ms per buffer
    readonly object gate = new();
    readonly List<Voice> voices = new();
    readonly float[][] keys;
    readonly float[] carriage, space, mechanism;
    readonly Thread? thread;
    volatile bool stopping;
    int lastKey = -1;

    sealed class Voice(float[] samples, double gain, double step)
    {
        public readonly float[] Samples = samples;
        public readonly double Gain = gain, Step = step;
        public double Position;
    }

    public TypewriterSound()
    {
        try
        {
            keys = Enumerable.Range(1, 20).Select(i => ReadWave($"hermes_key_{i:00}.wav", false)).ToArray();
            space = ReadWave("hermes_space.wav", false);
            mechanism = ReadWave("hermes_mechanism.wav", false);
            carriage = ReadWave("carriage.wav", false);
            thread = new Thread(Output) { IsBackground = true, Name = "Typewriter audio", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }
        catch (Exception) { keys = []; carriage = []; space = []; mechanism = []; }
    }

    public void PlayKey(double volume)
    {
        if (volume <= 0 || keys.Length == 0) return;
        int choice = Random.Shared.Next(keys.Length - 1);
        if (lastKey < 0) choice = Random.Shared.Next(keys.Length);
        else if (choice >= lastKey) choice++;
        lastKey = choice;
        double gain = volume * .85 * (.94 + .06 * Random.Shared.NextDouble());
        Add(keys[choice], gain, 1);
    }

    public void PlaySpace(double volume) { if (volume > 0) Add(space, volume * .8, 1); }
    public void PlayMechanism(double volume) { if (volume > 0) Add(mechanism, volume * .72, 1); }

    public void PlayReturn(double volume)
    {
        if (volume <= 0 || keys.Length == 0) return;
        Add(carriage, volume * .48, 1);
    }

    void Add(float[] samples, double gain, double step)
    {
        lock (gate) { if (!stopping && voices.Count < 64) voices.Add(new(samples, gain, step)); }
    }

    // Files are 48 kHz 16-bit PCM. Collapse stereo to mono and bring out the
    // recorded transient gently, without adding a synthetic click or cutting tails.
    static float[] ReadWave(string name, bool brighten)
    {
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", name)));
        if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException();
        reader.ReadUInt32();
        if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException();
        int channels = 0, rate = 0, bits = 0, format = 0;
        byte[]? data = null;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string id = new(reader.ReadChars(4)); int size = reader.ReadInt32();
            if (size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException();
            long next = reader.BaseStream.Position + size + (size & 1);
            if (id == "fmt ") { format = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadInt32(); reader.ReadInt32(); reader.ReadUInt16(); bits = reader.ReadUInt16(); }
            else if (id == "data") data = reader.ReadBytes(size);
            reader.BaseStream.Position = next;
        }
        if (format != 1 || rate != Rate || bits != 16 || channels < 1 || channels > 2 || data is null) throw new InvalidDataException();
        var result = new float[data.Length / (2 * channels)];
        float low = 0;
        for (int i = 0; i < result.Length; i++)
        {
            float sample = 0;
            for (int c = 0; c < channels; c++) sample += BitConverter.ToInt16(data, (i * channels + c) * 2) / (32768f * channels);
            low += .15f * (sample - low);
            result[i] = brighten ? sample + .38f * (sample - low) : sample;
        }
        return result;
    }

    void Output()
    {
        IntPtr device = IntPtr.Zero;
        var buffers = new List<Buffer>();
        using var signal = new AutoResetEvent(false);
        try
        {
            var format = new WaveFormat { FormatTag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16 };
            if (waveOutOpen(out device, -1, ref format, signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x00050000) != 0) return;
            for (int i = 0; i < 2; i++) { var buffer = new Buffer(device); buffers.Add(buffer); Fill(buffer); }
            while (!stopping)
            {
                signal.WaitOne(20);
                foreach (var buffer in buffers)
                    if ((Marshal.PtrToStructure<WaveHeader>(buffer.Header).Flags & 1) != 0) Fill(buffer);
            }
        }
        catch (Exception) { /* Audio failure must never interrupt editing. */ }
        finally
        {
            if (device != IntPtr.Zero) waveOutReset(device);
            foreach (var buffer in buffers) buffer.Dispose();
            if (device != IntPtr.Zero) waveOutClose(device);
        }
    }

    void Fill(Buffer buffer)
    {
        var pcm = new short[Frames];
        lock (gate)
        {
            for (int i = 0; i < pcm.Length; i++)
            {
                double mixed = 0;
                for (int v = voices.Count - 1; v >= 0; v--)
                {
                    var voice = voices[v]; int pos = (int)voice.Position;
                    if (pos >= voice.Samples.Length - 1) { voices.RemoveAt(v); continue; }
                    double fraction = voice.Position - pos;
                    mixed += (voice.Samples[pos] * (1 - fraction) + voice.Samples[pos + 1] * fraction) * voice.Gain;
                    voice.Position += voice.Step;
                }
                // Soft limiting handles overlapping attacks without hard digital clipping.
                pcm[i] = (short)(Math.Tanh(mixed) * short.MaxValue);
            }
        }
        Marshal.Copy(pcm, 0, buffer.Data, pcm.Length);
        waveOutWrite(buffer.Device, buffer.Header, Marshal.SizeOf<WaveHeader>());
    }

    public void Dispose() { stopping = true; thread?.Join(500); }

    [StructLayout(LayoutKind.Sequential)] struct WaveFormat { public ushort FormatTag, Channels; public int SamplesPerSec, AvgBytesPerSec; public ushort BlockAlign, BitsPerSample, ExtraSize; }
    [StructLayout(LayoutKind.Sequential)] struct WaveHeader { public IntPtr Data; public int BufferLength, BytesRecorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
    sealed class Buffer : IDisposable
    {
        public readonly IntPtr Device, Header, Data;
        public Buffer(IntPtr device)
        {
            Device = device; Data = Marshal.AllocHGlobal(Frames * 2); Header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
            Marshal.StructureToPtr(new WaveHeader { Data = Data, BufferLength = Frames * 2 }, Header, false);
            if (waveOutPrepareHeader(Device, Header, Marshal.SizeOf<WaveHeader>()) != 0) { Marshal.FreeHGlobal(Header); Marshal.FreeHGlobal(Data); throw new InvalidOperationException(); }
        }
        public void Dispose() { waveOutUnprepareHeader(Device, Header, Marshal.SizeOf<WaveHeader>()); Marshal.FreeHGlobal(Header); Marshal.FreeHGlobal(Data); }
    }
    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr handle, int device, ref WaveFormat format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr handle);
}
