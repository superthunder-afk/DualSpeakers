using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// Separate worker so matching a pulse cannot block the live render loop.
sealed class Calibration
{
    const int Frames = 960;
    readonly Speaker[] devices;
    readonly string source;
    readonly int[] original;
    readonly float[] tone = new float[Frames * 2];
    readonly Thread worker;
    volatile bool canceled;
    public volatile string Status = "Preparing test…";
    public volatile bool Done;
    public bool Improved;

    sealed class Probe : InputMix
    {
        readonly float[] wave = new float[65536];
        readonly double[] stamps = new double[65536];
        int length;
        public Probe(string id) : base(id) {}
        public void Clear() { length = 0; }

        public override void Packet(float[] data, int n, double stamp)
        {
            for (int i = 0; i < n && length < wave.Length; i++)
            {
                wave[length] = (data[2*i] + data[2*i+1]) * .5f;
                stamps[length++] = stamp + i;
            }
        }

        // Search near the strongest sample, then match the complete sweep.
        // Reject unrelated audio instead of treating a random peak as a click.
        public double Find(float[] tone)
        {
            int peak = 0, match = -1;
            for (int i = 1; i < length; i++)
                if (Math.Abs(wave[i]) > Math.Abs(wave[peak])) peak = i;
            if (Math.Abs(wave[peak]) < .000002) return double.NaN;
            double best = .72;
            for (int start = Math.Max(0, peak - Frames); start <= peak && start + Frames <= length; start++)
            {
                double cross = 0, signal = 0, reference = 0;
                for (int j = 0; j < Frames; j += 3)
                {
                    double x = wave[start+j], y = tone[j*2];
                    cross += x*y;
                    signal += x*x;
                    reference += y*y;
                }
                double score = cross / Math.Sqrt(signal * reference + 1e-30);
                if (score > best)
                {
                    best = score;
                    match = start;
                }
            }
            return match < 0 ? double.NaN : stamps[match + Frames/2];
        }
    }

    public Calibration(Speaker[] selected, string main)
    {
        devices = selected;
        source = main;
        original = selected.Select(s => s.Delay).ToArray();
        for (int i = 0; i < Frames; i++)
        {
            double t = i / 48000.0;
            double envelope = Math.Sin(Math.PI*i/Frames);
            tone[2*i] = tone[2*i+1] = (float)(.003 * envelope * envelope *
                Math.Sin(2*Math.PI*(500*t + 85000*t*t)));
        }
        worker = new Thread(Run) { IsBackground = true };
    }

    public void Start() { worker.Start(); }
    void Rollback()
    {
        for (int i = 0; i < devices.Length; i++) devices[i].Delay = original[i];
    }
    public void Cancel()
    {
        canceled = true;
        lock (original) Rollback();
    }
    void Check()
    {
        if (canceled) throw new OperationCanceledException();
    }
    void Collect(Probe[] taps, int ms)
    {
        double until = Stream48.Now() + 48 * ms;
        do
        {
            Check();
            foreach (var p in taps) p.Update();
            Thread.Sleep(2);
        } while (Stream48.Now() < until);
    }

    double[] Measure(Probe[] taps, Render sender, string action)
    {
        var samples = devices.Select(s => new List<double>()).ToArray();
        int reference = Array.FindIndex(devices, s => s.Id == source);
        if (reference < 0) reference = 0;
        int wait = 360 + Math.Max(0, devices.Max(s => s.Delay) / 100);
        for (int trial = 0; trial < 3; trial++)
        {
            Status = action + " " + (trial+1) + " of 3…";
            Collect(taps, 90);
            foreach (var p in taps) p.Clear();
            IntPtr ptr;
            sender.Get(Frames, out ptr);
            Marshal.Copy(tone, 0, ptr, tone.Length);
            sender.Release(Frames, 0);
            Collect(taps, wait);
            var times = taps.Select(p => p.Find(tone)).ToArray();
            if (times.Any(double.IsNaN)) continue;
            for (int i = 0; i < times.Length; i++)
                samples[i].Add((times[i] - times[reference]) / 48);
        }
        foreach (var series in samples)
        {
            if (series.Count < 2)
                throw new Exception("Pause other audio, check speaker levels and try again.");
            if (series.Max() - series.Min() > .6)
                throw new Exception("Timing varied between tests. Try again.");
            series.Sort();
        }
        return samples.Select(s => s.Count == 3 ? s[1] : s.Average()).ToArray();
    }

    void Run()
    {
        Audio.resources = new List<object>();
        try
        {
            var taps = devices.Select(d => new Probe(d.Id)).ToArray();
            var output = new Stream48(source, false);
            var sender = output.Service<Render>();
            output.client.Start();
            Collect(taps, 1800);
            var offsets = Measure(taps, sender, "Measuring");
            double before = offsets.Max() - offsets.Min();
            if (before <= .08)
            {
                Status = String.Format("Already aligned within {0:F2} ms in Windows. Settings unchanged.", before);
                return;
            }
            bool cable = source == Audio.Cable;
            double target = cable ? offsets.Max() : 0;
            lock (original)
            {
                Check();
                for (int i = 0; i < devices.Length; i++)
                {
                    Speaker d = devices[i];
                    if (d.Id == source) continue;
                    int minimum = !cable && d.Period < 480 ? -800 : 0;
                    int change = (int)Math.Round((target - offsets[i]) * 100);
                    d.Delay = Math.Min(50000, Math.Max(minimum, Math.Max(original[i], minimum) + change));
                }
            }
            Status = "Settling…";
            Collect(taps, 850);
            var test = Measure(taps, sender, "Verifying");
            double after = test.Max() - test.Min();
            Check();
            if (after + .04 >= before)
                throw new Exception(String.Format("Measured {0:F2} ms gap. No reliable improvement. Try a different main output.", before));
            Status = String.Format("Windows timing gap improved from {0:F2} to {1:F2} ms.", before, after);
            Improved = true;
        }
        catch (Exception e)
        {
            Status = e.Message + " Previous timing restored.";
        }
        finally
        {
            lock (original)
            {
                // Cancel already restored the old values on the UI thread.
                if (!Improved && !canceled) Rollback();
            }
            Audio.ReleaseStreams();
            Done = true;
        }
    }
}
