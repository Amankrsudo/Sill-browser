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
    static void Rounded(IntPtr handle)
    {
        int round = 2;
        DwmSetWindowAttribute(handle, 33, ref round, 4);
    }

    public static void Round(Graphics g, Color color, Rectangle r) { Round(g, color, r, Ui.S(18)); }
    public static void Round(Graphics g, Color color, Rectangle r, int d)
    {
        using (GraphicsPath p = Theme.Shape(r, d))
        using (Brush b = new SolidBrush(color))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPath(b, p);
        }
    }
    public static void Frame(Graphics g, Color color, Rectangle r, int d)
    {
        using (GraphicsPath p = Theme.Shape(r, d))
        using (Pen pen = new Pen(color, 1))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawPath(pen, p);
        }
    }

    GlyphButton Glyph(string icon, EventHandler click)
    {
        GlyphButton b = new GlyphButton(icon);
        b.Click += click;
        nav.Controls.Add(b);
        return b;
    }

    // In icons-only mode the buttons and address bar move to a strip across the top, like Brave.
    void Place()
    {
        bool top = On("top");
        foreach (Control c in new Control[] { nav, box, extBar })
        {
            side.Controls.Remove(c);
            strip.Controls.Remove(c);
        }
        // Toolbar across the top, like Brave: buttons, address bar, then pinned extensions on the right.
        box.Dock = DockStyle.Fill;
        nav.Dock = DockStyle.Left;
        extBar.Dock = DockStyle.Right;
        extBar.WrapContents = false;
        extBar.Padding = new Padding(Ui.S(4), Ui.S(4), 2, 0);
        strip.Controls.Add(box);
        strip.Controls.Add(extBar);
        strip.Controls.Add(nav);
        nav.Width = top ? Ui.S(156) : Ui.S(186);
        nav.Height = Ui.S(40);
        strip.Visible = true;

        GlyphButton[] order = { fold, back, forward, reload, plus, more };
        for (int i = 0; i < order.Length; i++)
            order[i].Location = new Point((top ? i - 1 : i) * Ui.S(30), Ui.S(5));
        fold.Visible = !top;
        Extras();
    }

    void Expand(bool on)
    {
        if (on == peeked) return;
        LagLog.Note("hovering the sidebar");
        peeked = on;
        SuspendLayout();
        if (on)
        {
            DockStyle edge = side.Dock;
            gap.Width = side.Width;
            gap.Dock = edge;
            side.Dock = DockStyle.None;
            side.BringToFront();
            Controls.Add(gap);
            Controls.SetChildIndex(gap, Controls.IndexOf(strip));
            int y = strip.Bottom;
            side.SetBounds(edge == DockStyle.Right ? ClientSize.Width - Padding.Right - Wide : 0, y, Wide, ClientSize.Height - y - Padding.Bottom);
        }
        else
        {
            side.Dock = gap.Dock;
            Controls.Remove(gap);
            Controls.SetChildIndex(side, Controls.GetChildIndex(stage));   // docked again, behind the web area
            side.Width = Narrow;
        }
        ResumeLayout();
        Relist();
        Fit();
    }

    void ToggleRail()
    {
        if (On("top")) return;
        cfg["rail"] = On("rail") ? "" : "1";
        Apply();
    }

    // Sizes the sidebar rows to the space there is, so nothing ever scrolls sideways.
    void Fit()
    {
        bool top = On("top");
        int need = 0;
        foreach (Control c in list.Controls) need += c.Height + c.Margin.Vertical;
        int scroll = !top && need > list.Height ? SystemInformation.VerticalScrollBarWidth : 0;
        if (!top)
        {
            int target = slim ? Narrow + scroll : Wide;
            if (side.Width != target) side.Width = target;
        }
        int width = top ? Ui.S(180) : slim ? Narrow - side.Padding.Horizontal : Wide - side.Padding.Horizontal - scroll;
        foreach (Control c in list.Controls)
        {
            TabRow row = c as TabRow;
            if (c is FlowLayoutPanel)
            {
                c.MaximumSize = new Size(width, 0);
                foreach (Control tile in c.Controls) tile.Width = width / 3 - Ui.S(6);
            }
            else if (row == null || !row.Rail) c.Width = width;
        }
    }

    void Paintwork()
    {
        BackColor = side.BackColor = list.BackColor = nav.BackColor = box.BackColor = stage.BackColor = strip.BackColor = Theme.Back;
        RoundStage();
        total.ForeColor = Theme.Muted;
        extBar.BackColor = Theme.Back;
        SetWindowTheme(list.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
        address.BackColor = Theme.Lift;
        address.ForeColor = Theme.Ink;
        findBar.BackColor = findBox.BackColor = Theme.Lift;
        findBox.ForeColor = Theme.Ink;
        findCount.ForeColor = findClose.ForeColor = Theme.Muted;
        findBar.Invalidate();
        tabSearch.BackColor = tabList.BackColor = tabSearchBox.BackColor = Theme.Lift;
        tabSearchBox.ForeColor = tabList.ForeColor = Theme.Ink;
        tabSearch.Invalidate();
        tabList.Invalidate();
        foreach (Control c in nav.Controls) { c.ForeColor = Theme.Ink; c.Invalidate(); }
        spaces.ForeColor = Theme.Accent;
        spaces.FlatAppearance.MouseOverBackColor = Theme.Glow;
        spaces.FlatAppearance.MouseDownBackColor = Theme.Soft;
        int on = Theme.Dark ? 1 : 0;
        DwmSetWindowAttribute(Handle, 20, ref on, 4);
        Color bar = Theme.Back;
        int caption = bar.R | (bar.G << 8) | (bar.B << 16);
        DwmSetWindowAttribute(Handle, 35, ref caption, 4);
        ToolStripManager.Renderer = new MenuPaint();
        DressTips();
        StartGlass();
        StartLive();
        foreach (Tab t in tabs)
        {
            if (Has(t)) t.View.CoreWebView2.Profile.PreferredColorScheme = Scheme();
            t.Row.Invalidate();
        }
        Invalidate(true);
    }

    static CoreWebView2PreferredColorScheme Scheme()
    {
        return Theme.Dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
    }

    void Apply()
    {
        Expand(false);
        Theme.Dark = !On("light");
        Theme.Black = Get("light") == "2";
        int tint = Num("light", 0) - 3;
        Theme.Tint = tint >= 0 && tint < Tints.Length ? Tints[tint] : Color.Empty;
        LagLog.Enabled = !On("nolag");
        Theme.HideClose = On("noclose");
        Theme.Accent = Accents[Num("accent", 0) % Accents.Length];
        engine = Num("engine", 0) % (Engines.Length / 2);
        side.Dock = On("right") ? DockStyle.Right : DockStyle.Left;
        side.Visible = !On("autohide");
        bool top = On("top");
        if (top) { side.Dock = DockStyle.Top; side.Height = Ui.S(128); side.Visible = true; }
        rail = On("rail") && !top;
        if (!top) side.Width = rail ? Narrow : Wide;
        Place();
        list.FlowDirection = top ? FlowDirection.LeftToRight : FlowDirection.TopDown;
        Relist();
        foreach (Tab t in tabs)
        {
            if (On("nomem")) t.Row.Mem = "";
            if (Has(t) && Get("downloads") != "") t.View.CoreWebView2.Profile.DefaultDownloadFolderPath = Get("downloads");
            if (Has(t)) Protect(t.View.CoreWebView2);
        }
        total.Visible = !On("nomem");
        Paintwork();
        RebuildExtBar();
        WriteCfg();
    }

    // Whole monitor for videos (and F11): hide the chrome and the window frame, then put it all back.
    void SetFull(bool on)
    {
        if (on == full) return;
        if (on)
        {
            Expand(false);
            wasSide = side.Visible;
            wasStrip = strip.Visible;
            wasState = WindowState;
            wasPadding = Padding;
        }
        full = on;
        SuspendLayout();
        side.Visible = !on && wasSide;
        strip.Visible = !on && wasStrip;
        Padding = on ? new Padding(0) : wasPadding;
        WindowState = FormWindowState.Normal;   // needed so Maximized covers the taskbar
        FormBorderStyle = on ? FormBorderStyle.None : FormBorderStyle.Sizable;
        WindowState = on ? FormWindowState.Maximized : wasState;
        ResumeLayout();
        stage.Region = null;
        if (!on) { stage.Width--; stage.Width++; }   // redraws the rounded corners
    }

    static void Smooth(Control c)
    {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(c, true, null);
    }

    void Hover()
    {
        if (full || dragging != null) return;
        bool inside = rail && !On("nohover") && ActiveForm == this && side.Visible && side.Bounds.Contains(PointToClient(Cursor.Position));
        if (inside == peeked) since = DateTime.MinValue;
        else if (since == DateTime.MinValue) since = DateTime.Now;
        else if ((DateTime.Now - since).TotalMilliseconds >= (inside ? 80 : 300))
        {
            since = DateTime.MinValue;
            bool held = Freeze(side);
            Expand(inside);
            Thaw(side, held);
        }
        if (!On("autohide") || On("top") || ActiveForm != this) return;
        Point p = PointToClient(Cursor.Position);
        int fromEdge = On("right") ? ClientSize.Width - p.X : p.X;
        if (p.Y < 0 || p.Y > ClientSize.Height) return;
        if (fromEdge >= 0 && fromEdge < Ui.S(8)) side.Visible = true;
        else if (fromEdge > side.Width && !address.Focused) side.Visible = false;
    }

    async void Peek(string url)
    {
        Form f = new Form();
        f.Text = "Peek - Esc to close";
        f.Size = new Size(Width * 3 / 4, Height * 4 / 5);
        f.StartPosition = FormStartPosition.CenterParent;
        f.ShowInTaskbar = false;
        WebView2 v = new WebView2();
        v.Dock = DockStyle.Fill;
        Panel top = new Panel();
        top.Dock = DockStyle.Top;
        top.Height = Ui.S(44);
        Button open = Plain("Open as tab", Ui.S(128));
        open.Height = Ui.S(32);
        open.Location = new Point(Ui.S(8), Ui.S(6));
        open.TextAlign = ContentAlignment.MiddleCenter;
        open.BackColor = Theme.Lift;
        open.ForeColor = Theme.Ink;
        top.Controls.Add(open);
        open.Click += delegate { f.Close(); Open(url); };
        v.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) f.BeginInvoke((Action)f.Close); };
        f.Controls.Add(v);
        f.Controls.Add(top);
        f.BackColor = top.BackColor = Theme.Back;
        f.Shown += delegate { Dress(f); };
        f.FormClosed += delegate { f.Dispose(); };
        f.Show(this);
        CoreWebView2ControllerOptions mode = env.CreateCoreWebView2ControllerOptions();
        mode.IsInPrivateModeEnabled = secret;
        if (Get("profile") != "") mode.ProfileName = Get("profile");
        try { await v.EnsureCoreWebView2Async(env, mode); }
        catch (Exception) { return; }   // closed while still starting
        if (v.IsDisposed) return;
        AskPermissions(v.CoreWebView2);   // the same permission rules as a tab
        v.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        v.CoreWebView2.WebResourceRequested += Block;
        v.CoreWebView2.Navigate(url);
    }

    void Arrange()
    {
        foreach (Tab x in tabs)
        {
            x.View.Visible = x == current || x == split;
            x.View.Dock = x == split ? DockStyle.Right : DockStyle.Fill;
        }
        if (split != null) { split.View.Width = stage.Width / 2; split.View.SendToBack(); }
        current.View.BringToFront();
        if (findBar.Visible) findBar.BringToFront();
        if (tabSearch.Visible) tabSearch.BringToFront();
    }
}
