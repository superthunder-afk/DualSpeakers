using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

partial class PanelApp
{
    const string repository = "superthunder-afk/DualSpeakers";
    const string api = "https://api.github.com/repos/" + repository + "/releases/latest";
    static readonly Version localVersion = Assembly.GetExecutingAssembly().GetName().Version;
    static readonly string exe = Assembly.GetExecutingAssembly().Location;
    static readonly string disabled = Path.Combine(Path.GetDirectoryName(Speaker.PathName), "disable-update-checks");
    static bool checking;
    static Release offer;
    static DispatcherTimer watcher;

    public class Asset
    {
        public string name { get; set; }
        public string digest { get; set; }
        public string browser_download_url { get; set; }
        public long size { get; set; }
    }
    public class Release
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public Asset[] assets { get; set; }
        public Version Version;
        public Asset Binary;
    }

    static void Fetch(string url, Stream destination, long limit)
    {
        for (int hop = 0; hop < 5; hop++)
        {
            var uri = new Uri(url);
            if (uri.Scheme != "https" || !uri.IsDefaultPort ||
                !(uri.Host == "github.com" || uri.Host == "api.github.com" ||
                  uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com"))
                throw new InvalidDataException("Unexpected download destination.");
            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = "DualSpeakers/" + localVersion.ToString(3);
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = false;
            using (var response = (HttpWebResponse)req.GetResponse())
            {
                if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                {
                    url = new Uri(uri, response.Headers["Location"]).AbsoluteUri;
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK) throw new IOException("Unexpected HTTP response.");
                using (var input = response.GetResponseStream())
                {
                    byte[] buffer = new byte[32768];
                    int count;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (destination.Length + count > limit) throw new InvalidDataException("Download too large.");
                        destination.Write(buffer, 0, count);
                    }
                }
                return;
            }
        }
        throw new IOException("Too many redirects.");
    }

    internal static Release Latest()
    {
        using (var data = new MemoryStream())
        {
            Fetch(api, data, 1048576);
            var r = new JavaScriptSerializer().Deserialize<Release>(System.Text.Encoding.UTF8.GetString(data.ToArray()));
            if (r == null || r.prerelease || r.draft || !Regex.IsMatch(r.tag_name ?? "", @"^v\d+\.\d+\.\d+$"))
                throw new InvalidDataException("Expected a stable GitHub release.");
            r.Version = new Version(r.tag_name.Substring(1) + ".0");
            if (r.Version <= localVersion) return null;
            r.Binary = r.assets.Single(a => a.name == "DualSpeakers.exe");
            var a1 = r.Binary;
            if (!Regex.IsMatch(a1.digest ?? "", "^sha256:[0-9a-f]{64}$") ||
                a1.browser_download_url != "https://github.com/" + repository + "/releases/download/" + r.tag_name + "/DualSpeakers.exe" ||
                a1.size < 1024 || a1.size > 67108864)
                throw new InvalidDataException("Release metadata is incomplete.");
            return r;
        }
    }

    internal static void Verify(string file, Release r)
    {
        using (var stream = File.OpenRead(file))
        using (var sha = SHA256.Create())
        {
            string digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            if (stream.Length != r.Binary.size || "sha256:" + digest != r.Binary.digest)
                throw new InvalidDataException("Checksum mismatch.");
        }
        var identity = AssemblyName.GetAssemblyName(file);
        if (identity.Name != "DualSpeakers" || identity.Version != r.Version || identity.Version <= localVersion)
            throw new InvalidDataException("Unexpected executable or version.");
    }

    internal static void Download(Release r, string file)
    {
        using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            Fetch(r.Binary.browser_download_url, output, r.Binary.size);
        Verify(file, r);
    }

    static void RefreshButton()
    {
        Btn("Upgrade").Content = checking ? "Please wait…" :
            offer == null ? "Check for updates" : "Update & restart";
        Btn("Upgrade").IsEnabled = !checking;
    }

    static async void CheckRelease(bool manual)
    {
        if (checking || closing) return;
        checking = true;
        RefreshButton();
        if (manual) Text("UpdateStatus").Text = "Checking GitHub…";
        try
        {
            var latest = await Task.Run(() => Latest());
            if (closing) return;
            bool notify = latest != null && (offer == null || offer.Version != latest.Version);
            offer = latest;
            Text("UpdateStatus").Text = latest != null ? latest.tag_name + " available" :
                "v" + localVersion.ToString(3) + " · Up to date";
            if (notify && !window.IsVisible)
                icon.ShowBalloonTip(5000, "Dual Speakers " + latest.tag_name, "Open Dual Speakers to update and restart.", System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (Exception)
        {
            if (manual) Text("UpdateStatus").Text = "Check failed. Try again later.";
        }
        finally { checking = false; RefreshButton(); }
    }

    internal static void ReplaceAndLaunch(string staged, Release r, bool resume)
    {
        Verify(staged, r);
        string backup = exe + ".previous";
        if (File.Exists(backup))
        {
            if (AssemblyName.GetAssemblyName(backup).Name != "DualSpeakers")
                throw new IOException("Backup path already in use.");
            File.Delete(backup);
        }
        File.Move(exe, backup);
        bool moved = false;
        try
        {
            File.Move(staged, exe);
            moved = true;
            Verify(exe, r);
            var child = Process.Start(new ProcessStartInfo(exe, resume ? "/updated-on" : "/updated")
                { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            if (child == null) throw new IOException("Could not restart.");
        }
        catch
        {
            if (moved) File.Move(exe, staged);
            File.Move(backup, exe);
            throw;
        }
    }

    static async void Install()
    {
        if (checking || closing || offer == null) return;
        if (pendingTest || calibration != null) { Warn("Finish calibration before updating."); return; }
        checking = true;
        RefreshButton();
        Text("UpdateStatus").Text = "Downloading " + offer.tag_name + "…";
        string staged = exe + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var release = offer;
            await Task.Run(() => Download(release, staged));
            if (closing) return;
            if (pendingTest || calibration != null) { Warn("Finish calibration before updating."); return; }
            bool resume = Busy;
            if (resume) Stop();
            try { ReplaceAndLaunch(staged, release, resume); }
            catch { if (resume && !Busy) Start(); throw; }
            Command(3);
        }
        catch (Exception e)
        {
            Text("UpdateStatus").Text = "Update failed. Retry later.";
            Warn(e is UnauthorizedAccessException ? "Move Dual Speakers to a writable folder." :
                "Could not download, verify or install the update. The existing version is still running.");
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch (IOException) {} catch (UnauthorizedAccessException) {}
            checking = false;
            if (!closing) RefreshButton();
        }
    }

    static void ConfigureUpdates()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var auto = Get<CheckBox>("AutoCheck");
        auto.IsChecked = !File.Exists(disabled);
        Text("UpdateStatus").Text = "v" + localVersion.ToString(3);
        RefreshButton();
        Btn("Upgrade").Click += delegate { if (offer == null) CheckRelease(true); else Install(); };
        auto.Click += delegate
        {
            try
            {
                if (auto.IsChecked == true) { File.Delete(disabled); CheckRelease(true); }
                else { Directory.CreateDirectory(Path.GetDirectoryName(disabled)); File.WriteAllText(disabled, "off"); }
            }
            catch { auto.IsChecked = !File.Exists(disabled); Warn("Could not save update preferences."); }
        };
        watcher = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        watcher.Tick += delegate
        {
            watcher.Interval = TimeSpan.FromDays(1);
            if (auto.IsChecked == true) CheckRelease(false);
        };
        watcher.Start();
    }
}
