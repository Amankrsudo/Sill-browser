using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

class MediaJob
{
    public volatile string Name, Status = "Starting...", File, Error;
    public volatile int Percent;
    public volatile bool Done, Cancelled;
    public Process Running;

    public void Cancel()
    {
        if (Done) return;
        Cancelled = true;
        // /T also ends the ffmpeg and helper processes started underneath
        try { if (Running != null && !Running.HasExited) Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + Running.Id) { CreateNoWindow = true, UseShellExecute = false }); }
        catch (Exception) { }
    }
}

partial class Browser
{
    static string MediaTools { get { return Path.Combine(Dir, "media-tools"); } }   // Dir is set in Sill.cs
    static readonly List<MediaJob> jobs = new List<MediaJob>();
    static bool exitHooked, fetching;
    GlyphButton grab;
    Form mediaPanel;
    bool mediaAsking;

    static bool HasTools()
    {
        foreach (string exe in new string[] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe", "deno.exe" })
            if (!File.Exists(Path.Combine(MediaTools, exe))) return false;
        return true;
    }

    static bool Busy() { return fetching || jobs.Exists(delegate(MediaJob j) { return !j.Done; }); }

    void DownloadButton()
    {
        if (grab == null)
        {
            grab = new GlyphButton("\uE896");
            grab.Click += delegate { MediaPanel(); };
            tips.SetToolTip(grab, "Download video or audio from this page");
            tools.Controls.Add(grab);
            tools.Controls.SetChildIndex(grab, 0);
            Timer glow = new Timer();
            glow.Interval = 500;
            glow.Tick += delegate { Color c = Busy() ? Theme.Accent : Theme.Ink; if (grab.ForeColor != c) grab.ForeColor = c; };
            glow.Start();
            FormClosed += delegate { glow.Dispose(); };
            if (!exitHooked) Application.ApplicationExit += delegate { foreach (MediaJob j in jobs) j.Cancel(); };
            exitHooked = true;
        }
        grab.Visible = On("media");
        grab.ForeColor = Theme.Ink;
        grab.BackColor = Theme.Back;
        if (On("media")) tools.Width += Ui.S(34);
    }

    string MediaFolder()
    {
        if (Get("mediadir") != "") return Get("mediadir");
        if (Get("downloads") != "") return Get("downloads");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    void RemoveTools()
    {
        if (Busy()) { Toast("Wait for downloads to finish first."); return; }
        try { if (Directory.Exists(MediaTools)) Directory.Delete(MediaTools, true); Toast("Downloader tools removed."); }
        catch (Exception ex) { Toast("Could not remove: " + ex.Message); }
    }

    async Task<bool> FetchTools(Label status)
    {
        if (HasTools()) return true;
        if (fetching) return false;
        if (!Say("Download tools?", "Sill needs yt-dlp, FFmpeg and Deno (about 160 MB, one time). Download them now?", "Download", "Not now")) return false;
        fetching = true;
        try
        {
            Directory.CreateDirectory(MediaTools);
            // fixed, tested versions: a file that does not match its SHA-256 is thrown away
            await Fetch("https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe", "yt-dlp.exe",
                "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6", status);
            await Fetch("https://github.com/yt-dlp/FFmpeg-Builds/releases/download/autobuild-2026-10-31-18-18/ffmpeg-N-128251-g6d1bfd7609-win64-gpl-shared.zip", "ffmpeg.zip",
                "de0839788c3f9a649dfb49f6f800a58532c5055ad9af7a75c0aa02043b880591", status);
            await Fetch("https://github.com/denoland/deno/releases/download/v2.9.7/deno-x86_64-pc-windows-msvc.zip", "deno.zip",
                "a0c3101b4158d1dfb7d6a78a7bf0f3de80c96bb423c152beec8beb22786f2238", status);
            status.Text = "Unpacking...";
            await Task.Run((Action)delegate
            {
                foreach (string name in new string[] { "ffmpeg.zip", "deno.zip" })
                {
                    string zip = Path.Combine(MediaTools, name);
                    using (ZipArchive a = ZipFile.OpenRead(zip))
                        foreach (ZipArchiveEntry e in a.Entries)
                            if (e.Name.EndsWith(".dll")) e.ExtractToFile(Path.Combine(MediaTools, e.Name), true);
                    using (ZipArchive a = ZipFile.OpenRead(zip))
                        foreach (ZipArchiveEntry e in a.Entries)
                            if (e.Name.EndsWith(".exe") && e.Name != "ffplay.exe") e.ExtractToFile(Path.Combine(MediaTools, e.Name), true);
                    File.Delete(zip);
                }
            });
            status.Text = "Tools ready.";
            return HasTools();
        }
        catch (Exception ex) { status.Text = "Could not get the tools: " + ex.Message; return false; }
        finally { fetching = false; }
    }

    static async Task Fetch(string url, string name, string sha256, Label status)
    {
        string file = Path.Combine(MediaTools, name), part = file + ".part";
        using (WebClient web = new WebClient())
        {
            web.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e) { if (!status.IsDisposed) status.Text = "Getting " + name + "  " + e.ProgressPercentage + "%"; };
            await web.DownloadFileTaskAsync(new Uri(url), part);
        }
        string got = await Task.Run(delegate
        {
            using (var hash = System.Security.Cryptography.SHA256.Create())
            using (FileStream data = File.OpenRead(part))
                return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        });
        if (got != sha256) { File.Delete(part); throw new InvalidDataException(name + " did not match its checksum, so it was deleted."); }
        if (File.Exists(file)) File.Delete(file);
        File.Move(part, file);
    }

    static Process Tool(string exe, string args, string folder, Action<string> line)
    {
        ProcessStartInfo info = new ProcessStartInfo(Path.Combine(MediaTools, exe), args);
        info.WorkingDirectory = folder;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardOutputEncoding = info.StandardErrorEncoding = Encoding.UTF8;
        info.EnvironmentVariables["PATH"] = MediaTools + ";" + Environment.GetEnvironmentVariable("PATH");
        Process p = new Process();
        p.StartInfo = info;
        DataReceivedEventHandler read = delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) line(e.Data); };
        p.OutputDataReceived += read;
        p.ErrorDataReceived += read;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    static async Task Grab(MediaJob job, string url, string kind, string folder)
    {
        // GIF source goes to a temporary folder so an earlier mp4 is never overwritten or deleted
        string work = kind == "GIF" ? Path.Combine(MediaTools, "tmp-" + Guid.NewGuid().ToString("N")) : folder;
        try
        {
            Directory.CreateDirectory(work);
            string format = kind == "Audio" ? "-x --audio-format mp3"
                : "-f bv*+ba/b --merge-output-format mp4 -S " + (kind == "720p" ? "res:720," : "") + "vcodec:h264,acodec:m4a";
            if (kind == "GIF") format += " --match-filter \"duration<=?60\"";
            string args = "--ignore-config --no-playlist --newline --no-colors --encoding utf-8 --windows-filenames --progress " + format +
                " --ffmpeg-location \"" + MediaTools + "\" --print \"after_move:FILE:%(filepath)s\" -o \"%(title).80s [%(id)s]" +
                (kind == "720p" ? " 720p" : "") + ".%(ext)s\" -- \"" + url + "\"";
            job.Running = Tool("yt-dlp.exe", args, work, delegate(string text)
            {
                Match m = Regex.Match(text, @"^\[download\]\s+(\d+)");
                if (m.Success) { job.Percent = Math.Min(100, int.Parse(m.Groups[1].Value)); job.Status = "Downloading"; }
                else if (text.StartsWith("FILE:")) { job.File = Path.Combine(work, text.Substring(5)); job.Name = Path.GetFileName(job.File); }
                else if (text.StartsWith("ERROR:")) job.Error = text.Substring(6).Trim();
            });
            Process first = job.Running;
            await Task.Run((Action)first.WaitForExit);
            if (job.Cancelled) job.Status = "Cancelled";
            else if (first.ExitCode != 0) job.Status = "Failed: " + (job.Error ?? "yt-dlp error");
            else if (job.File == null) job.Status = kind == "GIF" ? "Skipped: GIF is for clips up to 60 s" : "Nothing downloaded";
            else if (kind == "GIF")
            {
                job.Status = "Making GIF";
                string gif = Path.Combine(folder, Path.GetFileNameWithoutExtension(job.File) + ".gif");
                job.Running = Tool("ffmpeg.exe", "-y -v error -i \"" + job.File + "\" -vf \"fps=12,scale='min(480,iw)':-1:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse\" \"" + gif + "\"",
                    work, delegate(string text) { job.Error = text; });
                Process second = job.Running;
                await Task.Run((Action)second.WaitForExit);
                job.Status = job.Cancelled ? "Cancelled" : second.ExitCode == 0 ? "Done" : "Failed: " + job.Error;
                job.File = gif;
                job.Name = Path.GetFileName(gif);
            }
            else job.Status = "Done";
        }
        catch (Exception ex) { job.Status = "Failed: " + ex.Message; }
        finally
        {
            job.Done = true;
            if (work != folder) try { Directory.Delete(work, true); } catch (Exception) { }
        }
    }

    void MediaPanel()
    {
        if (mediaPanel != null && !mediaPanel.IsDisposed) mediaPanel.Close();
        string url = current == null ? null : current.Url;
        bool web = url != null && url.StartsWith("http");
        string title = web && Has(current) ? current.View.CoreWebView2.DocumentTitle : "Paste a video or post link below";

        Card f = new Card(Ui.S(372), Ui.S(456));
        mediaPanel = f;
        f.Text = "Download";
        f.Font = Font;
        f.Location = new Point(Right - f.Width - Ui.S(16), Top + Ui.S(90));
        f.Words("Download", Heading, Theme.Ink, Ui.S(20), Ui.S(14), Ui.S(280), Ui.S(24));
        SoftButton shut = f.Choice("\u2715", DialogResult.None, false, Ui.S(334), Ui.S(12), Ui.S(26));
        shut.Height = Ui.S(26);
        shut.BackColor = Theme.Back;
        shut.TabStop = false;   // the link box takes the keyboard; Esc closes
        shut.Click += delegate { f.Close(); };

        FlowLayoutPanel p = new FlowLayoutPanel();
        p.SetBounds(Ui.S(12), Ui.S(46), Ui.S(348), Ui.S(398));
        p.BackColor = Color.Transparent;
        p.FlowDirection = FlowDirection.TopDown;
        p.WrapContents = false;
        p.AutoScroll = true;
        f.Controls.Add(p);
        p.HandleCreated += delegate { SetWindowTheme(p.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); };
        p.Scroll += delegate { p.Invalidate(true); };
        p.MouseWheel += delegate { p.Invalidate(true); };
        Func<string, int, Label> label = delegate(string text, int height)
        {
            Label l = new GlassLabel();
            l.BackColor = Color.Transparent;
            l.Text = text;
            l.UseMnemonic = false;
            l.AutoEllipsis = true;
            l.Size = new Size(Ui.S(320), Ui.S(height));
            return l;
        };
        Func<string, int, Button> button = delegate(string text, int width)
        {
            Button b = Plain(text, Ui.S(width));
            b.TextAlign = ContentAlignment.MiddleCenter;
            b.BackColor = Theme.Lift;
            b.ForeColor = Theme.Ink;
            b.Margin = new Padding(Ui.S(3));
            return b;
        };

        p.Controls.Add(label(title, 24));
        p.Controls.Add(label("Link (on X: Share > Copy link, then paste)", 22));
        PillBox field = new PillBox(Ui.S(324));
        TextBox link = field.Box;
        // the X home address points to no particular post, so leave the box empty there
        if (web && !Regex.IsMatch(url, @"^https?://(www\.)?(x|twitter)\.com(/home)?/?([?#].*)?$")) link.Text = url;
        p.Controls.Add(field);
        FlowLayoutPanel kinds = new FlowLayoutPanel();
        kinds.AutoSize = true;
        kinds.BackColor = Color.Transparent;
        Label status = label(fetching ? "Getting tools..." : "", 22);
        foreach (string item in new string[] { "Best", "720p", "Audio", "GIF" })
        {
            string kind = item;
            Button b = button(kind, 74);
            b.Click += async delegate
            {
                string folder = MediaFolder();
                Uri address;
                if (!Uri.TryCreate(link.Text.Trim(), UriKind.Absolute, out address) || !address.Scheme.StartsWith("http"))
                {
                    status.Text = "Paste a full link starting with https://";
                    return;
                }
                string target = address.AbsoluteUri;
                Match post = Regex.Match(target, @"^https?://(www\.)?(x|twitter)\.com/[^/]+/status/\d+(/video/[1-4](?![0-9]))?");
                if (post.Success) target = post.Value;
                mediaAsking = true;
                Task<bool> ready = FetchTools(status);   // any question is asked before this returns
                mediaAsking = false;
                if (!await ready) return;
                MediaJob job = new MediaJob();
                job.Name = target;
                jobs.Add(job);
                await Grab(job, target, kind, folder);
            };
            kinds.Controls.Add(b);
        }
        p.Controls.Add(kinds);
        Label where = label("Save to: " + MediaFolder(), 22);
        Button change = button("Change", 90);
        change.Click += delegate { mediaAsking = true; cfg["mediadir"] = PickFolder(MediaFolder()); mediaAsking = false; WriteCfg(); where.Text = "Save to: " + MediaFolder(); };
        p.Controls.Add(where);
        p.Controls.Add(change);
        p.Controls.Add(status);
        Button clear = button("Clear finished", 130);
        clear.Click += delegate { jobs.RemoveAll(delegate(MediaJob j) { return j.Done; }); };
        p.Controls.Add(clear);

        List<Action> refresh = new List<Action>();
        List<MediaJob> seen = new List<MediaJob>();
        Action fill = delegate
        {
            foreach (MediaJob next in jobs)
            {
                MediaJob job = next;
                if (seen.Contains(job)) continue;
                seen.Add(job);
                Label name = label("", 60);
                Meter bar = new Meter();
                bar.Size = new Size(Ui.S(324), Ui.S(8));
                Button act = button("", 100);
                act.Click += delegate
                {
                    if (!job.Done) job.Cancel();
                    else if (job.Status != "Done") { mediaAsking = true; Tell("Download", job.Status + "\n\n" + job.Name); mediaAsking = false; }
                    else if (job.File != null && File.Exists(job.File)) Process.Start("explorer.exe", "/select,\"" + job.File + "\"");
                };
                p.Controls.Add(name);
                p.Controls.Add(bar);
                p.Controls.Add(act);
                Button drop = button("Remove", 100);
                drop.Click += delegate { jobs.Remove(job); };
                p.Controls.Add(drop);
                refresh.Add(delegate
                {
                    if (!jobs.Contains(job)) { name.Dispose(); bar.Dispose(); act.Dispose(); drop.Dispose(); return; }
                    drop.Visible = job.Done;
                    name.Text = job.Status + "\n" + job.Name;
                    bar.Value = job.Percent;
                    bar.Visible = !job.Done;
                    act.Text = !job.Done ? "Cancel" : job.Status == "Done" ? "Open folder" : "Why?";
                    act.Visible = true;
                });
            }
            foreach (Action one in refresh) one();
        };
        Timer tick = new Timer();
        tick.Interval = 300;
        tick.Tick += delegate { fill(); };
        tick.Start();
        f.FormClosed += delegate { tick.Dispose(); };
        fill();
        bool wasDown = true;   // ignore the click that opened the panel
        Timer outside = new Timer();
        outside.Interval = 30;
        outside.Tick += delegate
        {
            bool down = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
            if (down && !wasDown && !mediaAsking && !f.IsDisposed && !f.Bounds.Contains(Cursor.Position)) f.Close();
            wasDown = down;
        };
        outside.Start();
        f.FormClosed += delegate { outside.Dispose(); };
        f.ActiveControl = link;
        f.Show(this);
    }
}
