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
    static void WriteCfg()
    {
        List<string> lines = new List<string>();
        foreach (KeyValuePair<string, string> p in cfg) lines.Add(p.Key + "=" + p.Value);
        File.WriteAllLines(Saved("settings"), lines.ToArray());
    }

    string PickFolder(string current)
    {
        return Folders.Pick(Asking(), current, null) ?? current;
    }

    void SetSync()
    {
        List<string> mine = new List<string>(), myPins = new List<string>(pins);
        Read("marks", mine);
        cfg["sync"] = PickFolder(Get("sync"));
        foreach (string name in new string[] { "marks", "pins" })
        {
            List<string> all = new List<string>();
            Read(name, all);
            foreach (string url in name == "marks" ? mine : myPins) if (!all.Contains(url)) all.Add(url);
            File.WriteAllLines(Saved(name), all.ToArray());
            List<string> target = name == "marks" ? marks : pins;
            target.Clear();
            target.AddRange(all);
        }
    }

    void ShowSettings()
    {
        LagLog.Note("opening settings");
        using (Form f = new Form())
        {
            f.Text = "Settings  \u00b7  Sill " + Version;
            f.Font = Font;
            f.ClientSize = new Size(Ui.S(660), Ui.S(520));
            f.StartPosition = FormStartPosition.CenterParent;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.ShowIcon = f.MinimizeBox = f.MaximizeBox = false;
            FlowLayoutPanel body = new FlowLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.FlowDirection = FlowDirection.TopDown;
            body.WrapContents = false;
            body.AutoScroll = true;
            body.Padding = new Padding(Ui.S(12), Ui.S(6), 0, Ui.S(16));
            FlowLayoutPanel nav = new FlowLayoutPanel();
            nav.Dock = DockStyle.Left;
            nav.Width = Ui.S(164);
            nav.FlowDirection = FlowDirection.TopDown;
            nav.Padding = new Padding(Ui.S(10), Ui.S(14), Ui.S(6), 0);
            f.Controls.Add(body);
            f.Controls.Add(nav);
            string section = "Appearance";
            bool welcome = false;
            Action paint = delegate
            {
                f.BackColor = body.BackColor = nav.BackColor = Theme.Back;
                foreach (Control c in nav.Controls)
                {
                    bool on = c.Text.Trim() == section;
                    c.BackColor = on ? Theme.Lift : Theme.Back;
                    c.ForeColor = on ? Theme.Ink : Theme.Muted;
                }
                foreach (Control c in body.Controls) { c.ForeColor = Theme.Ink; c.Invalidate(); }
                nav.Invalidate(true);
                Dress(f);
                f.BackColor = Theme.Back;
                SetWindowTheme(body.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
            };
            Func<string, SettingRow> add = delegate(string name)
            {
                SettingRow r = new SettingRow();
                r.Text = name;
                body.Controls.Add(r);
                return r;
            };
            Action<string, string, bool> toggle = delegate(string name, string key, bool inverted)
            {
                SettingRow r = add(name);
                r.State = delegate { return On(key) != inverted; };
                r.Click += delegate { cfg[key] = On(key) ? "" : "1"; Apply(); paint(); };
            };
            Action<string, Func<string>, Action> link = delegate(string name, Func<string> value, Action run)
            {
                SettingRow r = add(name);
                r.Value = value;
                r.Click += delegate { run(); Apply(); paint(); };
            };
            Action<string, string, string[], string[], string> choice = delegate(string name, string key, string[] labels, string[] values, string start)
            {
                SettingRow r = add(name);
                Func<int> index = delegate { return Math.Max(0, Array.IndexOf(values, Get(key) == "" ? start : Get(key))); };
                r.Value = delegate { return labels[index()]; };
                r.Click += delegate
                {
                    ContextMenuStrip m = new ContextMenuStrip();
                    for (int n = 0; n < labels.Length; n++)
                    {
                        string picked = values[n];
                        Item(m.Items, labels[n], delegate { cfg[key] = picked; Apply(); paint(); }).Checked = n == index();
                    }
                    Present(m);
                };
            };
            Action fill = delegate
            {
                List<Control> old = new List<Control>();
                foreach (Control c in body.Controls) old.Add(c);
                body.Controls.Clear();
                foreach (Control c in old) c.Dispose();
                Label head = new Label();
                head.Text = section;
                head.Font = new Font(Font.FontFamily, 15);
                head.Size = new Size(Ui.S(450), Ui.S(42));
                body.Controls.Add(head);
                if (section == "Appearance")
                {
                    choice("Theme", "light", new string[] { "Dark", "Black", "Light", "Midnight", "Forest", "Plum", "Mocha", "Slate" }, new string[] { "0", "2", "1", "3", "4", "5", "6", "7" }, "0");
                    choice("Accent colour", "accent", AccentNames, new string[] { "0", "1", "2", "3", "4", "5", "6", "7", "8" }, "0");
                    choice("Sidebar side", "right", new string[] { "Left", "Right" }, new string[] { "0", "1" }, "0");
                    SettingRow wall = add("New tab background");
                    wall.Value = WallName;
                    wall.Click += delegate { WallMenu(delegate { Apply(); paint(); }); };
                    ComfortSwitch(add("Reduce motion"), "calm", paint);
                    ComfortSwitch(add("Reduce transparency"), "opaque", paint);
                    if (!secret) link("Welcome screen", delegate { return "Open"; }, delegate { welcome = true; f.Close(); });
                }
                else if (section == "Tabs")
                {
                    toggle("Icons-only sidebar", "rail", false);
                    toggle("Expand icons on hover", "nohover", true);
                    toggle("Auto-hide sidebar", "autohide", false);
                    toggle("Tabs on top", "top", false);
                    toggle("Compact tabs", "compact", false);
                    toggle("Tab close button", "noclose", true);
                    toggle("Show memory per tab", "nomem", true);
                    toggle("Record freezes to lag.log", "nolag", true);
                    toggle("Restore tabs on startup", "norestore", true);
                    toggle("Warn before closing many tabs", "confirm", false);
                }
                else if (section == "Browsing")
                {
                    choice("Search engine", "engine", new string[] { "Google", "DuckDuckGo", "Brave", "Bing" }, new string[] { "0", "1", "2", "3" }, "0");
                    toggle("Peek links with Shift+click", "nopeek", true);
                    choice("Sleep idle tabs", "sleep", new string[] { "Never", "After 5 min", "After 15 min", "After 30 min" }, new string[] { "0", "5", "15", "30" }, "5");
                    choice("Close unused tabs", "close", new string[] { "Never", "After 12 hours", "After 24 hours", "After 3 days" }, new string[] { "0", "12", "24", "72" }, "0");
                    toggle("Graphics acceleration (restart)", "nogpu", true);
                    toggle("Darken light sites (restart)", "darken", false);
                    link("Default browser", delegate { return IsDefaultBrowser() ? "Sill" : "Set Sill"; }, MakeDefault);
                    if (RegisteredCommand() != null) link("Remove Sill from Windows' browser list", delegate { return ""; }, UnregisterBrowser);
                }
                else if (section == "Privacy")
                {
                    toggle("Strict tracking protection", "strict", false);
                    toggle("Offer to save passwords", "passwords", false);
                    string[] asks = new string[] { "Ask first", "Always block" }, kept = new string[] { "ask", "block" };
                    choice("Camera", "perm-camera", asks, kept, "ask");
                    choice("Microphone", "perm-mic", asks, kept, "ask");
                    choice("Location", "perm-location", asks, kept, "ask");
                    choice("Notifications", "perm-notify", asks, kept, "ask");
                    link("Forget site permissions", delegate { return ""; }, ForgetPermissions);
                }
                else if (section == "Home") HomeSettings(toggle, choice, link);
                else if (section == "Shortcuts") ShortcutSettings(link);
                else if (section == "Downloads")
                {
                    link("Folder", delegate { return Get("downloads") == "" ? "Default" : Get("downloads"); }, delegate { cfg["downloads"] = PickFolder(Get("downloads")); });
                    toggle("Ask where to save each file", "ask", false);
                    toggle("Media downloader", "media", false);
                    link("Remove downloader tools", delegate { return HasTools() ? "" : "Not installed"; }, RemoveTools);
                }
                else
                {
                    link("Sync folder", delegate { return Get("sync") == "" ? "Off" : Get("sync"); }, SetSync);
                    link("Stop syncing", delegate { return ""; }, delegate { cfg["sync"] = ""; });
                }
                paint();
            };
            foreach (string name in new string[] { "Appearance", "Tabs", "Browsing", "Privacy", "Downloads", "Sync", "Home", "Shortcuts" })
            {
                string picked = name;
                Button b = Plain("  " + name, Ui.S(146));
                b.Height = Ui.S(34);
                b.Click += delegate { section = picked; fill(); };
                nav.Controls.Add(b);
            }
            f.Shown += delegate { Rounded(f.Handle); refill = fill; fill(); };
            f.ShowDialog(this);
            if (welcome) OpenWelcome();
        }
    }
}
