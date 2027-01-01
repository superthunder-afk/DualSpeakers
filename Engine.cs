using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;
using System.Linq;

// All positions below use 48 kHz stereo frames. No audio is written to disk.
class Stream48 : Audio
{
    public Stream48(string id, bool loop, bool fast = false) : base(id)
    {
        Open(loop, fast);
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
    readonly float[] samples, stereo;
    double phase;
    float previousLeft, previousRight;
    public InputMix(string id) : base(id, true)
    {
        if (bits != 32 || tag != 3 || ch < 1 || rate < 8000)
            throw new Exception("Choose a main output that supports Windows shared-mode audio.");
        samples = new float[size * ch];
        stereo = new float[2 * ((int)Math.Ceiling(size * 48000.0 / rate) + 4)];
        cap = Service<Capture>();
        client.Start();
    }

    // Loopback uses the native mix format. Carry fractional samples between
    // packets so clocks such as 44.1 kHz do not lose a frame at each boundary.
    void ConvertPacket(int n, double stamp)
    {
        if (ch == 2 && rate == 48000)
        {
            Packet(samples, n, stamp);
            return;
        }
        double stride = rate / 48000.0;
        double first = stamp + phase / stride;
        int count = 0;
        while (phase < n - 1)
        {
            int i = (int)Math.Floor(phase);
            float fraction = (float)(phase - i);
            float left = i < 0 ? previousLeft : samples[i * ch];
            float right = i < 0 ? previousRight : samples[i * ch + (ch > 1 ? 1 : 0)];
            int j = (i + 1) * ch;
            float nextLeft = samples[j], nextRight = samples[j + (ch > 1 ? 1 : 0)];
            if (ch >= 3)
            {
                if (i >= 0)
                {
                    left = left * .7f + samples[i * ch + 2] * .3f;
                    right = right * .7f + samples[i * ch + 2] * .3f;
                }
                nextLeft = nextLeft * .7f + samples[j + 2] * .3f;
                nextRight = nextRight * .7f + samples[j + 2] * .3f;
            }
            stereo[2 * count] = left + fraction * (nextLeft - left);
            stereo[2 * count + 1] = right + fraction * (nextRight - right);
            count++;
            phase += stride;
        }
        phase -= n;
        int last = (n - 1) * ch;
        previousLeft = samples[last];
        previousRight = samples[last + (ch > 1 ? 1 : 0)];
        if (ch >= 3)
        {
            previousLeft = previousLeft * .7f + samples[last + 2] * .3f;
            previousRight = previousRight * .7f + samples[last + 2] * .3f;
        }
        if (count > 0) Packet(stereo, count, first);
    }

    public virtual void Packet(float[] data, int n, double stamp)
    {
        for (int k = 0; k < 2 * n; k++)
            if (data[k] != 0)
            {
                lastSound = head + n;
                break;
            }

        // Estimate the source clock relative to the shared performance counter.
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
                Array.Clear(samples, 0, n * ch);
            else
                Marshal.Copy(p, samples, 0, n * ch);
            cap.Release(n);
            double stamp = q * .0048;
            if ((flags & 4) != 0 || Math.Abs(stamp - Now()) > 24000)
                stamp = Now() - n * 48000.0 / rate;
            ConvertPacket(n, stamp);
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
    readonly bool direct;
    readonly int queue;
    float[] buffer = new float[32768];
    public double error, offset;
    public int resets, stalls;
    public double mirrorDelay = 12;
    double lastPacket;
    int shortfalls;
    double windowStart, highest, runnerUp;
    int observations;

    // Re-estimate the budget every second. Ignore a single outlier and let
    // previous scheduler stalls age out instead of retaining a lifetime maximum.
    internal void ObserveDelay(double stamp, double needed)
    {
        if (needed >= 120 || needed < -120) return;
        double floor = period < 480 ? 0 : 12;
        if (observations == 0)
        {
            highest = runnerUp = floor;
            windowStart = stamp;
        }
        observations++;
        if (needed >= highest) { runnerUp = highest; highest = needed; }
        else if (needed > runnerUp) runnerUp = needed;
        if (needed > mirrorDelay)
        {
            if (++shortfalls >= (period < 480 ? 3 : 2))
            {
                mirrorDelay = Math.Ceiling(Math.Min(runnerUp, needed));
                locked = false;
                shortfalls = 0;
            }
        }
        else if (shortfalls > 0) shortfalls--;
        if (stamp - windowStart >= 48000 && observations >= 24)
        {
            double next = Math.Ceiling(runnerUp);
            if (next < mirrorDelay && (next == floor || mirrorDelay - next >= 2))
                mirrorDelay = next;
            observations = 0;
        }
    }
    public OutputMix(string id, bool mirror) : base(id, false, mirror)
    {
        direct = mirror;
        queue = direct ? Math.Min(2 * period, size) : 1920;
        if (period < 480) mirrorDelay = 0;
        render = Service<Render>();
        timing = new Stream48(id, true);
        packets = timing.Service<Capture>();
        timing.client.Start();
    }

    public void Start()
    {
        IntPtr p;
        render.Get(queue, out p);
        render.Release(queue, 2);
        written = queue;
        client.Start();
        origin = Now();
    }

    public void Update(InputMix src, double extraMs, float gain)
    {
        if (!direct || period >= 480) extraMs = Math.Max(0, extraMs);
        int pad;
        client.Pad(out pad);
        int n = queue - pad;
        if (n < (direct ? period : 240))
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
        if (pad == 0 && (!direct || Math.Abs(end - written - origin) > period * .75))
        {
            stalls++;
            locked = false;
        }

        if (end != 0)
        {
            double measured = end + pad - written;
            if (!locked || Math.Abs(measured - origin) > period * 1.5)
                origin = measured;
            else if (Math.Abs(measured - origin) < 240)
                origin += (measured - origin) * .08;
            else
                origin += (measured - origin) * .005;
        }

        offset = origin + written - Now();
        // Different drivers timestamp their engine packets at different depths.
        // Budget one complete period beyond the most recent source packet.
        if (direct && src.head > 2400 && end > lastPacket)
        {
            double requiredMs = (end - src.epoch - src.head) / 48 + period / 48.0 + (period < 480 ? 0.25 : 2);
            requiredMs -= Math.Min(0, extraMs);
            ObserveDelay(end, requiredMs);
            lastPacket = end;
        }
        double target = origin + written - src.epoch - ((direct ? mirrorDelay : 75) + extraMs) * 48;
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
        if (direct && active)
        {
            // Postpone submitting frames that have not arrived on loopback yet.
            int available = (int)Math.Floor((src.head - 2 - read) / step);
            if (available < period) return;
            n = Math.Min(available / period * period, n);
        }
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

// Keep the render worker responsive even when the control window is hidden.
sealed class AudioPacer : IDisposable
{
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);
    [DllImport("avrt.dll")]
    static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWaitableTimerEx(IntPtr attr, string name, uint flags, uint access);
    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(IntPtr handle, ref long due, int periodMs, IntPtr cb, IntPtr data, bool resume);
    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(IntPtr h, uint timeout);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr h);
    IntPtr timer, mm;
    public AudioPacer()
    {
        uint index = 0;
        mm = AvSetMmThreadCharacteristics("Pro Audio", ref index);
        timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x100002);
    }
    public void Wait()
    {
        long due = -7500;
        if (timer == IntPtr.Zero || !SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            Thread.Sleep(1);
        else
            WaitForSingleObject(timer, 5);
    }
    public void Dispose()
    {
        if (timer != IntPtr.Zero) CloseHandle(timer);
        if (mm != IntPtr.Zero) AvRevertMmThreadCharacteristics(mm);
    }
}

class Bridge
{
    [DllImport("winmm.dll")]
    public static extern uint timeBeginPeriod(uint value);
    [DllImport("winmm.dll")]
    public static extern uint timeEndPeriod(uint value);
    public InputMix src;
    public readonly OutputMix[] outputs;
    readonly Speaker[] selected;
    Stream48 keep;
    Render silent;
    Volume vol;
    double tick;
    float gain = 1;
    public readonly bool Direct;
    public readonly bool Fast;
    public Bridge(Speaker[] chosen, string sourceId)
    {
        if (chosen.Select(s => s.Id).Distinct().Count() < 2 || sourceId == null)
            throw new Exception("Select at least two speakers.");
        Direct = sourceId != Audio.Cable;
        if (Direct && !chosen.Any(s => s.Id == sourceId))
            throw new Exception("Select a main speaker.");
        // Windows plays the original stream on the main endpoint. Writing the
        // captured audio back to it would create a feedback loop.
        selected = chosen.Where(s => s.Id != sourceId).ToArray();
        src = new InputMix(sourceId);
        keep = new Stream48(sourceId, false);
        silent = keep.Service<Render>();
        Fill();
        keep.client.Start();
        vol = Audio.Activate<Volume>(src.device);
        outputs = new OutputMix[selected.Length];
        for (int i = 0; i < selected.Length; i++)
        {
            try
            {
                outputs[i] = new OutputMix(selected[i].Id, Direct);
            }
            catch (Exception ex)
            {
                throw new Exception("Cannot open " + selected[i].Label + ". " + ex.Message);
            }
        }

        Fast = outputs.Any(o => o.period < 480);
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
