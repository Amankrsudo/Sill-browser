using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

partial class Browser
{
    static string Saved(string name)
    {
        string sync = Get("sync");
        string profile = Get("profile");
        if (profile != "" && name != "settings")
        {
            string own = Path.Combine(Dir, "profile-" + profile);
            Directory.CreateDirectory(own);
            return Path.Combine(own, name + ".txt");
        }
        bool shared = (name == "marks" || name == "pins") && sync != "" && Directory.Exists(sync);
        return Path.Combine(shared ? sync : Dir, name + ".txt");
    }

    static void Read(string name, List<string> into)
    {
        if (File.Exists(Saved(name))) into.AddRange(File.ReadAllLines(Saved(name)));
    }

    void LoadTitles()
    {
        titles.Clear();
        List<string> lines = new List<string>();
        Read("titles", lines);
        foreach (string line in lines)
        {
            int at = line.IndexOf('\t');
            if (at > 0) titles[line.Substring(0, at)] = line.Substring(at + 1);
        }
    }

    // Titles live in their own file, so marks.txt stays a plain URL list and keeps syncing as before.
    void SaveTitles()
    {
        List<string> lines = new List<string>();
        foreach (string url in marks)
        {
            string title;
            if (titles.TryGetValue(url, out title) && title != "")
                lines.Add(url + "\t" + title.Replace("\t", " ").Replace("\r", "").Replace("\n", " "));
        }
        Keep("titles", lines);
    }

    string TitleOf(string url)
    {
        string title;
        if (titles.TryGetValue(url, out title) && title != "") return title;
        string host = Host(url);
        return host == "" ? url ?? "" : host.StartsWith("www.") ? host.Substring(4) : host;
    }

    async void Start(object sender, EventArgs e)
    {
        List<string> last = new List<string>();
        Apply();
        Rounded(Handle);
        if (env == null)
        {
            System.Threading.Tasks.Task listing = LoadBlocklist();
            try
            {
                CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions();
                options.AreBrowserExtensionsEnabled = true;
                options.AdditionalBrowserArguments = (On("nogpu") ? "--disable-gpu " : "") + (On("darken") ? "--enable-features=WebContentsForceDark" : "");
                env = await CoreWebView2Environment.CreateAsync(null, Dir, options);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Install the Microsoft Edge WebView2 Runtime, then reopen Sill.\n\n" + ex.Message);
                Close();
                return;
            }
            await listing;   // ready before the first page loads
        }
        Read("marks", marks);
        LoadTitles();
        if (!secret && detached == null) SetAsideLastSession();
        if (!secret) Read("history", history);   // a private window starts with its own, empty one
        if (!secret)
        {
            if (detached == null) Read("pins", pins);
            if (detached == null && !On("norestore")) Read("tabs", last);
            address.AutoCompleteCustomSource.AddRange(history.ToArray());
            address.AutoCompleteCustomSource.AddRange(marks.ToArray());
        }
        List<string> saved = new List<string>();
        Read("places", saved);
        foreach (string line in saved)
        {
            string[] a = line.Split('\t');
            if (a.Length == 3) places[a[2]] = a[0] + "\t" + a[1];
        }
        if (!secret && detached == null)
        {
            HashSet<string> needed = new HashSet<string>(pins);
            needed.UnionWith(last);
            needed.UnionWith(marks);
            List<string> before = new List<string>();
            Read("previous-tabs", before);
            needed.UnionWith(before);
            Prune(places, needed, 2000);
        }
        string active = "";
        Dictionary<string, double> scroll = new Dictionary<string, double>();
        if (!secret && detached == null && !On("norestore")) ReadSession(out active, out scroll);
        if (!secret) LoadDownloads();
        restoring = true;
        try
        {
            foreach (string url in pins) { Tab t = Add(url); double y; if (scroll.TryGetValue(url, out y)) t.Scroll = y; }
            foreach (string url in last) if (!pins.Contains(url)) { Tab t = Add(url); double y; if (scroll.TryGetValue(url, out y)) t.Scroll = y; }
        }
        finally { restoring = false; }
        Relist();
        bool greet = firstRun && !secret && detached == null;
        if (tabs.Count == 0 && waiting.Count == 0 && !greet) Open(detached == "" ? null : detached);
        else if (tabs.Count > 0)
        {
            Tab pick = null;
            if (active != "") foreach (Tab t in tabs) if (t.Url == active) { pick = t; break; }
            Show(pick ?? tabs[tabs.Count - 1]);
        }
        if (greet) OpenWelcome();
        if (!secret && detached == null) { OpenWaiting(); StartSaving(); }
        RefreshExtNames();
        Timer hover = new Timer();
        hover.Interval = 50;
        hover.Tick += delegate { Hover(); };
        hover.Start();
        FormClosed += delegate { hover.Dispose(); };
        Timer sleeper = new Timer();
        sleeper.Interval = 30000;
        sleeper.Tick += delegate { SleepIdle(); };
        sleeper.Start();
        FormClosed += delegate { sleeper.Dispose(); };
        Timer meter = new Timer();
        meter.Interval = 5000;
        meter.Tick += delegate { if (WindowState != FormWindowState.Minimized && ActiveForm == this) { Measure(); CaptureScroll(current); } };
        meter.Start();
        FormClosed += delegate { meter.Dispose(); };
    }

    // Writes only what changed, through a temporary file, so a crash cannot leave half a file.
    void Keep(string name, List<string> lines)
    {
        string file = Saved(name), part = file + ".new";
        string text = lines.Count == 0 ? "" : string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine;
        try
        {
            string old;
            if (!written.TryGetValue(file, out old) && File.Exists(file)) old = written[file] = File.ReadAllText(file);
            if (old == text && File.Exists(file)) return;
            File.WriteAllText(part, text);
            if (File.Exists(file)) File.Replace(part, file, null); else File.Move(part, file);
            written[file] = text;
        }
        catch (IOException) { written.Remove(file); }   // busy (antivirus, sync): try again next time
        catch (UnauthorizedAccessException) { written.Remove(file); }
    }

    // the last run's tabs, set aside before this run starts writing over them
    void SetAsideLastSession()
    {
        List<string> urls = new List<string>(), session = new List<string>();
        Read("tabs", urls);
        if (urls.Count == 0) return;   // nothing there: keep the older copy
        Read("session", session);
        Keep("previous-tabs", urls);
        Keep("previous-session", session);
    }

    // Once the list is long, forget closed addresses that were only ever in Home with no folder:
    // there is nothing to put back for them, and the whole list is checked every few seconds.
    static void Prune(Dictionary<string, string> list, HashSet<string> needed, int most)
    {
        if (list.Count <= most) return;
        foreach (string url in new List<string>(list.Keys))
            if (list[url] == "Home\t" && !needed.Contains(url)) list.Remove(url);
    }

    void StartSaving()
    {
        loaded = true;
        Timer saver = new Timer();
        saver.Interval = 3000;
        saver.Tick += delegate { Save(); };
        saver.Start();
        FormClosed += delegate { saver.Dispose(); };
    }

    void Save()
    {
        if (!loaded || secret || detached != null) return;
        List<string> urls = new List<string>();
        List<string> at = new List<string>();
        foreach (Tab t in tabs) if (t.Url != null) places[t.Url] = t.Space + "\t" + t.Folder;
        foreach (KeyValuePair<string, string> p in places) at.Add(p.Value + "\t" + p.Key);
        Keep("places", at);
        foreach (Tab t in tabs) if (t.Url != null) urls.Add(t.Url);
        Keep("tabs", urls);
        Keep("pins", pins);
        Keep("history", history);
        SaveTitles();
        SaveSession();
        SaveDownloads();
    }

    void Import()
    {
        if (secret) return;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        int added = 0;
        List<string> fresh = new List<string>();
        marks.Clear();
        Read("marks", marks);
        foreach (string browser in new string[] { @"Google\Chrome", @"Microsoft\Edge", @"BraveSoftware\Brave-Browser" })
        {
            string file = Path.Combine(local, browser + @"\User Data\Default\Bookmarks");
            if (!File.Exists(file)) continue;
            string last = "";
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "\"(name|url)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
            {
                string value = Unescape(m.Groups[2].Value);
                if (m.Groups[1].Value == "name") { last = value; continue; }
                if (!value.StartsWith("http")) continue;
                if (!marks.Contains(value))
                {
                    marks.Add(value);
                    fresh.Add(value);
                    added++;
                }
                if (last != "") titles[value] = last;
                last = "";
            }
        }
        address.AutoCompleteCustomSource.AddRange(fresh.ToArray());   // in one go
        File.WriteAllLines(Saved("marks"), marks.ToArray());
        SaveTitles();
        Tell("Import", added + " bookmarks imported.");
    }

    void ForgetBrowsing()
    {
        history.Clear();
        closed.Clear();
        downloads.Clear();
        places.Clear();   // remembers which space and folder each address was in
        written.Clear();  // other windows may have rewritten the files
        address.AutoCompleteCustomSource.Clear();
        RefreshPages("history");
        RefreshPages("downloads");
    }

    void Bookmark()
    {
        if (current == null || current.Url == null || secret) return;
        marks.Clear();
        Read("marks", marks);
        bool add = !marks.Remove(current.Url);
        if (add)
        {
            marks.Add(current.Url);
            string title = Ready() ? current.View.CoreWebView2.DocumentTitle : "";
            titles[current.Url] = string.IsNullOrEmpty(title) || title == "about:blank" ? Host(current.Url) : title;
        }
        else titles.Remove(current.Url);
        File.WriteAllLines(Saved("marks"), marks.ToArray());
        SaveTitles();
        Toast(add ? "Bookmarked" : "Bookmark removed");
    }

    // ---------- downloads ----------

    void Track(CoreWebView2DownloadOperation op)
    {
        Download d = new Download();
        d.Name = Path.GetFileName(op.ResultFilePath);
        d.Path = op.ResultFilePath;
        d.Url = op.Uri;
        d.State = "In progress";
        downloads.Insert(0, d);
        if (downloads.Count > 100) downloads.RemoveAt(downloads.Count - 1);
        op.StateChanged += delegate
        {
            d.Path = op.ResultFilePath;
            d.Name = Path.GetFileName(op.ResultFilePath);
            d.Received = op.BytesReceived;
            d.Total = op.TotalBytesToReceive.HasValue ? (long)Math.Min(op.TotalBytesToReceive.Value, (ulong)long.MaxValue) : 0;
            if (op.State == CoreWebView2DownloadState.Completed) d.State = "Done";
            else if (op.State == CoreWebView2DownloadState.Interrupted) d.State = "Interrupted";
            SaveDownloads();
            RefreshPages("downloads");
        };
        SaveDownloads();
        RefreshPages("downloads");
    }

    void SaveDownloads()
    {
        if (secret) return;   // a private window leaves no record, and must not replace the normal list
        List<string> lines = new List<string>();
        foreach (Download d in downloads) lines.Add(d.State + "\t" + d.Url + "\t" + d.Path);
        Keep("downloads", lines);
    }

    void LoadDownloads()
    {
        List<string> lines = new List<string>();
        Read("downloads", lines);
        foreach (string line in lines)
        {
            string[] a = line.Split('\t');
            if (a.Length < 3) continue;
            Download d = new Download();
            d.State = a[0];
            d.Url = a[1];
            d.Path = a[2];
            d.Name = Path.GetFileName(a[2]);
            downloads.Add(d);
        }
    }

    // ---------- session: active tab and scroll positions ----------

    void SaveSession()
    {
        List<string> session = new List<string>();
        session.Add(current != null && current.Url != null ? current.Url : "");
        foreach (Tab t in tabs) if (t.Url != null && t.Scroll > 0) session.Add(t.Url + "\t" + ((int)t.Scroll));
        Keep("session", session);
    }

    void ReadSession(out string active, out Dictionary<string, double> scroll, string file = "session")
    {
        active = "";
        scroll = new Dictionary<string, double>();
        List<string> session = new List<string>();
        Read(file, session);
        if (session.Count > 0) active = session[0];
        for (int i = 1; i < session.Count; i++)
        {
            string[] a = session[i].Split('\t');
            double y;
            if (a.Length == 2 && double.TryParse(a[1], out y)) scroll[a[0]] = y;
        }
    }

    async void CaptureScroll(Tab t)
    {
        if (t == null || !Has(t) || t.Url == null || t.Page != null) return;
        try
        {
            string reply = await t.View.CoreWebView2.ExecuteScriptAsync("String(Math.round(window.scrollY))");
            double y;
            if (reply != null && double.TryParse(reply.Trim('"'), out y) && y >= 0) t.Scroll = y;
        }
        catch (Exception) { }
    }

    void RestoreSession()
    {
        List<string> urls = new List<string>();
        Read("previous-tabs", urls);
        if (urls.Count == 0) { Toast("Nothing to restore"); return; }
        string active;
        Dictionary<string, double> scroll;
        ReadSession(out active, out scroll, "previous-session");
        Tab pick = null;
        restoring = true;
        try
        {
            foreach (string url in urls)
            {
                Tab t = Add(url);
                double y;
                if (scroll.TryGetValue(url, out y)) t.Scroll = y;
                if (url == active) pick = t;
            }
        }
        finally { restoring = false; }
        Relist();
        if (pick != null) Show(pick);
        Toast(urls.Count + " tabs restored");
    }
}
