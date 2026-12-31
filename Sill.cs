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

partial class Browser : Form
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr h, string app, string ids);
    [DllImport("psapi.dll")]
    static extern bool QueryWorkingSet(IntPtr process, IntPtr buffer, int size);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static readonly int Wide = Ui.S(176), Narrow = Ui.S(52);
    const string Version = "1";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h, int message, IntPtr w, string l);

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sill");
    static readonly string[] Engines = { "Google", "https://www.google.com/search?q=", "DuckDuckGo", "https://duckduckgo.com/?q=",
        "Brave", "https://search.brave.com/search?q=", "Bing", "https://www.bing.com/search?q=" };
    static readonly HashSet<string> blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static CoreWebView2Environment env;
    static Task extensions;
    static int engine;

    readonly bool secret;
    readonly Panel side = new Panel(), stage = new Panel(), box = new Panel(), nav = new Panel(), strip = new Panel();
    readonly Panel findBar = new Panel();
    readonly TextBox findBox = new TextBox();
    readonly Label findCount = new Label(), findClose = new Label();
    readonly Label total = new Label();
    readonly ToolTip tips = new ToolTip();
    readonly TextBox address = new TextBox();
    readonly FlowLayoutPanel list = new FlowLayoutPanel();
    readonly List<Tab> tabs = new List<Tab>();
    readonly List<string> pins = new List<string>(), marks = new List<string>(), history = new List<string>();
    readonly Dictionary<string, string> titles = new Dictionary<string, string>();
    readonly Stack<string> closed = new Stack<string>();
    static readonly Font Tiny = new Font("Segoe UI", 8f);
    readonly List<Download> downloads = new List<Download>();
    string extNotice = "";
    readonly Panel tabSearch = new Panel();
    readonly TextBox tabSearchBox = new TextBox();
    readonly ListBox tabList = new ListBox();
    readonly FlowLayoutPanel extBar = new FlowLayoutPanel();
    readonly Dictionary<string, string> extNames = new Dictionary<string, string>();
    GlyphButton back, forward, reload, fold, plus, more;
    bool rail, measuring;
    Tab current;
    bool blocking = true;

    [STAThread]
    static void Main(string[] args)
    {
        Ui.S(0);   // turns DPI awareness on before any window exists
        Application.EnableVisualStyles();
        Application.SetDefaultFont(new Font("Microsoft Sans Serif", 8.25f));   // the font Sill was laid out with
        List<string> links = LinksFrom(args);
        if (!Launch.Start(links)) return;
        KeepRegistration();
        Directory.CreateDirectory(Dir);
        bool fresh = !File.Exists(Saved("settings")) && !File.Exists(Saved("history"));
        List<string> lines = new List<string>();
        Read("settings", lines);
        foreach (string line in lines)
        {
            int i = line.IndexOf('=');
            if (i > 0) cfg[line.Substring(0, i)] = line.Substring(i + 1);
        }
        Browser window = new Browser(false);
        window.waiting.AddRange(links);
        window.firstRun = fresh;
        Application.Run(window);
    }

    Browser(bool isPrivate)
    {
        secret = isPrivate;
        Text = Title();
        Size = new Size(Ui.S(1240), Ui.S(800));
        Font = new Font("Segoe UI Variable Text", 9.5f);
        if (Font.Name != "Segoe UI Variable Text") Font = new Font("Segoe UI", 9.5f);
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (Exception) { }
        KeyPreview = true;

        side.Dock = DockStyle.Left;
        side.Width = Wide;
        side.Padding = new Padding(Ui.S(8), Ui.S(4), Ui.S(8), Ui.S(4));

        nav.Dock = DockStyle.Top;
        nav.Height = Ui.S(38);
        back = Glyph("\uE72B", delegate { if (Ready() && current.View.CanGoBack) current.View.GoBack(); });
        forward = Glyph("\uE72A", delegate { if (Ready() && current.View.CanGoForward) current.View.GoForward(); });
        reload = Glyph("\uE72C", delegate { ReloadPage(); });
        fold = Glyph("\uE700", delegate { ToggleRail(); });
        plus = Glyph("\uE710", delegate { Open(null); });
        more = Glyph("\uE712", delegate { ShowMenu(); });
        tips.SetToolTip(fold, "Icons only  (Ctrl+Shift+M)");
        tips.SetToolTip(back, "Back");
        tips.SetToolTip(forward, "Forward");
        tips.SetToolTip(reload, "Reload / stop page");
        tips.SetToolTip(plus, "New tab  (Ctrl+T)");
        tips.SetToolTip(more, "Menu");

        box.Dock = DockStyle.Top;
        box.Height = Ui.S(44);
        box.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Round(g, Theme.Lift, new Rectangle(0, Ui.S(3), box.Width - 1, Ui.S(34)), Ui.S(34));
            Frame(g, address.Focused ? Theme.Accent : Theme.Line, new Rectangle(0, Ui.S(3), box.Width - 2, Ui.S(33)), Ui.S(33));
            using (Pen hair = new Pen(Theme.Line)) g.DrawLine(hair, Ui.S(6), box.Height - 1, box.Width - Ui.S(6), box.Height - 1);
        };
        address.BorderStyle = BorderStyle.None;
        address.Font = new Font(Font.FontFamily, 10.5f);
        address.SetBounds(Ui.S(14), Ui.S(12), Ui.S(200), Ui.S(22));
        address.HandleCreated += delegate { SendMessage(address.Handle, 0x1501, (IntPtr)1, "Search or enter address"); };
        WireSuggestions();   // Sill draws its own list
        address.Enter += delegate
        {
            if (current != null) address.Text = current.Url ?? "";
            BeginInvoke((Action)address.SelectAll);
        };
        address.Leave += delegate { if (current != null) address.Text = ShownText(current); };
        address.GotFocus += delegate { box.Invalidate(); };
        address.LostFocus += delegate { box.Invalidate(); };
        address.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter || !Ready()) return;
            e.SuppressKeyPress = true;
            if (address.Text.StartsWith(">")) { Command(address.Text.Substring(1).Trim().ToLower()); return; }
            try { current.View.CoreWebView2.Navigate(ToUrl(address.Text)); }
            catch (ArgumentException) { current.View.CoreWebView2.Navigate(Search(address.Text)); }
            current.View.Focus();
        };
        box.Controls.Add(address);

        list.Dock = DockStyle.Fill;
        list.FlowDirection = FlowDirection.TopDown;
        list.WrapContents = false;
        list.AutoScroll = true;

        side.Controls.Add(list);
        spaces.Dock = DockStyle.Top;
        spaces.Height = Ui.S(28);
        spaces.FlatStyle = FlatStyle.Flat;
        spaces.FlatAppearance.BorderSize = 0;
        spaces.UseMnemonic = false;
        spaces.Click += delegate { SpaceMenu(); };
        side.Controls.Add(spaces);
        box.Resize += delegate { address.SetBounds(Ui.S(14), (box.Height - address.Height) / 2, box.Width - Ui.S(28), address.Height); box.Invalidate(); };
        extBar.Dock = DockStyle.Top;
        extBar.Height = Ui.S(40);
        extBar.Padding = new Padding(Ui.S(6), Ui.S(4), Ui.S(4), Ui.S(4));
        extBar.WrapContents = true;
        extBar.Visible = false;
        side.Controls.Add(box);
        side.Controls.Add(extBar);
        side.Controls.Add(nav);
        total.Dock = DockStyle.Bottom;
        total.Height = Ui.S(20);
        total.Font = new Font("Segoe UI", 7.5f);
        total.TextAlign = ContentAlignment.MiddleCenter;
        side.Controls.Add(total);
        list.Resize += delegate { Fit(); };
        strip.Dock = DockStyle.Top;
        strip.Height = Ui.S(42);
        strip.Padding = new Padding(Ui.S(8), 0, 0, 2);
        strip.Visible = false;
        stage.Dock = DockStyle.Fill;
        ResizeBegin += delegate { LagLog.Note("moving or resizing the window"); };
        address.TextChanged += delegate { if (address.Focused) LagLog.Note("typing in the address bar"); };
        Smooth(list);
        Smooth(side);
        Smooth(strip);
        Smooth(nav);
        Smooth(extBar);
        stage.LocationChanged += delegate { RoundStage(); };
        Shown += delegate { RoundStage(); };
        stage.Resize += delegate
        {
            RoundStage();
            if (full || stage.Width < Ui.S(30) || stage.Height < Ui.S(30)) return;
            PlaceFind();
        };
        Padding = new Padding(0, Ui.S(6), Ui.S(6), Ui.S(6));
        BuildFind();
        BuildTabSearch();
        Controls.Add(stage);
        Controls.Add(side);
        Controls.Add(strip);

        KeyDown += Shortcut;
        Load += Start;
        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (On("confirm") && e.CloseReason == CloseReason.UserClosing && tabs.Count > 1 &&
                !Say("Close Sill?", "Close " + tabs.Count + " tabs?", "Close", "Cancel")) e.Cancel = true;
            else if (!leaving) Save();
        };
    }

    string Title() { return (secret ? "Sill (private)" : "Sill") + (blocking ? "" : " - ad blocker off"); }

    readonly Panel gap = new Panel();
    bool peeked;
    bool slim { get { return rail && !peeked; } }

    static readonly Dictionary<string, string> cfg = new Dictionary<string, string>();
    static readonly Color[] Accents = { Color.SeaGreen, Color.RoyalBlue, Color.MediumOrchid, Color.DarkOrange, Color.Crimson,
        Color.FromArgb(0, 150, 136), Color.FromArgb(225, 80, 135), Color.FromArgb(99, 102, 241), Color.FromArgb(196, 138, 12) };
    static readonly string[] AccentNames = { "Green", "Blue", "Purple", "Orange", "Red", "Teal", "Pink", "Indigo", "Gold" };
    // Midnight, Forest, Plum, Mocha, Slate: theme values 3 and up
    static readonly Color[] Tints = { Color.FromArgb(14, 20, 38), Color.FromArgb(14, 28, 22), Color.FromArgb(30, 17, 36), Color.FromArgb(33, 25, 21), Color.FromArgb(25, 31, 40) };

    static string Get(string key) { string v; return cfg.TryGetValue(key, out v) ? v : ""; }
    internal static bool On(string key) { return Get(key) == "1"; }
    static int Num(string key, int other) { int n; return int.TryParse(Get(key), out n) ? n : other; }

    bool full, wasSide, wasStrip;
    FormWindowState wasState;
    Padding wasPadding;
    static bool restarting;

    DateTime since;
    bool extShown;

    // ---------- saving while browsing, so a crash loses seconds and not the whole session ----------

    bool loaded;   // nothing is written until the saved files have been read
    readonly Dictionary<string, string> written = new Dictionary<string, string>();

    static bool Has(Tab t) { return t != null && !t.View.IsDisposed && t.View.CoreWebView2 != null; }
    bool Ready() { return Has(current); }
    static string Search(string text) { return Engines[engine * 2 + 1] + Uri.EscapeDataString(text); }

    // one web view is started ahead of time, so the next new tab does not wait for one
    WebView2 spare;
    bool spareReady;
    Timer spareTimer;

    Tab split, last;

    static string Host(string url) { Uri u; return url != null && Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Host : ""; }

    // a private window keeps its choices to itself and forgets them when it closes
    readonly Dictionary<string, bool> privateAds = new Dictionary<string, bool>();

    static bool Awake(string url) { return Host(url) != "" && On(SiteKey("awake", Host(url))); }

    void Mute() { if (Ready()) current.View.CoreWebView2.IsMuted = !current.View.CoreWebView2.IsMuted; }

    readonly Button spaces = new SoftButton();
    readonly Dictionary<string, string> places = new Dictionary<string, string>();
    readonly HashSet<string> folded = new HashSet<string>();
    string space = Get("space") == "" ? "Home" : Get("space");
    bool leaving;

    void Reopen() { if (closed.Count > 0) Open(closed.Pop()); }

    const string ClearFindScript = "(function(){if(window.CSS&&CSS.highlights){CSS.highlights.delete('sill-find');CSS.highlights.delete('sill-find-cur');}window.__sillFind=null;return 'ok';})()";
}
