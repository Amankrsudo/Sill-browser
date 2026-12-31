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
    static List<string> Names(string key)
    {
        return new List<string>(Get(key).Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
    }

    static string Pretty(string url)
    {
        string host = Host(url);
        return host == "" ? url ?? "" : host.StartsWith("www.") ? host.Substring(4) : host;
    }

    static Button Plain(string text, int width)
    {
        SoftButton b = new SoftButton();
        b.Text = text;
        b.Size = new Size(width, Ui.S(30));
        b.Margin = new Padding(0, 1, 0, 1); // the default side margins caused the scrollbar along the bottom
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.TextAlign = ContentAlignment.MiddleLeft;
        b.UseMnemonic = false;
        b.TabStop = false;
        b.Cursor = Cursors.Hand;
        b.FlatAppearance.MouseOverBackColor = Theme.Glow;
        b.FlatAppearance.MouseDownBackColor = Theme.Soft;
        return b;
    }

    void SpaceMenu()
    {
        ContextMenuStrip m = new ContextMenuStrip();
        List<string> all = Names("spaces");
        all.Insert(0, "Home");
        foreach (string name in all)
        {
            string chosen = name;
            ToolStripMenuItem item = Item(m.Items, name, null);
            item.Checked = name == space;
            if (name != "Home") item.ShortcutKeyDisplayString = "\u2715";   // Home cannot be deleted
            item.Click += delegate
            {
                Point at = m.PointToClient(Cursor.Position);
                if (chosen != "Home" && item.Bounds.Contains(at) && at.X >= item.Bounds.Right - Ui.S(56))
                    BeginInvoke((Action)delegate { DeleteSpace(chosen); });   // once the menu has gone
                else GoSpace(chosen);
            };
        }
        Item(m.Items, "New space...", delegate { GoSpace(Ask("Space name")); });
        Present(m);
    }

    void TabMenu(Tab t)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        ToolStripItemCollection groups = Item(m.Items, "Move to group / folder", null).DropDownItems;
        List<string> seen = new List<string>();
        foreach (Tab x in tabs)
            if (x.Folder != "" && x.Space == t.Space && !seen.Contains(x.Folder)) seen.Add(x.Folder);
        foreach (string name in seen) Item(groups, name, delegate { Move(t, t.Space, name); });
        Item(groups, "New group...", delegate
        {
            string name = Ask("Group name");
            if (name != "") Move(t, t.Space, name);
        });
        Item(groups, "None", delegate { Move(t, t.Space, ""); });
        ToolStripItemCollection move = Item(m.Items, "Move to space", null).DropDownItems;
        List<string> all = Names("spaces");
        all.Insert(0, "Home");
        foreach (string name in all) Item(move, name, delegate { Move(t, name, ""); });
        if (t.Url != null) Item(m.Items, pins.Contains(t.Url) ? "Unpin" : "Pin", delegate
        {
            if (!pins.Remove(t.Url)) pins.Add(t.Url);
            t.Row.Pinned = pins.Contains(t.Url);
            Relist();
        });
        Item(m.Items, "Close tab", delegate { Shut(t); });
        Present(m);
    }

    static bool Over(ToolStripDropDown menu, Point at)
    {
        if (menu.Visible && menu.Bounds.Contains(at)) return true;
        foreach (ToolStripItem item in menu.Items)
        {
            ToolStripDropDownItem parent = item as ToolStripDropDownItem;
            if (parent != null && parent.HasDropDownItems && parent.DropDown.Visible && Over(parent.DropDown, at)) return true;
        }
        return false;
    }

    // Clicks on a web page go to another process, so menus never hear about them: watch the mouse instead.
    static void CloseMenuOnOutsideClick(ContextMenuStrip m)
    {
        bool wasDown = true;
        Timer watch = new Timer();
        watch.Interval = 30;
        watch.Tick += delegate
        {
            bool down = GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
            if (GetAsyncKeyState(0x1B) < 0 || (down && !wasDown && !Over(m, Cursor.Position))) m.Close();
            wasDown = down;
        };
        m.Opened += delegate { watch.Start(); };
        m.Closed += delegate { watch.Dispose(); };
    }

    static void Present(ContextMenuStrip m)
    {
        m.Padding = new Padding(Ui.S(4), Ui.S(6), Ui.S(4), Ui.S(6));
        m.Opened += delegate { Rounded(m.Handle); };
        RoundSubmenus(m.Items);
        // every menu is one-off, so free it once it has closed
        m.Closed += delegate { if (m.IsHandleCreated) m.BeginInvoke((Action)m.Dispose); };
        CloseMenuOnOutsideClick(m);
        m.Show(Cursor.Position);
    }

    static void RoundSubmenus(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            ToolStripMenuItem parent = item as ToolStripMenuItem;
            if (parent == null || !parent.HasDropDownItems) continue;
            ToolStripDropDown sub = parent.DropDown;
            sub.Padding = new Padding(Ui.S(4), Ui.S(6), Ui.S(4), Ui.S(6));
            sub.Opened += delegate { Rounded(sub.Handle); };
            RoundSubmenus(parent.DropDownItems);
        }
    }

    static ToolStripMenuItem Item(ToolStripItemCollection into, string text, Action run)
    {
        ToolStripMenuItem item = new ToolStripMenuItem(text.Replace("&", "&&"));
        if (run != null) item.Click += delegate { run(); };
        into.Add(item);
        item.Padding = new Padding(2, Ui.S(4), 2, Ui.S(4));
        return item;
    }


    // Bookmarks show the page title; the URL stays in the item's tooltip.

    void ShowMenu()
    {
        LagLog.Note("opening the menu");
        ContextMenuStrip m = new ContextMenuStrip();
        Item(m.Items, "New tab  (Ctrl+T)", delegate { Open(null); });
        Item(m.Items, "New private window  (Ctrl+Shift+N)", delegate { new Browser(true).Show(); });
        Item(m.Items, "Reopen closed tab  (Ctrl+Shift+T)", Reopen);
        Item(m.Items, "Restore previous session", RestoreSession);
        m.Items.Add(new ToolStripSeparator());
        Item(m.Items, "Bookmark page  (Ctrl+Shift+D)", Bookmark);
        if (current != null && current.Url != null) Item(m.Items, "Add this page to Home", delegate { AddHome(current.Url); });
        Item(m.Items, "Bookmarks  (Ctrl+Shift+O)", delegate { OpenPage("bookmarks"); });
        Item(m.Items, "History  (Ctrl+H)", delegate { OpenPage("history"); });
        Item(m.Items, "Downloads  (Ctrl+J)", delegate { OpenPage("downloads"); });
        Item(m.Items, "Extensions", delegate { OpenPage("extensions"); });
        m.Items.Add(new ToolStripSeparator());
        Item(m.Items, "Search tabs  (Ctrl+P)", delegate { BeginInvoke((Action)OpenTabSearch); });
        ToolStripItemCollection tools = Item(m.Items, "Page tools", null).DropDownItems;
        Item(tools, "Find in page  (Ctrl+F)", delegate { BeginInvoke((Action)OpenFind); });
        Item(tools, "Split view  (Ctrl+\\)", Split);
        Item(tools, "Reading mode  (Ctrl+Shift+E)", Reader);
        Item(tools, "Capture visible page  (Ctrl+Shift+S)", Capture);
        Item(tools, "Translate to English", Translate);
        Item(tools, "Mute / unmute tab  (Ctrl+M)", Mute);
        Item(tools, "Keep this site awake", KeepAwake);
        ToolStripItemCollection people = Item(m.Items, "Profiles", null).DropDownItems;
        Item(people, "Default", delegate { UseProfile(""); }).Checked = Get("profile") == "";
        foreach (string name in Names("profiles"))
            Item(people, name, delegate { UseProfile(name); }).Checked = Get("profile") == name;
        Item(people, "New profile...", delegate
        {
            string name = System.Text.RegularExpressions.Regex.Replace(Ask("Profile name"), "[^A-Za-z0-9 ]", "").Trim();
            if (name == "") return;
            Remember("profiles", name);
            UseProfile(name);
        });
        m.Items.Add(new ToolStripSeparator());
        Item(m.Items, "Ad blocker  (Ctrl+B)", ToggleBlocker).Checked = blocking;
        if (blocking && Ready() && current.View.CoreWebView2.Source.StartsWith("http"))
            Item(m.Items, "Allow ads on this site", ToggleAds).Checked = AdsAllowed(current.View.CoreWebView2.Source);
        Item(m.Items, "Update block list", UpdateBlocklist);
        Item(m.Items, "Import bookmarks", Import);
        Item(m.Items, "Clear browsing data", async delegate
        {
            if (!Ready() || !Say("Clear browsing data?", "Delete history, download list, cookies, cache, saved passwords and per-site zoom and keep-awake choices?\nBookmarks and downloaded files stay.", "Delete", "Cancel")) return;
            await current.View.CoreWebView2.Profile.ClearBrowsingDataAsync();
            // a private window only clears itself
            if (secret) { ForgetBrowsing(); return; }
            // every normal window keeps its own lists and could write them back
            List<Browser> windows = new List<Browser>();
            foreach (Form form in Application.OpenForms)
            {
                Browser window = form as Browser;
                if (window != null && !window.secret) windows.Add(window);
            }
            foreach (Browser window in windows) window.ForgetBrowsing();
            // write it now, so nothing comes back if Sill is closed unexpectedly
            File.WriteAllLines(Saved("history"), new string[0]);
            File.WriteAllLines(Saved("places"), new string[0]);
            File.Delete(Saved("previous-tabs"));
            File.Delete(Saved("previous-session"));
            SaveDownloads();
            SaveTitles();   // keeps titles for bookmarks only
            SaveSession();  // drops addresses of tabs that are no longer open
            ForgetSiteChoices(Get("profile"));
            ForgetIcons();
        });
        m.Items.Add(new ToolStripSeparator());
        if (Directory.Exists(Get("wepaper"))) Item(m.Items, "Customise wallpaper", delegate { BeginInvoke((Action)CustomisePaper); });
        Item(m.Items, "Settings  (Ctrl+,)", ShowSettings);
        Item(m.Items, "Sill " + Version, null).Enabled = false;
        MenuIcons(m);
        Present(m);
    }
}
