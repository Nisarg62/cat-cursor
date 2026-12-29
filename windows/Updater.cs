using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

/// Checks Nisarg62/cat-cursor on GitHub for newer releases, and can download & self-update the portable .exe.
static class Updater
{
    public const string Repo = "Nisarg62/cat-cursor";
    const string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string CurrentTag => "v" + CurrentVersion.ToString(3);

    public sealed class ReleaseInfo
    {
        public string tag, url, exeUrl, zipUrl;
        public Version version;
    }

    public static Version ParseTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
        int dash = s.IndexOfAny(new[] { '-', '+' });
        if (dash > 0) s = s.Substring(0, dash);
        if (!Version.TryParse(s, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static bool IsNewer(string tag, Version current) => ParseTag(tag) is Version v && v > current;

    static HttpWebRequest Request(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "CatCursor/" + CurrentVersion.ToString(3);
        req.Accept = "application/vnd.github+json";
        req.Timeout = 10000;
        req.ReadWriteTimeout = 30000;
        return req;
    }

    public static ReleaseInfo FetchLatest()
    {
        using (var res = (HttpWebResponse)Request(ApiUrl).GetResponse())
        using (var sr = new StreamReader(res.GetResponseStream()))
        {
            var js = new JavaScriptSerializer();
            var d = js.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
            if (d == null) return null;
            string tag = d.TryGetValue("tag_name", out var t) ? Convert.ToString(t) : null;
            var ver = ParseTag(tag);
            if (ver == null) return null;
            var info = new ReleaseInfo
            {
                tag = tag,
                version = ver,
                url = d.TryGetValue("html_url", out var u) ? Convert.ToString(u) : "https://github.com/" + Repo + "/releases/latest"
            };
            if (d.TryGetValue("assets", out var raw) && raw is System.Collections.IEnumerable list)
            {
                foreach (var item in list)
                {
                    if (!(item is IDictionary<string, object> a)) continue;
                    string name = a.TryGetValue("name", out var n) ? Convert.ToString(n) : "";
                    string dl = a.TryGetValue("browser_download_url", out var b) ? Convert.ToString(b) : "";
                    if (string.IsNullOrEmpty(dl)) continue;
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && info.exeUrl == null) info.exeUrl = dl;
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && info.zipUrl == null) info.zipUrl = dl;
                }
            }
            return info;
        }
    }

    public static void CheckInBackground(bool silent, Control marshal = null, Action onRestart = null)
    {
        new Thread(() =>
        {
            try
            {
                var latest = FetchLatest();
                if (latest == null)
                {
                    if (!silent) Show(() => MessageBox.Show("Could not read release info from GitHub.", "Cat Cursor Update", MessageBoxButtons.OK, MessageBoxIcon.Warning), marshal);
                    return;
                }
                if (latest.version <= CurrentVersion)
                {
                    if (!silent) Show(() => MessageBox.Show($"You're up to date ({CurrentTag}).", "Cat Cursor Update", MessageBoxButtons.OK, MessageBoxIcon.Information), marshal);
                    return;
                }
                string dlUrl = latest.exeUrl ?? latest.zipUrl;
                bool canReplace = CanWriteExeDir();
                Show(() =>
                {
                    string prompt = canReplace && dlUrl != null
                        ? $"A new version of Cat Cursor ({latest.tag}) is available!\nYou are running {CurrentTag}.\n\nDownload and install it now?"
                        : $"A new version of Cat Cursor ({latest.tag}) is available!\nYou are running {CurrentTag}.\n\nOpen the release page on GitHub?";
                    var choice = MessageBox.Show(prompt, "Cat Cursor Update", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (choice != DialogResult.Yes) return;
                    if (!canReplace || dlUrl == null)
                    {
                        Process.Start(new ProcessStartInfo(latest.url) { UseShellExecute = true });
                        return;
                    }
                    new Thread(() => DownloadAndInstall(latest, marshal, onRestart)) { IsBackground = true, Name = "Cat Cursor updater" }.Start();
                }, marshal);
            }
            catch (Exception e)
            {
                if (!silent) Show(() => MessageBox.Show("Failed to check for updates:\n" + e.Message, "Cat Cursor Update", MessageBoxButtons.OK, MessageBoxIcon.Warning), marshal);
            }
        }) { IsBackground = true, Name = "Cat Cursor update check" }.Start();
    }

    static void Show(Action ui, Control marshal)
    {
        if (marshal != null && marshal.IsHandleCreated && !marshal.IsDisposed) marshal.BeginInvoke(ui);
        else ui();
    }

    static bool CanWriteExeDir()
    {
        try
        {
            string dir = Path.GetDirectoryName(Program.Exe);
            if (string.IsNullOrEmpty(dir)) return false;
            string probe = Path.Combine(dir, ".catcursor-write-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    static void DownloadAndInstall(ReleaseInfo info, Control marshal, Action onRestart)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CatCursor-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempDir);
            string newExe;
            if (info.exeUrl != null)
            {
                newExe = Path.Combine(tempDir, "Cat Cursor.exe");
                DownloadFile(info.exeUrl, newExe);
            }
            else
            {
                string zip = Path.Combine(tempDir, "update.zip");
                DownloadFile(info.zipUrl, zip);
                ZipFile.ExtractToDirectory(zip, tempDir);
                var files = Directory.GetFiles(tempDir, "*.exe", SearchOption.AllDirectories);
                if (files.Length == 0) throw new IOException("No .exe found in the downloaded archive.");
                newExe = files[0];
            }
            if (new FileInfo(newExe).Length < 100000) throw new IOException("Downloaded file is unexpectedly small.");

            string target = Program.Exe;
            int pid = Process.GetCurrentProcess().Id;
            string cmdPath = Path.Combine(tempDir, "apply.cmd");
            string script =
                "@echo off\r\n" +
                ":wait\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>NUL | find /I \"{pid}\" >NUL\r\n" +
                "if not errorlevel 1 (timeout /t 1 /nobreak >NUL & goto wait)\r\n" +
                $"move /Y \"{newExe}\" \"{target}\" >NUL\r\n" +
                $"start \"\" \"{target}\" --background\r\n" +
                $"rmdir /S /Q \"{tempDir}\"\r\n";
            File.WriteAllText(cmdPath, script);
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmdPath + "\"")
            {
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false
            });
            Show(() => onRestart?.Invoke(), marshal);
        }
        catch (Exception e)
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch (IOException) { }
            Show(() => MessageBox.Show("Update failed:\n" + e.Message + "\n\nOpening GitHub release page instead.", "Cat Cursor Update", MessageBoxButtons.OK, MessageBoxIcon.Warning), marshal);
            try { Process.Start(new ProcessStartInfo(info.url) { UseShellExecute = true }); } catch (Exception) { }
        }
    }

    static void DownloadFile(string url, string dest)
    {
        using (var res = (HttpWebResponse)Request(url).GetResponse())
        using (var src = res.GetResponseStream())
        using (var dst = File.Create(dest))
            src.CopyTo(dst);
    }
}
