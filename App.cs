using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

[assembly: AssemblyTitle("Dual Speakers")]
[assembly: AssemblyProduct("Dual Speakers")]
[assembly: AssemblyVersion("3.5.0.0")]
[assembly: AssemblyCopyright("Copyright 2027 superthunder-afk. Personal use only. Sales require written permission.")]
partial class PanelApp
{
    const string key = @"Local\DualSpeakers_Public_";
    static readonly string[] commands =
    {
        "show",
        "on",
        "off",
        "exit"
    };
    static EventWaitHandle[] signals = new EventWaitHandle[4];
    static Application app;
    static Window window;
    static Forms.NotifyIcon icon;
    static Forms.ToolStripItem toggle;
    static List<Speaker> speakers = new List<Speaker>();
    static string[] prior = new string[3];
    static string sourceId;
    static bool fillingSources;
    static Calibration calibration;
    static bool pendingTest;
    static string result;
    static bool routed, closing;
    static Thread thread;
    static volatile bool cancel, ready;
    static volatile string failure;
    static DateTime launched, check;
    static DispatcherTimer timer;
    static bool background;
    static DateTime retryAt, deadline;
    const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string entry = "DualSpeakers";
    static string LoginCommand { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" /startup"; } }

    static void ConfigureLogin()
    {
        var box = Get<CheckBox>("Login");
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey))
                box.IsChecked = key != null && key.GetValue(entry) != null;
        }
        catch { box.IsEnabled = false; return; }
        box.Click += delegate
        {
            bool enable = box.IsChecked == true;
            try
            {
                if (enable)
                {
                    if (speakers.Count(s => s.Pick) < 2) throw new Exception("Select two or more speakers first.");
                    if (LoginCommand.Length > 260) throw new Exception("Move the EXE to a shorter path first.");
                    Speaker.Preferred = sourceId;
                    Speaker.Save(speakers);
                }
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey))
                {
                    if (enable) key.SetValue(entry, LoginCommand);
                    else key.DeleteValue(entry, false);
                }
                Warn("");
            }
            catch (Exception ex) { box.IsChecked = !enable; Warn(ex.Message); }
        };
    }

    static void ResumeSaved()
    {
        if (Busy || DateTime.UtcNow < retryAt) return;
        retryAt = DateTime.UtcNow.AddSeconds(4);
        Scan();
        if (Speaker.SavedSetReady(speakers)) Start();
        else if (DateTime.UtcNow > deadline)
        {
            background = false;
            icon.ShowBalloonTip(4000, "Dual Speakers", "Saved outputs unavailable. Connect them and click Refresh.", Forms.ToolTipIcon.Info);
        }
    }
    static bool Busy
    {
        get
        {
            return thread != null;
        }
    }

    static T Get<T>(string name)
        where T : class
    {
        return window.FindName(name) as T;
    }

    static Button Btn(string name)
    {
        return Get<Button>(name);
    }

    static TextBlock Text(string name)
    {
        return Get<TextBlock>(name);
    }

    static Brush Ink(string hex)
    {
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex));
    }

    static void Warn(string text)
    {
        Text("Warning").Text = text;
        Text("Warning").Visibility = String.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    static void Open()
    {
        background = false;
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
        window.Focus();
    }

    static void Save()
    {
        try
        {
            Speaker.Save(speakers);
        }
        catch (Exception e)
        {
            Warn("Could not save device choices. " + e.Message);
        }
    }

    static void Scan()
    {
        if (Busy)
            return;
        try
        {
            speakers = Speaker.List();
            Warn("");
        }
        catch (Exception e)
        {
            speakers.Clear();
            Warn("Cannot read Windows outputs. " + e.Message);
        }

        BuildRows();
        Update();
    }

    static void BuildRows()
    {
        var rows = Get<StackPanel>("Rows");
        rows.Children.Clear();
        foreach (var item in speakers)
        {
            Speaker s = item;
            if (rows.Children.Count > 0)
                rows.Children.Add(new Border { Height = 1, Background = Ink("E6ECEF") });
            var label = new StackPanel
            {
                Margin = new Thickness(8, 0, 0, 0)
            };
            label.Children.Add(new TextBlock { Text = s.Label, FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
            label.Children.Add(new TextBlock { Text = s.Detail, Foreground = Ink("566F7B"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            var pick = new CheckBox
            {
                Content = label,
                IsChecked = s.Pick,
                Margin = new Thickness(2, 12, 2, 12),
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            System.Windows.Automation.AutomationProperties.SetName(pick, s.Label);
            pick.Click += delegate
            {
                s.Pick = pick.IsChecked == true;
                BuildSources();
                Save();
                BuildTiming();
                Update();
            };
            rows.Children.Add(pick);
        }

        if (speakers.Count == 0)
            rows.Children.Add(new TextBlock { Text = "No speakers found", Margin = new Thickness(8, 20, 0, 20) });
        BuildSources();
        BuildTiming();
    }

    // Give the slower endpoint the original stream. Mirrors can then use
    // shorter engine periods to catch up, without changing a saved selection.
    static void BuildSources()
    {
        var combo = Get<ComboBox>("Source");
        fillingSources = true;
        combo.Items.Clear();
        string current = null;
        try { current = Audio.Default(0); } catch { }
        var selected = speakers.Where(s => s.Pick).ToList();
        foreach (var s in selected)
            combo.Items.Add(new ComboBoxItem { Content = s.Label + "  ·  " + s.Detail, Tag = s.Id });
        if (Speaker.CablePresent && selected.Count >= 2)
            combo.Items.Add(new ComboBoxItem { Content = "VB-CABLE  ·  Delay all outputs", Tag = Audio.Cable });
        string preferred = Speaker.Preferred;
        if (preferred == null || !combo.Items.Cast<ComboBoxItem>().Any(o => (string)o.Tag == preferred))
            preferred = selected.OrderByDescending(s => s.Period)
                                .ThenByDescending(s => s.Id == current)
                                .Select(s => s.Id).FirstOrDefault();
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(o => (string)o.Tag == preferred);
        sourceId = preferred;
        fillingSources = false;
    }

    static void BuildTiming()
    {
        result = null;
        var panel = Get<StackPanel>("Delays");
        panel.Children.Clear();
        foreach (var item in speakers.Where(v => v.Pick && v.Id != sourceId))
        {
            Speaker s = item;
            int minimum = sourceId != Audio.Cable && s.Period < 480 ? -8 : 0;
            var row = new DockPanel
            {
                Margin = new Thickness(0, 3, 0, 3)
            };
            var val = new TextBox
            {
                Text = Math.Max(minimum, s.Delay / 100.0).ToString("0.##"),
                Width = 65,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                BorderBrush = Ink("CBD8DF"),
                Padding = new Thickness(2),
                MaxLength = 7,
                ToolTip = "Timing in milliseconds, " + minimum + " to 500"
            };
            System.Windows.Automation.AutomationProperties.SetName(val, s.Label + " delay in milliseconds");
            Action<int> adjust = delegate (int delta)
            {
                double input;
                if (!Double.TryParse(val.Text, out input) || double.IsNaN(input))
                    input = s.Delay / 100.0;
                s.Delay = (int)Math.Round(Math.Max(minimum, Math.Min(500, input + delta)) * 100);
                result = null;
                Update();
                val.Text = (s.Delay / 100.0).ToString("0.##");
                Save();
            };
            val.LostKeyboardFocus += delegate
            {
                adjust(0);
            };
            val.KeyDown += delegate (object sender, System.Windows.Input.KeyEventArgs ev)
            {
                if (ev.Key == System.Windows.Input.Key.Enter)
                {
                    adjust(0);
                    ev.Handled = true;
                }
            };
            var minus = new Button
            {
                Content = "−",
                Width = 29,
                Padding = new Thickness(2, 3, 2, 3),
                ToolTip = "Decrease by 1 ms"
            };
            var plus = new Button
            {
                Content = "+",
                Width = 29,
                Padding = new Thickness(2, 3, 2, 3),
                ToolTip = "Increase by 1 ms"
            };
            minus.Click += delegate
            {
                adjust(-1);
            };
            plus.Click += delegate
            {
                adjust(1);
            };
            foreach (FrameworkElement el in new FrameworkElement[]
            {
                new TextBlock
                {
                    Text = "ms",
                    VerticalAlignment = VerticalAlignment.Center
                },
                plus,
                val,
                minus
            }

            )
            {
                el.Margin = new Thickness(5, 0, 0, 0);
                DockPanel.SetDock(el, Dock.Right);
                row.Children.Add(el);
            }

            row.Children.Add(new TextBlock { Text = s.Label, ToolTip = s.Label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(row);
        }

        Get<Expander>("Timing").IsEnabled = panel.Children.Count > 0;
    }

    static void CancelTest()
    {
        pendingTest = false;
        if (calibration != null) calibration.Cancel();
        calibration = null;
        BuildTiming();
        result = "Canceled. Previous timing restored.";
        Update();
    }

    static string switchedMain;
    static void BeginCalibration()
    {
        switchedMain = null;
        var current = speakers.FirstOrDefault(s => s.Id == sourceId);
        var best = speakers.Where(s => s.Pick).OrderByDescending(s => s.Period).FirstOrDefault();
        if (current != null && best != null && best.Period > current.Period)
        {
            if (Busy) Stop();
            if (Busy) return;
            switchedMain = best.Label;
            Speaker.Preferred = best.Id;
            BuildSources();
            BuildTiming();
        }
        pendingTest = true;
        Warn("");
        if (!Busy) Start();
        Update();
    }

    static void TestProgress()
    {
        if (pendingTest && routed)
        {
            pendingTest = false;
            calibration = new Calibration(speakers.Where(s => s.Pick).ToArray(), sourceId);
            calibration.Start();
        }
        if (calibration == null) return;
        if (!calibration.Done)
        {
            Text("CalibrationInfo").Text = calibration.Status;
            return;
        }
        var finished = calibration;
        calibration = null;
        if (finished.Improved) Save();
        BuildTiming();
        result = (switchedMain == null ? "" : "Main output changed to " + switchedMain + ". ") + finished.Status;
        Update();
    }

    static void Update()
    {
        int count = speakers.Count(s => s.Pick);
        bool can = count >= 2 && sourceId != null;
        bool testing = pendingTest || calibration != null;
        Btn("Calibrate").IsEnabled = can;
        Btn("Calibrate").Content = testing ? "Cancel calibration" : "Auto-calibrate";
        Get<Expander>("Timing").IsEnabled = !testing && count >= 2;
        Text("CalibrationInfo").Text = testing ? "Preparing test…" :
            result ?? (Busy ? "Pause other audio first. Plays quiet test sounds without a microphone." :
            "Starts playback and plays quiet test sounds. Pause other audio first.");
        string state = routed ? "On" : Busy ? "Starting" : "Off";
        Text("Status").Text = routed ? "Playback on" : Busy ? "Starting…" : "Playback off";
        Text("Summary").Text = count + (count == 1 ? " speaker" : " speakers") + (routed ? " active" : " selected");
        Btn("Power").Content = Busy ? "Stop" : "Start";
        Btn("Power").IsEnabled = Busy || can;
        Btn("Power").Background = Ink(Busy ? "F1F6FA" : "66E9C0");
        Get<System.Windows.Shapes.Ellipse>("Led").Fill = Ink(routed ? "66E9C0" : Busy ? "FFCE7B" : "B6CCD4");
        Get<StackPanel>("Rows").IsEnabled = !Busy;
        Get<CheckBox>("Login").IsEnabled = !testing;
        Btn("Refresh").IsEnabled = !Busy;
        Get<ComboBox>("Source").IsEnabled = !Busy && count >= 2;
        Text("Hint").Text = count < 2 ? "Select at least two speakers to start." :
            Busy ? "Stop playback to change speakers." :
            sourceId == Audio.Cable ? "All selected speakers share the virtual cable." :
            "Other speakers mirror the main speaker. A small delay is possible.";
        bool fast = speakers.Any(s => s.Pick && s.Id != sourceId && s.Period < 480);
        if (sourceId != null && sourceId != Audio.Cable && count >= 2)
        {
            if (fast && !Busy)
                Text("Hint").Text = "Low-latency mirroring available. Use Adjust speaker timing to fine-tune sync.";
            if (!fast && !Busy && speakers.Any(s => s.Id == sourceId && s.Period < 480))
                Text("Hint").Text = "Auto-calibrate can switch the main output for lower latency.";
        }
        Text("TimingHint").Text = sourceId != Audio.Cable && fast
            ? "Use a negative value to play a copy earlier when the driver allows. Positive values add delay."
            : "Add delay to the speaker you hear first.";
        icon.Text = "Dual Speakers  |  " + state + "  |  " + count + " selected";
        toggle.Text = Busy ? "Turn off" : "Turn on";
        toggle.Enabled = Busy || can;
    }

    static void Route()
    {
        for (int i = 0; i < 3; i++)
            prior[i] = Audio.Default(i);
        for (int i = 0; i < 2; i++)
            if (sourceId == Audio.Cable && prior[i] == Audio.Cable)
                prior[i] = speakers.First(s => s.Pick).Id;
        routed = true;
        if (prior[0] == sourceId && prior[1] == sourceId)
            return;
        var policy = (Policy)new PolicyClass();
        for (int i = 0; i < 2; i++)
            policy.SetDefaultEndpoint(sourceId, i);
        if (Audio.Default(2) != prior[2])
            policy.SetDefaultEndpoint(prior[2], 2);
        if (Audio.Default(0) != sourceId || Audio.Default(1) != sourceId)
            throw new Exception("Windows could not select the main output.");
    }

    static void Restore()
    {
        if (!routed)
            return;
        for (int i = 0; i < 2; i++)
        {
            try
            {
                if (prior[i] != sourceId && Audio.Default(i) == sourceId)
                    ((Policy)new PolicyClass()).SetDefaultEndpoint(prior[i], i);
            }
            catch
            {
                try
                {
                    ((Policy)new PolicyClass()).SetDefaultEndpoint(speakers.First(s => s.Pick).Id, i);
                }
                catch
                {
                    Warn("Select your usual output in Windows sound settings.");
                }
            }
        }

        routed = false;
    }

    static void Play(Speaker[] chosen)
    {
        Bridge.timeBeginPeriod(1);
        Audio.resources = new List<object>();
        try
        {
            Bridge b = new Bridge(chosen, sourceId);
            double last = Stream48.Now(), start = last;
            long previous = 0;
            using (var pacer = b.Fast ? new AudioPacer() : null)
            while (!cancel)
            {
                b.Pump();
                double t = Stream48.Now();
                if (t - last > 24000)
                {
                    if (b.src.head == previous)
                        throw new Exception("The main audio output stopped. Check its connection and refresh.");
                    previous = b.src.head;
                    if (t - start >= 48000)
                        ready = true;
                    last = t;
                }

                if (pacer != null) pacer.Wait();
                else Thread.Sleep(b.Direct ? 1 : 3);
            }
        }
        catch (Exception e)
        {
            failure = e.Message;
        }
        finally
        {
            Audio.ReleaseStreams();
            Bridge.timeEndPeriod(1);
        }
    }

    static void Start()
    {
        if (Busy)
            return;
        var chosen = speakers.Where(s => s.Pick).ToArray();
        if (chosen.Length < 2 || sourceId == null)
        {
            Open();
            return;
        }

        if (!background)
        {
            Speaker.Preferred = sourceId;
            Save();
        }

        cancel = false;
        ready = false;
        failure = null;
        launched = DateTime.UtcNow;
        thread = new Thread(new ThreadStart(delegate
        {
            Play(chosen);
        }));
        thread.IsBackground = true;
        thread.Priority = ThreadPriority.AboveNormal;
        thread.Start();
        Update();
    }

    static void Stop()
    {
        background = false;
        if (pendingTest || calibration != null) CancelTest();
        cancel = true;
        Restore();
        if (thread != null)
        {
            thread.Join(2000);
            if (thread.IsAlive)
            {
                Warn("Waiting for Windows to release an audio device.");
                return;
            }
        }

        thread = null;
        Update();
    }

    static void Tick()
    {
        try
        {
            for (int i = 0; i < signals.Length; i++)
                if (signals[i].WaitOne(0))
                {
                    Command(i);
                    if (closing)
                        return;
                }

            if (background && !Busy) ResumeSaved();
            if (!Busy)
                return;
            if (failure != null)
                throw new Exception(failure);
            if (cancel)
            {
                if (!thread.IsAlive)
                    Stop();
                return;
            }

            if (!routed && ready)
            {
                Route();
                background = false;
                Update();
            }

            if (!routed && (DateTime.UtcNow - launched).TotalSeconds > 10)
                throw new Exception("Audio devices took too long to start.");
            TestProgress();
            if (routed && DateTime.UtcNow > check)
            {
                check = DateTime.UtcNow.AddMilliseconds(600);
                if (Audio.Default(0) != sourceId)
                {
                    Stop();
                    Warn("Playback stopped because the Windows output changed.");
                }
            }
        }
        catch (Exception e)
        {
            bool quiet = background;
            Stop();
            Warn("Playback stopped. " + e.Message);
            if (quiet) icon.ShowBalloonTip(4000, "Dual Speakers", "Could not restore playback. Open the tray controls to retry.", Forms.ToolTipIcon.Info);
            else Open();
        }
    }

    static void Command(int i)
    {
        if (i == 0)
            Open();
        else if (i == 1)
            Start();
        else if (i == 2)
            Stop();
        else
        {
            closing = true;
            Stop();
            app.Shutdown();
        }
    }

    static void Tray()
    {
        icon = new Forms.NotifyIcon();
        icon.Icon = Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Dual Speakers", null, delegate
        {
            Open();
        });
        toggle = menu.Items.Add("Turn on", null, delegate
        {
            if (Busy)
                Stop();
            else
                Start();
        });
        menu.Items.Add("Choose speakers…", null, delegate
        {
            Open();
            if (!Busy)
                Scan();
        });
        menu.Items.Add("Adjust timing…", null, delegate
        {
            Open();
            Get<Expander>("Timing").IsExpanded = true;
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Check for updates", null, delegate { Open(); CheckRelease(true); });
        menu.Items.Add("Exit", null, delegate
        {
            Command(3);
        });
        icon.ContextMenuStrip = menu;
        icon.MouseClick += delegate (object o, Forms.MouseEventArgs e)
        {
            if (e.Button == Forms.MouseButtons.Left)
                Open();
        };
        icon.Visible = true;
    }

    static void Tasks()
    {
        try
        {
            var list = new JumpList();
            string path = Assembly.GetExecutingAssembly().Location;
            foreach (int i in new[]
            {
                1,
                2,
                0
            }

            )
            {
                list.JumpItems.Add(new JumpTask { Title = i == 1 ? "Turn on" : i == 2 ? "Turn off" : "Open Dual Speakers", Arguments = "/" + commands[i], ApplicationPath = path, IconResourcePath = path, IconResourceIndex = 0 });
            }

            JumpList.SetJumpList(app, list);
            list.Apply();
        }
        catch
        { /* Windows may disable taskbar jump lists. The tray remains available. */
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 1 && (args[0] == "/updated" || args[0] == "/updated-on"))
        {
            bool resume = args[0] == "/updated-on";
            for (int i = 0; i < 160; i++)
            {
                Mutex previous;
                if (!Mutex.TryOpenExisting(key + "Owner", out previous)) break;
                previous.Dispose();
                Thread.Sleep(50);
            }
            args = new[] { resume ? "/on" : "/show" };
        }
        background = args.Length > 0 && args[0].Equals("/startup", StringComparison.OrdinalIgnoreCase);
        int cmd = args.Length == 0 ? 0 : Array.IndexOf(commands, args[0].TrimStart('/', '-').ToLowerInvariant());
        if (cmd < 0)
            cmd = 0;
        bool owner;
        using (var instance = new Mutex(true, key + "Owner", out owner))
        {
            if (!owner)
            {
                if (background) return;
                for (int retry = 0; retry < 20; retry++)
                    try
                    {
                        using (var signal = EventWaitHandle.OpenExisting(key + commands[cmd]))
                            signal.Set();
                        return;
                    }
                    catch (WaitHandleCannotBeOpenedException)
                    {
                        Thread.Sleep(50);
                    }

                return;
            }

            if (cmd >= 2)
                return;
            for (int i = 0; i < 4; i++)
                signals[i] = new EventWaitHandle(false, EventResetMode.AutoReset, key + commands[i]);
            app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
                    window = (Window)XamlReader.Load(s);
                app.MainWindow = window;
                window.MaxHeight = SystemParameters.WorkArea.Height - 10;
                Forms.Application.EnableVisualStyles();
                Tray();
                ConfigureUpdates();
                ConfigureLogin();
                Btn("Calibrate").Click += delegate
                {
                    if (pendingTest || calibration != null) { CancelTest(); return; }
                    BeginCalibration();
                };
                Get<ComboBox>("Source").SelectionChanged += delegate
                {
                    if (fillingSources || Busy) return;
                    var item = Get<ComboBox>("Source").SelectedItem as ComboBoxItem;
                    if (item == null) return;
                    Speaker.Preferred = sourceId = (string)item.Tag;
                    Save();
                    BuildTiming();
                    Update();
                };
                Scan();
                Btn("Power").Click += delegate
                {
                    if (Busy)
                        Stop();
                    else
                        Start();
                };
                Btn("Refresh").Click += delegate
                {
                    Scan();
                };
                Btn("Reset").Click += delegate
                {
                    foreach (var s in speakers)
                        s.Delay = s.DefaultDelay;
                    Save();
                    BuildTiming();
                    Update();
                };
                Btn("HideButton").Click += delegate
                {
                    window.Hide();
                };
                Btn("QuitButton").Click += delegate
                {
                    Command(3);
                };
                window.Closing += delegate (object sender, CancelEventArgs e)
                {
                    if (!closing)
                    {
                        e.Cancel = true;
                        window.Hide();
                    }
                };
                app.SessionEnding += delegate
                {
                    closing = true;
                    cancel = true;
                    Restore();
                };
                timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(150)
                };
                timer.Tick += delegate
                {
                    Tick();
                };
                timer.Start();
                if (background)
                    deadline = DateTime.UtcNow.AddMinutes(2);
                else if (cmd == 0)
                    Open();
                else
                    Start();
                Tasks();
                app.Run();
            }
            catch (Exception e)
            {
                Restore();
                MessageBox.Show(e.GetBaseException().Message, "Dual Speakers");
            }
            finally
            {
                cancel = true;
                Restore();
                if (icon != null)
                {
                    icon.Visible = false;
                    icon.Dispose();
                }

                foreach (var h in signals)
                    h.Dispose();
            }
        }
    }
}
