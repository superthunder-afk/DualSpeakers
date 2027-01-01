using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;

// All positions below use 48 kHz stereo frames. No audio is written to disk.
class Stream48 : Audio
{
    public Stream48(string id, bool loop) : base(id)
    {
        if (id == Audio.Cable && (rate != 48000 || ch != 2 || bits != 32 || tag != 3))
        {
            Marshal.FreeCoTaskMem(fmt);
            throw new Exception("Set CABLE Input to 48 kHz stereo in Windows sound settings.");
        }

        Open(loop);
    }

    public static double Now()
    {
        return (double)Stopwatch.GetTimestamp() * 48000 / Stopwatch.Frequency;
    }
}

class InputMix : Stream48
{
    public const int mask = 131071;
    public float[] ring = new float[(mask + 1) * 2];
    public long head;
    public double epoch;
    public int gaps;
    public long lastSound;
    Capture cap;
    float[] samples = new float[65536];
    public InputMix(string id) : base(id, true)
    {
        cap = Service<Capture>();
        client.Start();
    }

    public virtual void Packet(float[] data, int n, double stamp)
    {
        for (int k = 0; k < 2 * n; k++)
            if (data[k] != 0)
            {
                lastSound = head + n;
                break;
            }

        // Estimate the cable clock relative to the shared performance counter.
        double measurement = stamp - head;
        if (head == 0 || Math.Abs(measurement - epoch) > 960)
        {
            epoch = measurement;
            if (head > 0)
                gaps++;
        }
        else
            epoch += 0.015 * (measurement - epoch);
        int start = (int)(head & mask), first = Math.Min(mask + 1 - start, n);
        Array.Copy(data, 0, ring, start * 2, first * 2);
        if (n > first)
            Array.Copy(data, first * 2, ring, 0, (n - first) * 2);
        head += n;
    }

    public void Update()
    {
        int n;
        cap.Next(out n);
        while (n > 0)
        {
            IntPtr p;
            int flags;
            ulong pos, q;
            cap.Get(out p, out n, out flags, out pos, out q);
            if (n == 0)
                break;
            if ((flags & 2) != 0 || p == IntPtr.Zero)
                Array.Clear(samples, 0, n * 2);
            else
                Marshal.Copy(p, samples, 0, n * 2);
            cap.Release(n);
            double stamp = q * .0048;
            if ((flags & 4) != 0 || Math.Abs(stamp - Now()) > 24000)
                stamp = Now() - n;
            Packet(samples, n, stamp);
            cap.Next(out n);
        }
    }
}

class OutputMix : Stream48
{
    Render render;
    Stream48 timing;
    Capture packets;
    double end;
    long written;
    double origin, read;
    bool locked;
    float[] buffer = new float[32768];
    public double error, offset;
    public int resets, stalls;
    public OutputMix(string id) : base(id, false)
    {
        render = Service<Render>();
        timing = new Stream48(id, true);
        packets = timing.Service<Capture>();
        timing.client.Start();
    }

    public void Start()
    {
        IntPtr p;
        render.Get(1920, out p);
        render.Release(1920, 2);
        written = 1920;
        client.Start();
        origin = Now();
    }

    public void Update(InputMix src, double extraMs, float gain)
    {
        int pad;
        client.Pad(out pad);
        int n = 1920 - pad;
        if (n < 240)
            return;
        // Use the timestamps of mixed output packets. Never copy the output data.
        int frames;
        packets.Next(out frames);
        while (frames > 0)
        {
            IntPtr discarded;
            int flags;
            ulong position, stamp;
            packets.Get(out discarded, out frames, out flags, out position, out stamp);
            if (frames == 0)
                break;
            packets.Release(frames);
            if ((flags & 4) == 0 && stamp > 0)
                end = stamp * .0048 + frames * 48000.0 / timing.rate;
            packets.Next(out frames);
        }

        int check;
        client.Pad(out check);
        if (check != pad)
            return;
        if (pad == 0)
        {
            stalls++;
            locked = false;
        }

        if (end != 0)
        {
            double measured = end + pad - written;
            if (!locked || Math.Abs(measured - origin) > 720)
                origin = measured;
            else if (Math.Abs(measured - origin) < 240)
                origin += (measured - origin) * .08;
            else
                origin += (measured - origin) * .005;
        }

        offset = origin + written - Now();
        double target = origin + written - src.epoch - (75 + extraMs) * 48;
        bool active = src.head > 4800 && end != 0;
        if (!active)
            locked = false;
        if (src.head - src.lastSound > 7200 && Math.Abs(target - read) > 2)
            read = target;
        if (!locked || Math.Abs(target - read) > 480)
        {
            if (locked)
                resets++;
            read = target;
            locked = active;
        }

        error = target - read;
        // Small smooth changes in read speed compensate for independent oscillator drift.
        double step = 1 + Math.Max(-.002, Math.Min(.002, error / 9600));
        for (int k = 0; k < n; k++, read += step)
        {
            long i = (long)read;
            int a = (int)(i & InputMix.mask) * 2, b = (int)((i + 1) & InputMix.mask) * 2;
            float x = (float)(read - i);
            if (active && i >= 0 && i + 1 < src.head && i > src.head - InputMix.mask)
            {
                buffer[2 * k] = (src.ring[a] + (src.ring[b] - src.ring[a]) * x) * gain;
                buffer[2 * k + 1] = (src.ring[a + 1] + (src.ring[b + 1] - src.ring[a + 1]) * x) * gain;
            }
            else
                buffer[2 * k] = buffer[2 * k + 1] = 0;
        }

        IntPtr p;
        render.Get(n, out p);
        Marshal.Copy(buffer, 0, p, n * 2);
        render.Release(n, 0);
        written += n;
    }
}

class Bridge
{
    [DllImport("winmm.dll")]
    public static extern uint timeBeginPeriod(uint value);
    [DllImport("winmm.dll")]
    public static extern uint timeEndPeriod(uint value);
    public InputMix src;
    readonly OutputMix[] outputs;
    readonly Speaker[] selected;
    Stream48 keep;
    Render silent;
    Volume vol;
    double tick;
    float gain = 1;
    public Bridge(Speaker[] chosen)
    {
        if (chosen.Length < 2)
            throw new Exception("Select at least two speakers.");
        selected = chosen;
        src = new InputMix(Audio.Cable);
        keep = new Stream48(Audio.Cable, false);
        silent = keep.Service<Render>();
        Fill();
        keep.client.Start();
        vol = Audio.Activate<Volume>(src.device);
        outputs = new OutputMix[chosen.Length];
        for (int i = 0; i < chosen.Length; i++)
        {
            try
            {
                outputs[i] = new OutputMix(chosen[i].Id);
            }
            catch (Exception ex)
            {
                throw new Exception("Cannot open " + chosen[i].Label + ". " + ex.Message);
            }
        }

        Fill();
        src.Update();
        foreach (var o in outputs)
            o.Start();
    }

    void Fill()
    {
        int pad;
        keep.client.Pad(out pad);
        int n = 2880 - pad;
        if (n < 480)
            return;
        IntPtr p;
        silent.Get(n, out p);
        silent.Release(n, 2);
    }

    public void Pump()
    {
        Fill();
        src.Update();
        if (Stream48.Now() - tick > 960)
        {
            tick = Stream48.Now();
            int m;
            float db;
            vol.Muted(out m);
            vol.Db(out db);
            gain = m != 0 ? 0 : (float)Math.Min(1, Math.Pow(10, db / 20));
        }

        for (int i = 0; i < outputs.Length; i++)
            outputs[i].Update(src, selected[i].Delay / 100.0, gain);
    }
}
