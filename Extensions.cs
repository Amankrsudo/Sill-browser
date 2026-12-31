using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

class ExtInfo
{
    public string Id, Name, Version = "", Description = "", Folder = "", Popup = "", Options = "";
    public bool Enabled;
    public string Perms = "";
    public Bitmap Icon;
}

partial class Browser
{
    static object Dig(object node, params string[] path)
    {
        foreach (string key in path)
        {
            Dictionary<string, object> map = node as Dictionary<string, object>;
            if (map == null || !map.TryGetValue(key, out node)) return null;
        }
        return node;
    }

    static object Json(string file)
    {
        try { return Js.Tree(File.ReadAllText(file)); }
        catch (Exception) { return null; }
    }

    static string Str(object node, params string[] path) { return Dig(node, path) as string ?? ""; }

    // Manifests often hold __MSG_key__ placeholders that live in _locales.
    static string Localise(string folder, object manifest, string text)
    {
        if (!text.StartsWith("__MSG_")) return text;
        string key = text.Substring(6).TrimEnd('_');
        string locale = Str(manifest, "default_locale");
        foreach (char c in locale) if (!char.IsLetterOrDigit(c) && c != '_' && c != '-') return key;
        string file = Path.Combine(folder, "_locales", locale, "messages.json");
        Dictionary<string, object> all = Json(file) as Dictionary<string, object>;
        if (all != null)
            foreach (KeyValuePair<string, object> p in all)
                if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return Str(p.Value, "message");
        return key;
    }

    static Bitmap LoadIcon(string folder, object manifest)
    {
        object icons = Dig(manifest, "icons") ?? Dig(manifest, "action", "default_icon") ?? Dig(manifest, "browser_action", "default_icon");
        string best = icons as string ?? "";
        Dictionary<string, object> map = icons as Dictionary<string, object>;
        int size = 0, n;
        if (map != null)
            foreach (KeyValuePair<string, object> p in map)
                if (int.TryParse(p.Key, out n) && n > size && n <= 128) { size = n; best = p.Value as string ?? ""; }
        best = best.TrimStart('/');
        while (best.StartsWith("./")) best = best.Substring(2);
        try
        {
            using (MemoryStream data = new MemoryStream(File.ReadAllBytes(InsideFolder(folder, best))))
            using (Image image = Image.FromStream(data)) return new Bitmap(image);
        }
        catch (Exception) { return null; }
    }

    // WebView2 gives unpacked extensions its own id, so remember which folder each id came from.
    static void NoteFolder(CoreWebView2BrowserExtension ext, string folder)
    {
        cfg["extdir:" + ext.Id] = folder;
        WriteCfg();
    }

    static string FolderOf(string folder, string name)
    {
        if (File.Exists(Path.Combine(folder, "manifest.json"))) return folder;
        foreach (string root in new string[] { Path.Combine(Dir, "store"), Path.Combine(Application.StartupPath, "extensions") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string f in Directory.GetDirectories(root))
            {
                object m = Json(Path.Combine(f, "manifest.json"));
                if (m != null && Localise(f, m, Str(m, "name")) == name) return f;
            }
        }
        return "";
    }

    CoreWebView2Profile ExtProfile()
    {
        foreach (Tab t in tabs) if (Has(t)) return t.View.CoreWebView2.Profile;
        return null;
    }

    async Task<List<ExtInfo>> ExtInfos(CoreWebView2Profile profile)
    {
        List<ExtInfo> result = new List<ExtInfo>();
        if (profile == null) return result;
        foreach (CoreWebView2BrowserExtension e in await profile.GetBrowserExtensionsAsync())
        {
            ExtInfo x = new ExtInfo();
            x.Id = e.Id;
            x.Name = string.IsNullOrEmpty(e.Name) ? e.Id : e.Name;
            x.Enabled = e.IsEnabled;
            x.Folder = Get("extdir:" + x.Id);   // settings are only read on the UI thread
            result.Add(x);
        }
        // manifests and icons come off disk, so read them in the background
        await Task.Run(delegate { foreach (ExtInfo x in result) Details(x); });
        return result;
    }

    static readonly Dictionary<string, ExtInfo> known = new Dictionary<string, ExtInfo>();

    static void Details(ExtInfo x)
    {
        x.Folder = FolderOf(x.Folder, x.Name);
        if (x.Folder == "") return;
        string manifest = Path.Combine(x.Folder, "manifest.json");
        string key = x.Folder + File.GetLastWriteTimeUtc(manifest).Ticks;
        ExtInfo old;
        lock (known) known.TryGetValue(key, out old);
        if (old == null)
        {
            old = new ExtInfo();
            object m = Json(manifest);
            old.Version = Str(m, "version");
            old.Description = Localise(x.Folder, m, Str(m, "description"));
            old.Popup = Str(m, "action", "default_popup");
            if (old.Popup == "") old.Popup = Str(m, "browser_action", "default_popup");
            old.Options = Str(m, "options_ui", "page");
            if (old.Options == "") old.Options = Str(m, "options_page");
            List<string> perms = new List<string>();
            foreach (string name in new string[] { "permissions", "host_permissions" })
            {
                object[] items = Dig(m, name) as object[];
                if (items != null) foreach (object item in items) if (item is string) perms.Add((string)item);
            }
            old.Perms = string.Join(", ", perms.ToArray());
            old.Icon = LoadIcon(x.Folder, m);
            lock (known) known[key] = old;
        }
        x.Version = old.Version;
        x.Description = old.Description;
        x.Popup = old.Popup;
        x.Options = old.Options;
        x.Perms = old.Perms;
        x.Icon = old.Icon;
    }

    static List<string> ExtPins()
    {
        return new List<string>(Get("extpin").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
    }

    void TogglePin(string id)
    {
        List<string> pins = ExtPins();
        if (!pins.Remove(id)) pins.Add(id);
        cfg["extpin"] = string.Join(",", pins.ToArray());
        WriteCfg();
        RebuildExtBar();
    }

    static Button ExtButton(Bitmap icon, string name)
    {
        Button b = Plain("", Ui.S(30));
        b.Size = new Size(Ui.S(30), Ui.S(30));
        b.Margin = new Padding(1);
        b.TextAlign = ContentAlignment.MiddleCenter;
        b.ForeColor = Theme.Ink;
        b.BackColor = Theme.Back;
        b.FlatAppearance.MouseOverBackColor = Theme.Glow;
        if (icon != null) b.Image = new Bitmap(icon, Ui.S(18), Ui.S(18));
        else b.Text = name.Substring(0, 1).ToUpper();
        return b;
    }

    List<ExtInfo> extCache = new List<ExtInfo>();
    int extRound;
    string extLook;

    async void RebuildExtBar()
    {
        LagLog.Note("redrawing the extension toolbar");
        int round = ++extRound;
        try { extCache = await ExtInfos(ExtProfile()); }
        catch (Exception) { }
        if (round != extRound || IsDisposed) return;
        // leave the buttons alone unless something visible actually changed
        string look = Get("extpin") + Theme.Back.ToArgb() + Theme.Ink.ToArgb() + secret + rail;
        foreach (ExtInfo x in extCache) look += "|" + x.Id + x.Enabled + x.Name + (x.Icon != null);
        if (look == extLook) return;
        extLook = look;
        List<Control> old = new List<Control>();
        foreach (Control c in extBar.Controls) old.Add(c);
        extBar.Controls.Clear();
        foreach (Control c in old) { tips.SetToolTip(c, null); c.Dispose(); }
        foreach (string id in ExtPins())
        {
            ExtInfo x = extCache.Find(delegate(ExtInfo i) { return i.Id == id; });
            if (x == null || !x.Enabled) continue;
            Button b = ExtButton(x.Icon, x.Name);
            b.Click += delegate { OpenExtension(x, b); };
            b.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Right) ExtMenu(x); };
            tips.SetToolTip(b, x.Name);
            extBar.Controls.Add(b);
        }
        GlyphButton puzzle = new GlyphButton("\uEA86");
        puzzle.Margin = new Padding(1);
        puzzle.Click += delegate { ExtPanel(puzzle); };
        tips.SetToolTip(puzzle, "Extensions");
        extBar.Controls.Add(puzzle);
        extBar.Visible = !secret;
        extBar.Width = extBar.Controls.Count * Ui.S(32) + Ui.S(8);
    }

    void RefreshExtNames() { RebuildExtBar(); }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    // Close on any click outside, even when Windows never reports the window losing focus.
    static void CloseOnOutsideClick(Form f, Rectangle keep)
    {
        bool wasDown = true;   // ignore the click that opened it
        Timer watch = new Timer();
        watch.Interval = 30;
        watch.Tick += delegate
        {
            bool down = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
            if (down && !wasDown && !f.IsDisposed && !f.Bounds.Contains(Cursor.Position) && !keep.Contains(Cursor.Position)) f.Close();
            wasDown = down;
        };
        f.Shown += delegate { watch.Start(); };
        f.FormClosed += delegate { watch.Dispose(); };
        f.KeyPreview = true;
        f.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) f.Close(); };
    }

    // A small borderless window under the button that closes when you click away.
    Form Flyout(Control anchor, Size size)
    {
        if (anchor.IsDisposed) anchor = extBar;   // the toolbar may have been redrawn since
        Form f = new Form();
        f.FormBorderStyle = FormBorderStyle.None;
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.Manual;
        f.BackColor = Theme.Lift;
        f.ForeColor = Theme.Ink;
        f.Font = Font;
        f.Padding = new Padding(Ui.S(6));
        f.Size = size;
        Point at = anchor.PointToScreen(new Point(0, anchor.Height + Ui.S(4)));
        Rectangle screen = Screen.FromControl(this).WorkingArea;
        f.Location = new Point(Math.Max(screen.Left, Math.Min(at.X, screen.Right - size.Width)), Math.Max(screen.Top, Math.Min(at.Y, screen.Bottom - size.Height)));
        f.Deactivate += delegate { if (f.IsHandleCreated) f.BeginInvoke((Action)delegate { if (Form.ActiveForm != f) f.Close(); }); };
        f.HandleCreated += delegate { Rounded(f.Handle); };
        CloseOnOutsideClick(f, Rectangle.Empty);
        f.FormClosed += delegate { f.Dispose(); };
        return f;
    }

    void ExtPanel(Control anchor)
    {
        Form f = Flyout(anchor, new Size(Ui.S(300), Math.Min(extCache.Count, 8) * Ui.S(36) + Ui.S(92)));
        FlowLayoutPanel rows = new FlowLayoutPanel();
        rows.Dock = DockStyle.Fill;
        rows.FlowDirection = FlowDirection.TopDown;
        rows.WrapContents = false;
        rows.AutoScroll = true;
        f.Controls.Add(rows);
        foreach (ExtInfo item in extCache)
        {
            ExtInfo x = item;
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.Size = new Size(Ui.S(268), Ui.S(34));
            row.Margin = new Padding(0, 1, 0, 1);
            Button open = Plain("  " + x.Name, Ui.S(196));
            open.AutoEllipsis = true;
            if (x.Icon != null) open.Image = new Bitmap(x.Icon, Ui.S(18), Ui.S(18));
            open.TextImageRelation = TextImageRelation.ImageBeforeText;
            open.ImageAlign = ContentAlignment.MiddleLeft;
            open.Enabled = x.Enabled;
            open.Click += delegate { f.Close(); OpenExtension(x, anchor); };
            Button pin = Plain(ExtPins().Contains(x.Id) ? "\uE77A" : "\uE718", Ui.S(30));
            pin.Font = new Font("Segoe MDL2 Assets", 10);
            pin.Click += delegate { TogglePin(x.Id); pin.Text = ExtPins().Contains(x.Id) ? "\uE77A" : "\uE718"; if (!f.IsDisposed) f.Activate(); };
            Button more = Plain("\u22EF", Ui.S(30));
            more.Click += delegate { f.Close(); ExtMenu(x); };
            row.Controls.AddRange(new Control[] { open, pin, more });
            rows.Controls.Add(row);
        }
        Button manage = Plain("Manage extensions", Ui.S(268));
        manage.Click += delegate { f.Close(); OpenPage("extensions"); };
        Button store = Plain("Get more from the Chrome Web Store", Ui.S(268));
        store.Click += delegate { f.Close(); Open("https://chromewebstore.google.com/"); };
        rows.Controls.Add(manage);
        rows.Controls.Add(store);
        f.Show(this);
    }

    void ExtMenu(ExtInfo x)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        Item(m.Items, ExtPins().Contains(x.Id) ? "Unpin" : "Pin to toolbar", delegate { TogglePin(x.Id); });
        if (x.Options != "") Item(m.Items, "Options", delegate { Open("chrome-extension://" + x.Id + "/" + x.Options.TrimStart('/')); });
        Item(m.Items, "Manage extensions", delegate { OpenPage("extensions"); });
        Item(m.Items, "Remove", delegate { ExtensionAction(current, "extremove", x.Id); });
        Present(m);
    }

    async void OpenExtension(ExtInfo x, Control anchor)
    {
        string page = x.Popup != "" ? x.Popup : x.Options;
        if (page == "") { Toast(x.Name + " has no popup. It works in the background."); return; }
        Form f = Flyout(anchor, new Size(Ui.S(380), Ui.S(520)));
        WebView2 view = new WebView2();
        view.Dock = DockStyle.Fill;
        f.Controls.Add(view);
        f.Show(this);
        CoreWebView2ControllerOptions mode = env.CreateCoreWebView2ControllerOptions();
        if (Get("profile") != "") mode.ProfileName = Get("profile");
        try { await view.EnsureCoreWebView2Async(env, mode); }
        catch (Exception) { return; }   // closed while still starting
        if (view.IsDisposed) return;
        CoreWebView2 core = view.CoreWebView2;
        core.WindowCloseRequested += delegate { f.Close(); };
        core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; Open(e.Uri); };
        core.NavigationCompleted += async delegate
        {
            if (view.IsDisposed) return;
            string size = await core.ExecuteScriptAsync("[document.body.scrollWidth,document.body.scrollHeight]");
            object[] wh = Js.Tree(size) as object[];
            if (wh == null || f.IsDisposed) return;
            f.ClientSize = new Size(Math.Max(Ui.S(260), Math.Min(Ui.S(Convert.ToInt32(wh[0])) + Ui.S(12), Ui.S(800))), Math.Max(Ui.S(160), Math.Min(Ui.S(Convert.ToInt32(wh[1])) + Ui.S(12), Ui.S(600))));
        };
        core.Navigate("chrome-extension://" + x.Id + "/" + page.TrimStart('/'));
    }

    static string IconTag(ExtInfo x)
    {
        if (x.Icon == null) return Html(x.Name.Substring(0, 1).ToUpper());
        using (MemoryStream data = new MemoryStream())
        {
            x.Icon.Save(data, System.Drawing.Imaging.ImageFormat.Png);
            return "<img style='width:100%;height:100%;object-fit:contain' src='data:image/png;base64," + Convert.ToBase64String(data.ToArray()) + "'>";
        }
    }

    async void RenderExtensions(Tab t)
    {
        if (!Has(t)) return;
        List<ExtInfo> list = new List<ExtInfo>();
        try { list = await ExtInfos(t.View.CoreWebView2.Profile); }
        catch (Exception ex) { extNotice = "Could not read extensions: " + ex.Message; }
        if (!Has(t)) return;
        string body = extNotice == "" ? "" : "<div class=notice>" + Html(extNotice) + "</div>";
        body += "<div class=store><b>Add an extension</b><div class=bar><input class=q id=store placeholder='Paste a Web Store link or extension ID' autocomplete=off>" +
            "<button data-act=extstore>Install</button><button data-act=extunpacked>Load folder</button></div>" +
            "<div class=hint><a data-act=open data-val='https://chromewebstore.google.com/'>Chrome Web Store</a>  \u00b7  " +
            "<a data-act=open data-val='https://microsoftedge.microsoft.com/addons'>Edge Add-ons</a></div></div><h2>Installed (" + list.Count + ")</h2><div class=cards>";
        foreach (ExtInfo x in list)
        {
            string id = Html(x.Id);
            body += "<div class=card><div class=top><div class=ic>" + IconTag(x) + "</div><div class=meta><b>" + Html(x.Name) + "<em>" + Html(x.Version) +
                "</em></b><span class=desc>" + Html(x.Description) + "</span></div></div>" +
                (x.Perms == "" ? "" : "<details class=sub><summary>Permissions</summary>" + Html(x.Perms) + "</details>") +
                "<div class=foot><button data-act=extpin data-val='" + id + "'>" + (ExtPins().Contains(x.Id) ? "Unpin" : "Pin") + "</button>" +
                "<button data-act=extremove data-val='" + id + "'>Remove</button><span style='flex:1'></span>" +
                "<span class='sw " + (x.Enabled ? "on" : "") + "' data-act=exttoggle data-val='" + id + "'></span></div></div>";
        }
        t.View.CoreWebView2.NavigateToString(PageHtml("extensions", body + "</div>"));
    }

    async void ExtensionAction(Tab t, string act, string arg)
    {
        CoreWebView2Profile profile = ExtProfile();
        if (profile == null) return;
        extNotice = "";
        try
        {
            if (act == "extpin") TogglePin(arg);
            else if (act == "extdev") { cfg["extdev"] = On("extdev") ? "" : "1"; WriteCfg(); }
            else if (act == "extstore") await InstallFromStore(t, arg);
            else if (act == "extunpacked")
            {
                string folder = Folders.Pick(this, "", "Pick the folder that has manifest.json in it");
                if (folder != null) NoteFolder(await profile.AddBrowserExtensionAsync(folder), folder);
            }
            else
                foreach (CoreWebView2BrowserExtension ext in await profile.GetBrowserExtensionsAsync())
                {
                    if (ext.Id != arg) continue;
                    if (act == "exttoggle") await ext.EnableAsync(!ext.IsEnabled);
                    else if (act == "extremove" && Say("Remove extension?", "Remove " + ext.Name + "?", "Remove", "Cancel"))
                    {
                        await ext.RemoveAsync();
                        if (ExtPins().Contains(arg)) TogglePin(arg);
                    }
                    break;
                }
        }
        catch (Exception ex) { extNotice = "Extension error: " + ex.Message; }
        RebuildExtBar();
        if (t != null && t.Page == "extensions") RenderExtensions(t);
    }
}
