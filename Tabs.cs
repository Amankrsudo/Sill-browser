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
    // A page process died: reload that tab. If the whole engine died, restart and restore the tabs.
    void Recover(Tab t, CoreWebView2ProcessFailedKind kind)
    {
        if (IsDisposed || t.View.IsDisposed) return;
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            if (restarting || (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds < 30) return;
            restarting = true;
            Relaunch();
        }
        else if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited && Has(t))
        {
            if ((DateTime.Now - t.Crashed).TotalSeconds < 15) { Toast("This page keeps crashing. Press F5 to try again."); return; }
            t.Crashed = DateTime.Now;
            t.View.CoreWebView2.Reload();
            Toast("The page crashed and was reloaded");
        }
    }

    // Pause painting while many controls change, then repaint once.
    static bool Freeze(Control c)
    {
        if (!c.IsHandleCreated || !c.Visible) return false;
        SendMessage(c.Handle, 0x000B, IntPtr.Zero, null);
        return true;
    }

    static void Thaw(Control c, bool held)
    {
        if (!held) return;
        SendMessage(c.Handle, 0x000B, (IntPtr)1, null);
        c.Invalidate(true);
    }

    // Private working set, the same kind of figure Task Manager shows in its Memory column.
    static long Ram(int pid)
    {
        long whole;
        try { using (Process p = Process.GetProcessById(pid)) whole = p.WorkingSet64; }
        catch (Exception) { return 0; }

        IntPtr process = OpenProcess(0x410, false, pid); // query and read only
        if (process == IntPtr.Zero) return whole;
        long pages = whole / Environment.SystemPageSize + 4096, own = 0;
        int size = (int)((pages + 1) * IntPtr.Size);
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (!QueryWorkingSet(process, buffer, size)) return whole;
            long count = Marshal.ReadIntPtr(buffer).ToInt64();
            for (int i = 1; i <= count && i <= pages; i++)
                if ((Marshal.ReadIntPtr(buffer, i * IntPtr.Size).ToInt64() & 0x100) == 0) own++; // 0x100 = shared page
            return own * Environment.SystemPageSize;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(process);
        }
    }

    static string Amount(double bytes)
    {
        double mb = bytes / 1048576;
        return mb < 1000 ? Math.Max(1, Math.Round(mb)) + " MB" : (mb / 1024).ToString("0.0") + " GB";
    }

    // Each renderer process lists the frames it hosts. Walking a frame up to its top-level frame says which tab owns it.
    async void Measure()
    {
        if (On("nomem")) total.Text = "";
        if (measuring || env == null || On("nomem") || WindowState == FormWindowState.Minimized) return;
        measuring = true;
        try
        {
            IReadOnlyList<CoreWebView2ProcessExtendedInfo> processes = await env.GetProcessExtendedInfosAsync();
            // walking each process's memory takes a while, so do it off the UI thread
            List<int> ids = new List<int>();
            ids.Add(Process.GetCurrentProcess().Id);
            foreach (CoreWebView2ProcessExtendedInfo info in processes) ids.Add(info.ProcessInfo.ProcessId);
            Dictionary<int, long> sizes = await System.Threading.Tasks.Task.Run(delegate
            {
                Dictionary<int, long> found = new Dictionary<int, long>();
                foreach (int id in ids) found[id] = Ram(id);
                return found;
            });
            if (IsDisposed || On("nomem")) return;
            Dictionary<uint, Tab> frames = new Dictionary<uint, Tab>();
            foreach (Tab t in tabs) if (Has(t)) frames[t.View.CoreWebView2.FrameId] = t;

            Dictionary<Tab, double> used = new Dictionary<Tab, double>();
            long all = sizes[ids[0]];
            foreach (CoreWebView2ProcessExtendedInfo info in processes)
            {
                long bytes;
                sizes.TryGetValue(info.ProcessInfo.ProcessId, out bytes);
                all += bytes;
                HashSet<Tab> owners = new HashSet<Tab>();
                foreach (CoreWebView2FrameInfo frame in info.AssociatedFrameInfos)
                {
                    CoreWebView2FrameInfo main = frame;
                    while (main.ParentFrameInfo != null) main = main.ParentFrameInfo;
                    Tab owner;
                    if (frames.TryGetValue(main.FrameId, out owner)) owners.Add(owner);
                }
                // tabs that share a process split its memory between them
                foreach (Tab t in owners)
                {
                    double sum;
                    used.TryGetValue(t, out sum);
                    used[t] = sum + (double)bytes / owners.Count;
                }
            }

            foreach (Tab t in tabs)
            {
                double bytes;
                string text = used.TryGetValue(t, out bytes) && bytes > 0 ? Amount(bytes) : "";
                if (t.Row.Mem == text) continue;
                t.Row.Mem = text;
                t.Row.Invalidate();
                Tip(t);
            }
            total.Text = rail ? Amount(all).Replace(" MB", "M").Replace(" GB", "G") : "Sill total: " + Amount(all);
        }
        catch (Exception) { }
        finally { measuring = false; }
    }

    void Tip(Tab t)
    {
        tips.SetToolTip(t.Row, t.Row.Text + (t.Row.Mem == "" ? "" : "  -  " + t.Row.Mem));
    }

    async void SleepIdle()
    {
        int minutes = Num("sleep", 5);
        int hours = Num("close", 0);
        foreach (Tab t in tabs.ToArray())
            if (hours > 0 && t != current && t != split && !t.Row.Pinned && !t.Row.Playing && !Awake(t.Url) && DateTime.Now - t.Left > TimeSpan.FromHours(hours)) Shut(t);
        if (minutes == 0) return;
        foreach (Tab t in tabs.ToArray())
        {
            if (t == current || t == split || t.Loading || !Has(t) || DateTime.Now - t.Left < TimeSpan.FromMinutes(minutes)) continue;
            try
            {
                CoreWebView2 core = t.View.CoreWebView2;
                if (core.IsSuspended || core.IsDocumentPlayingAudio || Awake(t.Url)) continue;
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                await core.TrySuspendAsync();
            }
            catch (Exception) { }
        }
    }

    static string ToUrl(string text)
    {
        text = text.Trim();
        if (text.Contains("://")) return text;
        string[] keys = { "yt ", "https://www.youtube.com/results?search_query=", "w ", "https://en.wikipedia.org/w/index.php?search=",
            "gh ", "https://github.com/search?q=", "r ", "https://www.reddit.com/search/?q=" };
        for (int i = 0; i < keys.Length; i += 2)
            if (text.StartsWith(keys[i])) return keys[i + 1] + Uri.EscapeDataString(text.Substring(keys[i].Length));
        if (!text.Contains(" ") && (text.Contains(".") || text.StartsWith("localhost"))) return "https://" + text;
        return Search(text);
    }

    void Open(string url)
    {
        LagLog.Note("opening a tab");
        if (env == null) return;
        Show(Add(url));
        if (url == null) address.Focus();
    }

    Tab Add(string url)
    {
        Tab t = new Tab();
        t.Url = url;
        t.View = TakeSpare();
        t.View.Dock = DockStyle.Fill;
        t.Row = new TabRow();
        if (On("compact")) t.Row.Height = Ui.S(28);
        t.Row.Pinned = url != null && pins.Contains(url);
        t.Row.Click += delegate { Show(t); };
        t.Row.Shut += delegate { BeginInvoke((Action)delegate { Shut(t); }); };
        t.Row.Options += delegate { TabMenu(t); };
        t.Row.DragMove += delegate { DragTab(t); };
        t.Row.DragEnd += delegate { BeginInvoke((Action)delegate { DropTab(t); }); };
        tabs.Add(t);
        t.Space = space;
        string place;
        if (url != null && places.TryGetValue(url, out place))
        {
            string[] at = place.Split('\t');
            if (at[0] == "Home" || Names("spaces").Contains(at[0])) t.Space = at[0];   // not a deleted one
            t.Folder = at[1];
        }
        Relist();
        stage.Controls.Add(t.View);
        t.View.KeyDown += Shortcut;
        t.View.GotFocus += delegate { address.Text = ShownText(t); };
        t.View.ZoomFactorChanged += delegate
        {
            if (secret || Host(t.Url) == "") return;
            cfg[SiteKey("zoom", Host(t.Url))] = t.View.ZoomFactor.ToString();
            WriteCfg();
        };
        t.View.Visible = false;
        Uri uri;
        if (url != null && Uri.TryCreate(url, UriKind.Absolute, out uri)) t.Row.Text = uri.Host;
        Tip(t);
        return t;
    }

    WebView2 TakeSpare()
    {
        if (spare == null || !spareReady) return new WebView2();
        WebView2 v = spare;
        spare = null;
        spareReady = false;
        try { if (v.CoreWebView2 != null && v.CoreWebView2.BrowserProcessId > 0) return v; }
        catch (Exception) { }   // its browser process has gone
        stage.Controls.Remove(v);
        v.Dispose();
        return new WebView2();
    }

    // waits a few seconds, so it never competes with the page being opened
    void MakeSpareSoon()
    {
        if (spareTimer == null)
        {
            spareTimer = new Timer();
            spareTimer.Interval = 4000;
            spareTimer.Tick += delegate { spareTimer.Stop(); MakeSpare(); };
            FormClosed += delegate { spareTimer.Dispose(); };
        }
        spareTimer.Stop();
        spareTimer.Start();
    }

    async void MakeSpare()
    {
        if (spare != null || env == null || IsDisposed) return;
        WebView2 v = spare = new WebView2();
        v.Dock = DockStyle.Fill;
        v.Visible = false;
        v.DefaultBackgroundColor = Theme.Back;
        stage.Controls.Add(v);
        CoreWebView2ControllerOptions mode = env.CreateCoreWebView2ControllerOptions();
        mode.IsInPrivateModeEnabled = secret;
        if (Get("profile") != "") mode.ProfileName = Get("profile");
        try
        {
            await v.EnsureCoreWebView2Async(env, mode);
            if (spare == v) spareReady = true;
        }
        catch (Exception)
        {
            if (spare == v) spare = null;
            if (!v.IsDisposed) { stage.Controls.Remove(v); v.Dispose(); }
        }
    }

    async void Init(Tab t)
    {
        t.Started = true;
        LagLog.Note("starting a page");
        MakeSpareSoon();
        string url = t.Url;

        t.View.DefaultBackgroundColor = Theme.Back;
        CoreWebView2ControllerOptions mode = env.CreateCoreWebView2ControllerOptions();
        mode.IsInPrivateModeEnabled = secret;
        if (Get("profile") != "") mode.ProfileName = Get("profile");
        // the spare view arrives already started
        try { if (t.View.CoreWebView2 == null) await t.View.EnsureCoreWebView2Async(env, mode); }
        catch (Exception) { t.Started = false; return; }   // closed while still starting
        if (t.View.IsDisposed) return;
        CoreWebView2 core = t.View.CoreWebView2;
        core.Profile.PreferredColorScheme = Scheme();
        Protect(core);
        AskPermissions(core);
        core.ContainsFullScreenElementChanged += delegate { SetFull(core.ContainsFullScreenElement); };
        core.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e)
        {
            CoreWebView2ProcessFailedKind kind = e.ProcessFailedKind;
            BeginInvoke((Action)delegate { Recover(t, kind); });
        };
        core.IsDocumentPlayingAudioChanged += delegate { t.Row.Playing = core.IsDocumentPlayingAudio; t.Row.Invalidate(); };
        if (Get("downloads") != "") core.Profile.DefaultDownloadFolderPath = Get("downloads");
        core.DownloadStarting += delegate(object s, CoreWebView2DownloadStartingEventArgs e)
        {
            string uri = e.DownloadOperation.Uri ?? "";
            string file = e.ResultFilePath ?? "";
            bool crx = uri.EndsWith(".crx") || file.EndsWith(".crx") || uri.IndexOf("extensionwebstorebase") >= 0 || uri.IndexOf("/service/update2/crx") >= 0;
            if (crx && StorePage(core.Source))   // any other site just gets a normal download
            {
                e.Handled = true;   // no "Download interrupted" toast for a file we are installing
                e.Cancel = true;
                Toast("Installing extension...");
                InstallFromStore(t, uri);
                return;
            }
            Track(e.DownloadOperation);
            if (!On("ask")) return;
            CoreWebView2Deferral wait = e.GetDeferral();
            BeginInvoke((Action)delegate
            {
                using (SaveFileDialog d = new SaveFileDialog())
                {
                    d.InitialDirectory = Path.GetDirectoryName(e.ResultFilePath);
                    d.FileName = Path.GetFileName(e.ResultFilePath);
                    if (d.ShowDialog(this) == DialogResult.OK) e.ResultFilePath = d.FileName;
                    else e.Cancel = true;
                }
                wait.Complete();
            });
        };
        core.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message;
            try { message = e.TryGetWebMessageAsString(); }
            catch (Exception) { return; }
            OnPageMessage(t, message, e.Source);
        };
        core.NavigationCompleted += delegate { if (t == current) frontKey = ""; };   // redraw what sits over a live scene
        core.DocumentTitleChanged += delegate
        {
            string title = core.DocumentTitle;
            t.Row.Text = string.IsNullOrEmpty(title) || title == "about:blank" ? "New tab" : title;
            if (t.Url != null && t.Row.Text != "New tab" && (marks.Contains(t.Url) || history.Contains(t.Url))) titles[t.Url] = t.Row.Text;
            Tip(t);
        };
        core.SourceChanged += delegate
        {
            if (core.Source != "about:blank") { t.Url = core.Source; t.Page = null; }
            else if (t.Own != null) { t.Page = t.Own; t.Url = null; }
            if (t.Row.Pinned != pins.Contains(t.Url)) { t.Row.Pinned = !t.Row.Pinned; Relist(); }
            t.Row.Invalidate();
            if (t == current && !address.Focused) address.Text = ShownText(t);
        };
        core.NavigationStarting += delegate
        {
            if (t == current && findBar.Visible) CloseFind();
            if (t == editTab) editTab = null;
            Busy(t, true);
        };
        core.NavigationCompleted += delegate
        {
            Busy(t, false);
            double z;
            t.View.ZoomFactor = double.TryParse(Get(SiteKey("zoom", Host(t.Url))), out z) ? z : 1;
            if (t.Scroll > 0)
            {
                int y = (int)t.Scroll;
                t.Scroll = 0;
                t.View.CoreWebView2.ExecuteScriptAsync("window.scrollTo(0," + y + ")");
            }
            if (!core.Source.StartsWith("http")) return;
            history.Remove(core.Source);
            history.Add(core.Source);
            if (history.Count > 500) history.RemoveAt(0);
            if (t.Row.Text != "New tab" && t.Row.Text != "" && !(secret && marks.Contains(core.Source))) titles[core.Source] = t.Row.Text;
            if (!address.Focused && !address.AutoCompleteCustomSource.Contains(core.Source)) address.AutoCompleteCustomSource.Add(core.Source);
            if (!secret) StoreHook(core);
            FetchLogo(core, core.Source);
        };
        core.FaviconChanged += async delegate
        {
            try
            {
                using (Stream s = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                using (MemoryStream copy = new MemoryStream())
                {
                    await s.CopyToAsync(copy);
                    copy.Position = 0;
                    using (Image img = Image.FromStream(copy)) t.Row.Icon = new Bitmap(img);
                }
            }
            catch (Exception) { t.Row.Icon = null; }
            KeepIcon(t.Url, t.Row.Icon);
            t.Row.Invalidate();
        };
        core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            if (!On("nopeek") && (Control.ModifierKeys & Keys.Shift) != 0) Peek(e.Uri);
            else Open(e.Uri);
        };
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += Block;
        if (!secret)
        {
            if (extensions == null) extensions = LoadExtensions(core.Profile);
            await extensions;
            if (!extShown) { extShown = true; RebuildExtBar(); }
        }
        if (t.View.IsDisposed) return;
        if (t.Page != null) RenderPage(t);
        else if (url != null) core.Navigate(url); else Wall(core);
    }

    void Busy(Tab t, bool loading)
    {
        t.Loading = loading;
        if (t != current) return;
        reload.Text = loading ? "\uE711" : "\uE72C";
        Arrows();
    }

    void Arrows()
    {
        bool ok = Ready();
        back.Enabled = ok && current.View.CanGoBack;
        forward.Enabled = ok && current.View.CanGoForward;
    }

    void Split()
    {
        if (split != null) split = null;
        else if (last != null) split = last;
        else { Tell("Split view", "Open or visit a second tab first."); return; }
        if (split != null && !split.Started) Init(split);
        Arrange();
    }

    void KeepAwake()
    {
        string host = current == null ? "" : Host(current.Url);
        if (host == "") return;
        cfg[SiteKey("awake", host)] = On(SiteKey("awake", host)) ? "" : "1";
        WriteCfg();
        Toast(host + (On(SiteKey("awake", host)) ? " will stay awake" : " can sleep again"));
    }

    bool restoring;   // many tabs are being added: the sidebar is rebuilt once, afterwards

    void Relist()
    {
        if (restoring) return;
        spaces.Text = slim ? space.Substring(0, 1).ToUpper() : space + "  \u25be";
        spaces.TextAlign = ContentAlignment.MiddleCenter;
        bool held = Freeze(list);
        list.SuspendLayout();
        List<Control> old = new List<Control>();
        foreach (Control c in list.Controls) if (c is Button || c is FlowLayoutPanel) old.Add(c);
        list.Controls.Clear();
        foreach (Control c in old)
        {
            if (c is FlowLayoutPanel) c.Controls.Clear();
            c.Dispose();
        }
        bool top = On("top");
        int width = top ? Ui.S(180) : slim ? Narrow - side.Padding.Horizontal : Wide - side.Padding.Horizontal;
        FlowLayoutPanel tiles = new FlowLayoutPanel();
        tiles.AutoSize = true;
        tiles.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        tiles.MaximumSize = new Size(width, 0);
        tiles.Margin = new Padding(0, 0, 0, Ui.S(6));
        List<string> folders = new List<string>();
        folders.Add("");
        foreach (Tab t in tabs)
        {
            if (t.Space != space) continue;
            t.Row.Rail = slim;
            t.Row.Tile = !slim && !top && t.Row.Pinned && t.Folder == "";
            if (t.Row.Tile)
            {
                t.Row.Size = new Size(width / 3 - Ui.S(6), Ui.S(40));
                t.Row.Margin = new Padding(0, 0, Ui.S(6), Ui.S(6));
                tiles.Controls.Add(t.Row);
            }
            else if (!folders.Contains(t.Folder)) folders.Add(t.Folder);
        }
        if (tiles.Controls.Count > 0) list.Controls.Add(tiles); else tiles.Dispose();
        foreach (string name in folders)
        {
            if (name != "" && !slim)
            {
                string folder = name;
                Button h = Plain((folded.Contains(folder) ? "\u25b8  " : "\u25be  ") + folder, width);
                h.ForeColor = Theme.Accent;
                h.Click += delegate
                {
                    if (!folded.Remove(folder)) folded.Add(folder);
                    BeginInvoke((Action)Relist);
                };
                list.Controls.Add(h);
            }
            foreach (Tab t in tabs)
                if (t.Space == space && t.Folder == name && !t.Row.Tile && (slim || !folded.Contains(name)))
                {
                    t.Row.Size = new Size(width, slim ? (On("nomem") ? Ui.S(38) : Ui.S(48)) : On("compact") ? Ui.S(32) : Ui.S(38));
                    t.Row.Margin = new Padding(0, 2, 0, 2);
                    list.Controls.Add(t.Row);
                }
        }
        Button add = PillButton.Like(Plain(slim ? "+" : "+   New tab", width));
        if (slim) add.TextAlign = ContentAlignment.MiddleCenter;
        add.ForeColor = Theme.Muted;
        if (Glass.Picture != null) SeeThrough(add);
        add.Click += delegate { BeginInvoke((Action)delegate { Open(null); }); };
        list.Controls.Add(add);
        Fit();
        list.ResumeLayout();
        Thaw(list, held);
    }

    void Remember(string key, string name)
    {
        List<string> all = Names(key);
        if (!all.Contains(name)) all.Add(name);
        cfg[key] = string.Join("|", all.ToArray());
        WriteCfg();
    }

    void GoSpace(string name)
    {
        if (name == "") return;
        if (name != "Home") Remember("spaces", name);
        space = cfg["space"] = name;
        WriteCfg();
        split = null;
        Relist();
        Tab t = tabs.FindLast(delegate(Tab x) { return x.Space == name; });
        if (t == null) Open(null); else Show(t);
    }

    // the space goes but its tabs do not: they move to Home
    void DeleteSpace(string name)
    {
        if (!Say("Delete space?", "Delete \"" + name + "\"? Its tabs move to Home, so nothing is closed.", "Delete", "Cancel")) return;
        List<string> all = Names("spaces");
        all.Remove(name);
        cfg["spaces"] = string.Join("|", all.ToArray());
        if (Get("space") == name) cfg["space"] = "Home";
        WriteCfg();
        List<Browser> windows = new List<Browser> { this };
        foreach (Form form in Application.OpenForms)
        {
            Browser window = form as Browser;
            if (window != null && window != this) windows.Add(window);
        }
        foreach (Browser window in windows)
        {
            foreach (Tab t in window.tabs) if (t.Space == name) t.Space = "Home";
            if (window.space == name) window.space = "Home";
            window.Relist();
            window.Save();
        }
    }

    void Move(Tab t, string toSpace, string folder)
    {
        t.Space = toSpace;
        t.Folder = folder;
        if (t == current && toSpace != space) GoSpace(toSpace); else Relist();
    }

    void UseProfile(string name)
    {
        if (name == Get("profile")) return;
        Save();
        leaving = true;
        cfg["profile"] = name;
        WriteCfg();
        Relaunch();
    }

    void Show(Tab t)
    {
        LagLog.Note("switching tabs");
        if (findBar.Visible) CloseFind();
        if (tabSearch.Visible) CloseTabSearch();
        if (current != null && current != t) { current.Left = DateTime.Now; last = current; CaptureScroll(current); }
        current = t;
        editTab = null;
        if (t.Space != space) { space = t.Space; Relist(); }
        if (split == t) split = null;
        Arrange();
        if (!t.Started) Init(t);
        else if (Has(t)) t.View.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        foreach (Tab x in tabs) { x.Row.Active = x == t; x.Row.Invalidate(); }
        string shown = ShownText(t);
        address.Text = address.Focused ? (t.Page != null ? shown : t.Url ?? "") : shown;
        Busy(t, t.Loading);
        if (glassTimer != null) GlassTick();
    }

    void Shut(Tab t)
    {
        LagLog.Note("closing a tab");
        int i = tabs.IndexOf(t);
        if (i < 0) return;
        if (t.Url != null) closed.Push(t.Url);
        tabs.Remove(t);
        if (split == t) split = null;
        if (last == t) last = null;
        list.Controls.Remove(t.Row);
        stage.Controls.Remove(t.View);
        tips.SetToolTip(t.Row, null);
        t.View.Dispose();
        t.Row.Dispose();
        if (t == current)
        {
            Tab next = tabs.FindLast(delegate(Tab x) { return x.Space == space; });
            if (next == null) Open(null); else Show(next);
        }
        Relist();
    }
}
