using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

partial class Browser
{
    GlyphButton star, music, menu2;
    FlowLayoutPanel tools, marksBar;
    int stripBase;
    string barShown;
    Action refill;
    string detached;
    Tab dragging;

    Browser(bool isPrivate, string url) : this(isPrivate) { detached = url; }

    Timer glide;
    Control holder;
    List<TabRow> peers;
    List<Point> slots;
    Point grip;
    bool released;

    // The held tab follows the pointer; the others ease into the slots it frees.
    void DragTab(Tab t)
    {
        if (dragging != null || t.Row.Parent == null) return;
        LagLog.Note("dragging a tab");
        dragging = t;
        released = false;
        holder = t.Row.Parent;
        Smooth(holder);
        peers = new List<TabRow>();
        slots = new List<Point>();
        foreach (Control c in holder.Controls)
        {
            Tab other = tabs.Find(delegate(Tab x) { return x.Row == c; });
            if (other == null || other.Folder != t.Folder) continue;
            peers.Add(other.Row);
            slots.Add(c.Location);
        }
        grip = t.Row.Grab;   // keep the spot that was picked up under the pointer
        holder.SuspendLayout();
        t.Row.BringToFront();
        t.Row.Cursor = Cursors.SizeAll;
        glide = new Timer();
        glide.Interval = 10;
        glide.Tick += delegate { Glide(); };
        glide.Start();
    }

    void Glide()
    {
        Tab t = dragging;
        if (t == null) return;
        if (!tabs.Contains(t) || t.Row.IsDisposed) { Settle(); return; }
        TabRow row = t.Row;
        if (!released && !row.Capture) released = true;   // the release was never reported
        if (!released)
        {
            Point at = holder.PointToClient(Cursor.Position);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (Point p in slots)
            {
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
            }
            row.Location = new Point(Math.Max(minX, Math.Min(maxX, at.X - grip.X)), Math.Max(minY, Math.Min(maxY, at.Y - grip.Y)));
            int near = 0;
            long best = long.MaxValue;
            for (int i = 0; i < slots.Count; i++)
            {
                long dx = slots[i].X - row.Left, dy = slots[i].Y - row.Top;
                if (dx * dx + dy * dy < best) { best = dx * dx + dy * dy; near = i; }
            }
            peers.Remove(row);
            peers.Insert(near, row);
        }
        bool moving = false;
        for (int i = 0; i < peers.Count; i++)
        {
            TabRow r = peers[i];
            if (r == row && !released) continue;
            int dx = slots[i].X - r.Left, dy = slots[i].Y - r.Top;
            if (dx == 0 && dy == 0) continue;
            moving = true;
            r.Location = new Point(r.Left + Ease(dx), r.Top + Ease(dy));
        }
        holder.Update();
        if (released && !moving) Settle();
    }

    static int Ease(int gap) { return On("calm") || Math.Abs(gap) <= 2 ? gap : gap / 3 + Math.Sign(gap); }

    // Keep the new order and hand the rows back to the normal layout.
    void Settle()
    {
        Tab t = dragging;
        dragging = null;
        glide.Stop();
        glide.Dispose();
        List<int> places = new List<int>();
        List<Tab> moved = new List<Tab>();
        foreach (TabRow r in peers)
        {
            Tab owner = tabs.Find(delegate(Tab x) { return x.Row == r; });
            if (owner == null) continue;
            moved.Add(owner);
            places.Add(tabs.IndexOf(owner));
        }
        places.Sort();
        for (int i = 0; i < moved.Count; i++) tabs[places[i]] = moved[i];
        if (!holder.IsDisposed) holder.ResumeLayout(false);
        if (t != null && !t.Row.IsDisposed) t.Row.Cursor = Cursors.Default;
        SavePinOrder();
        Relist();
    }

    void SavePinOrder()
    {
        List<string> order = new List<string>();
        foreach (Tab x in tabs) if (x.Url != null && pins.Contains(x.Url) && !order.Contains(x.Url)) order.Add(x.Url);
        foreach (string url in pins) if (!order.Contains(url)) order.Add(url);
        pins.Clear();
        pins.AddRange(order);
    }

    // Dropped well away from the tab strip: move the tab into its own window.
    void DropTab(Tab t)
    {
        if (dragging != t) return;
        released = true;
        if (!tabs.Contains(t)) return;
        Rectangle strip_ = side.RectangleToScreen(side.ClientRectangle);
        strip_.Inflate(Ui.S(60), Ui.S(60));
        if (!strip_.Contains(Cursor.Position) && tabs.Count > 1)
        {
            Browser window = new Browser(secret, t.Url ?? "");   // "" = a blank new tab
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(Cursor.Position.X - Ui.S(120), Math.Max(0, Cursor.Position.Y - Ui.S(20)));
            window.Show();
            Settle();
            Shut(t);
            return;
        }
    }

    // bookmark star, media button, menu side and the bookmarks bar; runs after every Place()
    void Extras()
    {
        if (star == null)
        {
            stripBase = strip.Height;
            star = new GlyphButton("\uE734");
            star.Click += delegate { Bookmark(); };
            music = new GlyphButton("\uE8D6");
            music.Click += delegate { MediaMenu(); };
            menu2 = new GlyphButton("\uE700");
            menu2.Click += delegate { ShowMenu(); };
            tools = new FlowLayoutPanel();
            tools.Dock = DockStyle.Right;
            Smooth(tools);
            Smooth(marksBar = new FlowLayoutPanel());
            tools.WrapContents = false;
            tools.Padding = new Padding(0, Ui.S(4), Ui.S(4), 0);
            tools.Controls.Add(music);
            tools.Controls.Add(menu2);
            marksBar.Dock = DockStyle.Bottom;
            marksBar.Height = Ui.S(32);
            marksBar.WrapContents = false;
            tips.SetToolTip(star, "Bookmark this page");
            tips.SetToolTip(music, "Media controls");
            Timer watch = new Timer();
            watch.Interval = 500;
            watch.Tick += delegate { Sync(); };
            watch.Start();
            FormClosed += delegate { watch.Dispose(); };
        }
        bool right = On("menuright"), top = On("top");
        int slot = (top ? 5 : 6) - (right ? 1 : 0);
        more.Visible = !right;
        menu2.Visible = right;
        star.Location = new Point(slot * Ui.S(30), Ui.S(5));
        nav.Controls.Add(star);
        nav.Width = (slot + 1) * Ui.S(30) + Ui.S(6);
        tools.Width = (right ? 2 : 1) * Ui.S(34) + Ui.S(6);
        strip.Controls.Add(tools);
        strip.Controls.Add(marksBar);
        strip.Controls.SetChildIndex(tools, strip.Controls.Count - 1);
        strip.Controls.SetChildIndex(marksBar, strip.Controls.Count - 1);
        foreach (GlyphButton b in new GlyphButton[] { star, music, menu2 }) { b.ForeColor = Theme.Ink; b.BackColor = Theme.Back; }
        DownloadButton();
        barShown = null;
        Sync();
    }

    void Sync()
    {
        if (WindowState == FormWindowState.Minimized) return;
        star.Text = current != null && current.Url != null && marks.Contains(current.Url) ? "\uE735" : "\uE734";
        int where = Num("marksat", 0);
        bool bar = (where == 1 || where == 2) && marks.Count > 0;
        string now = bar + string.Join("\n", marks.ToArray());
        if (now == barShown) return;
        barShown = now;
        List<Control> old = new List<Control>();
        foreach (Control c in marksBar.Controls) old.Add(c);
        marksBar.Controls.Clear();
        foreach (Control c in old) c.Dispose();
        marksBar.Visible = bar;
        strip.Height = stripBase + (bar ? Ui.S(32) : 0);
        for (int i = marks.Count - 1; bar && i >= 0 && i >= marks.Count - 20; i--)
        {
            string url = marks[i], name = TitleOf(url);
            Button b = Plain(name.Length > 22 ? name.Substring(0, 20) + "..." : name, Ui.S(150));
            b.ForeColor = Theme.Ink;
            b.Click += delegate { if (Ready()) current.View.CoreWebView2.Navigate(url); };
            marksBar.Controls.Add(b);
        }
    }

    // ---- home page ----
    List<string> HomeSites() { List<string> all = new List<string>(); Read("home", all); return all; }

    void AddHome(string url)
    {
        url = url.Trim();
        if (url == "") return;
        if (!url.Contains("://")) url = "https://" + url;
        List<string> all = HomeSites();
        if (!all.Contains(url)) all.Add(url);
        File.WriteAllLines(Saved("home"), all.ToArray());
        // adding the page that is open: its logo can be fetched straight away
        if (current != null && current.Url != null && IconName(current.Url) == IconName(url)) FetchLogo(current.View.CoreWebView2, current.Url);
        Toast("Added to Home. Open a new tab to see it.");
    }

    string HomeLinks()
    {
        List<string> urls = HomeSites();
        int where = Num("marksat", 0);
        if (where == 0 || where == 2)
            for (int i = marks.Count - 1; i >= 0 && urls.Count < 12; i--)
                if (!urls.Contains(marks[i])) urls.Add(marks[i]);
        string html = "";
        foreach (string url in urls)
        {
            string name = marks.Contains(url) ? TitleOf(url) : Host(url);
            if (name == "") continue;
            string icon = Get("homestyle") == "speed" || Get("homestyle") == "dashboard" ? IconData(url) : "";
            html += "<a class=link href='" + Html(url) + "' title='" + Html(name) + "'>" +
                (icon == "" ? "<span>" + Html(name.Substring(0, 1).ToUpper()) + "</span>" : "<span class=logo><img src='" + icon + "'></span>") +
                "<i>" + Html(name) + "</i></a>";
        }
        return html;
    }

    static string HomeCss()
    {
        if (On("noclock")) return "#t,#d{display:none}";
        return Num("clockpos", 0) == 1 ? "#t{position:fixed;left:32px;top:24px;font-size:56px}#d{position:fixed;left:36px;top:96px}" : "";
    }

    void HomeSettings(Action<string, string, bool> toggle, Action<string, string, string[], string[], string> choice, Action<string, Func<string>, Action> link)
    {
        link("Wallpaper Engine wallpaper", PaperName, delegate { PickPaper(); BeginInvoke(refill); });
        link("Wallpaper sound", delegate { return Get("wallmute") == "1" ? "Off" : "On"; }, delegate
        {
            cfg["wallmute"] = Get("wallmute") == "1" ? "" : "1";
            SetPaper(Get("wepaper"));   // saves and reloads open home tabs
            BeginInvoke(refill);
        });
        link("Customise wallpaper", delegate { return ""; }, delegate { CustomisePaper(); });
        link("Glass sidebar and toolbar", delegate { return Get("weglass") == "off" ? "Off" : "On"; }, delegate
        {
            cfg["weglass"] = Get("weglass") == "off" ? "" : "off";
            WriteCfg();
            BeginInvoke(refill);
        });
        link("Wallpaper fit", delegate { return Get("wallfit") == "cover" ? "Fill screen" : Get("wallfit") == "contain" ? "Whole picture" : "Auto"; }, delegate
        {
            cfg["wallfit"] = Get("wallfit") == "" ? "cover" : Get("wallfit") == "cover" ? "contain" : "";
            SetPaper(Get("wepaper"));
            glassKey = "";
            BeginInvoke(refill);
        });
        choice("Home style", "homestyle", new string[] { "Classic", "Minimal", "Speed dial", "Dashboard", "Focus" }, new string[] { "", "minimal", "speed", "dashboard", "focus" }, "");
        choice("Speed dial shows", "speedshow", new string[] { "Name and logo", "Logo only", "Name only" }, new string[] { "", "logo", "name" }, "");
        choice("Clock style", "clockface", new string[] { "Digital", "Analog", "Classic", "Ring", "Flip", "Pixel", "Stacked" },
            new string[] { "", "analog", "classic", "ring", "flip", "pixel", "stack" }, "");
        toggle("Dashboard to-do list", "notodo", true);
        toggle("Dashboard notes", "nonotes", true);
        toggle("Focus goal for today", "nogoal", true);
        toggle("Show greeting", "greet", false);
        toggle("Show search bar", "nosearch", true);
        toggle("Show shortcuts", "nolinks", true);
        toggle("Show clock and date", "noclock", true);
        choice("Clock position", "clockpos", new string[] { "Centre", "Top left" }, new string[] { "0", "1" }, "0");
        choice("Show bookmarks", "marksat", new string[] { "On Home", "Toolbar bar", "Both", "Nowhere" }, new string[] { "0", "1", "2", "3" }, "0");
        link("Add a site to Home", delegate { return ""; }, delegate { AddHome(Ask("Site address")); BeginInvoke(refill); });
        foreach (string site in HomeSites())
        {
            string url = site;
            link(Host(url), delegate { return "Remove"; }, delegate
            {
                List<string> all = HomeSites();
                all.Remove(url);
                File.WriteAllLines(Saved("home"), all.ToArray());
                BeginInvoke(refill);
            });
        }
        choice("Menu button", "menuright", new string[] { "Left", "Right" }, new string[] { "0", "1" }, "0");
        choice("Menu style", "noicons", new string[] { "Icons and names", "Names only" }, new string[] { "0", "1" }, "0");
    }

    static readonly Dictionary<string, Bitmap> glyphs = new Dictionary<string, Bitmap>();

    void MenuIcons(ContextMenuStrip m)
    {
        if (On("noicons")) return;
        string[] map = { "New tab", "\uE710", "New private", "\uE727", "Reopen", "\uE7A7", "Bookmark", "\uE734", "History", "\uE81C", "Downloads", "\uE896",
            "Extensions", "\uEA86", "Search tabs", "\uE721", "Restore", "\uE777", "Settings", "\uE713", "Page tools", "\uE90F",
            "Import", "\uE8B5", "Profiles", "\uE77B", "Update", "\uE895", "Clear", "\uE74D", "Add this", "\uE80F" };
        m.ImageScalingSize = new Size(Ui.S(16), Ui.S(16));
        foreach (ToolStripItem item in m.Items)
            for (int i = 0; i < map.Length; i += 2)
            {
                if (!(item.Text ?? "").StartsWith(map[i])) continue;
                string key = map[i + 1] + Theme.Ink.ToArgb();
                Bitmap icon;
                if (glyphs.TryGetValue(key, out icon)) { item.Image = icon; break; }
                glyphs[key] = icon = new Bitmap(Ui.S(16), Ui.S(16));
                using (Graphics g = Graphics.FromImage(icon))
                using (Font f = new Font("Segoe MDL2 Assets", Ui.S(13), GraphicsUnit.Pixel))
                using (Brush ink = new SolidBrush(Theme.Ink))
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(map[i + 1], f, ink, 0, Ui.S(1));
                }
                item.Image = icon;
                break;
            }
    }

    // ---- media ----
    async void MediaMenu()
    {
        const string find = "var m=Array.from(document.querySelectorAll('video,audio')).find(function(e){return e.currentSrc});";
        ContextMenuStrip menu = new ContextMenuStrip();
        foreach (Tab item in tabs.ToArray())
        {
            Tab t = item;
            if (!Has(t) || t.View.CoreWebView2.IsSuspended) continue;
            string state = await t.View.CoreWebView2.ExecuteScriptAsync("(function(){" + find + "return m?(m.paused?'Play':'Pause'):null})()");
            if (state == "null" || t.View.IsDisposed) continue;
            string title = t.View.CoreWebView2.DocumentTitle;
            ToolStripItemCollection sub = Item(menu.Items, title.Length > 50 ? title.Substring(0, 50) : title, null).DropDownItems;
            Item(sub, state.Trim('"'), delegate { Play(t, find + "m.paused?m.play():m.pause()"); });
            Item(sub, "Back 10 seconds", delegate { Play(t, find + "m.currentTime-=10"); });
            Item(sub, "Forward 10 seconds", delegate { Play(t, find + "m.currentTime+=10"); });
            Item(sub, "Floating video", delegate { Play(t, find + "m.requestPictureInPicture()"); });
            Item(sub, "Go to tab", delegate { Show(t); });
        }
        if (menu.Items.Count == 0) Item(menu.Items, "Nothing playing", null).Enabled = false;
        Present(menu);
    }

    // userGesture lets play and picture-in-picture work from a toolbar click
    async void Play(Tab t, string script)
    {
        if (!Has(t)) return;
        Dictionary<string, object> call = new Dictionary<string, object>();
        call["expression"] = "(function(){" + script + "})()";
        call["userGesture"] = true;
        await t.View.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Js.Write(call));
    }

    // ---- shortcuts ----
    static readonly string[] KeyNames = { "New tab", "Close tab", "Reopen tab", "Private window", "Address bar", "Bookmark page", "History",
        "Downloads", "Find in page", "Search tabs", "Hide sidebar", "Icons only", "Split view", "Reading mode", "Ad blocker" };
    static readonly Keys[] KeyDefaults = { Keys.Control | Keys.T, Keys.Control | Keys.W, Keys.Control | Keys.Shift | Keys.T, Keys.Control | Keys.Shift | Keys.N,
        Keys.Control | Keys.L, Keys.Control | Keys.Shift | Keys.D, Keys.Control | Keys.H, Keys.Control | Keys.J, Keys.Control | Keys.F, Keys.Control | Keys.P,
        Keys.Control | Keys.S, Keys.Control | Keys.Shift | Keys.M, Keys.Control | Keys.Oem5, Keys.Control | Keys.Shift | Keys.E, Keys.Control | Keys.B };

    static Keys Bound(int i) { return (Keys)Num("key:" + i, (int)KeyDefaults[i]); }

    void Shortcut(object sender, KeyEventArgs e)
    {
        Keys press = e.KeyData;
        int mine = -1;
        for (int i = 0; i < KeyNames.Length; i++)
        {
            if (Bound(i) == press) { mine = i; break; }
            if (KeyDefaults[i] == press && Bound(i) != press) mine = -2;   // old key of a moved action
        }
        if (mine == -2) return;
        KeyEventArgs mapped = new KeyEventArgs(mine >= 0 ? KeyDefaults[mine] : press);
        BasicShortcut(sender, mapped);
        e.Handled = mapped.Handled;
        e.SuppressKeyPress = mapped.SuppressKeyPress;
    }

    static string KeyText(Keys k) { return new KeysConverter().ConvertToString(k).Replace("Oem5", "\\").Replace("Oemcomma", ","); }

    void ShortcutSettings(Action<string, Func<string>, Action> link)
    {
        for (int i = 0; i < KeyNames.Length; i++)
        {
            int n = i;
            link(KeyNames[n], delegate { return KeyText(Bound(n)); }, delegate { Capture(n); });
        }
    }

    void Capture(int n)
    {
        using (Font head = new Font("Segoe UI Semibold", 11f))
        using (Card f = new Card(Ui.S(360), Ui.S(148)))
        {
            f.Text = KeyNames[n];
            f.Font = Font;
            Centre(f);
            f.Words(KeyNames[n], head, Theme.Ink, Ui.S(20), Ui.S(16), Ui.S(320), Ui.S(24));
            Label hint = f.Words("Press Ctrl or Alt with a key.\nDelete = default, Esc = cancel", Font, Theme.Ink, Ui.S(20), Ui.S(48), Ui.S(320), Ui.S(44));
            f.Choice("Cancel", DialogResult.Cancel, false, Ui.S(248), Ui.S(104), Ui.S(100)).TabStop = false;
            f.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.Handled = true; f.Close(); return; }
                if (e.KeyCode == Keys.Delete) { cfg.Remove("key:" + n); WriteCfg(); f.Close(); return; }
                if (!e.Control && !e.Alt || e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu || e.KeyCode == Keys.ShiftKey) return;
                for (int i = 0; i < KeyNames.Length; i++)
                    if (i != n && Bound(i) == e.KeyData) { hint.Text = "Already used by " + KeyNames[i]; return; }
                cfg["key:" + n] = ((int)e.KeyData).ToString();
                WriteCfg();
                f.Close();
            };
            f.ShowDialog(Asking());
        }
    }
}
