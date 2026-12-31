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

// camera, microphone, location and notifications: Sill asks itself and remembers the answers, so they can be seen off here
partial class Browser
{
    static bool savedPermissionsReset;
    readonly Dictionary<string, string> privatePerms = new Dictionary<string, string>();

    static string PermissionName(CoreWebView2PermissionKind kind)
    {
        if (kind == CoreWebView2PermissionKind.Camera) return "camera";
        if (kind == CoreWebView2PermissionKind.Microphone) return "mic";
        if (kind == CoreWebView2PermissionKind.Geolocation) return "location";
        if (kind == CoreWebView2PermissionKind.Notifications) return "notify";
        return null;
    }

    void AskPermissions(CoreWebView2 core)
    {
        if (!secret && !savedPermissionsReset) { savedPermissionsReset = true; ForgetSaved(core.Profile); }
        core.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs e)
        {
            string name = PermissionName(e.PermissionKind);
            Uri site;
            if (name == null || !Uri.TryCreate(e.Uri, UriKind.Absolute, out site) || (site.Scheme != "http" && site.Scheme != "https")) return;
            e.SavesInProfile = false;
            e.Handled = true;
            // an unencrypted page never shares an answer with the secure one
            string key = SiteKey(name, (site.Scheme == "http" ? "http-" : "") + site.Authority);
            string answer = KnownAnswer(name, key);
            if (answer != "") { e.State = answer == "allow" ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; return; }
            CoreWebView2Deferral wait = e.GetDeferral();
            BeginInvoke((Action)delegate
            {
                try
                {
                    string now = KnownAnswer(name, key);
                    if (now == "")
                    {
                        DialogResult chosen = AskSite(site.Authority, name);
                        // Esc or the cross refuses this once and is not remembered
                        now = chosen == DialogResult.Yes ? "allow" : "block";
                        if (chosen != DialogResult.Cancel)
                        {
                            if (secret) privatePerms[key] = now;
                            else { cfg[key] = now; WriteCfg(); }
                        }
                    }
                    e.State = now == "allow" ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                    wait.Complete();
                }
                catch (Exception) { }   // the tab closed while the question was open
            });
        };
    }

    // a small rounded card under the address bar, in the theme's colours
    DialogResult AskSite(string host, string name)
    {
        using (Font title = new Font("Segoe UI Semibold", 11f))
        using (Font plain = new Font("Segoe UI", 9.5f))
        using (Font glyph = new Font("Segoe MDL2 Assets", 15f))
        using (Card f = new Card(Ui.S(340), Ui.S(124)))
        {
            f.Font = plain;
            f.Location = PointToScreen(new Point(Ui.S(56), Ui.S(52)));
            string icon = name == "camera" ? "\uE722" : name == "mic" ? "\uE720" : name == "notify" ? "\uEA8F" : "\uE707";
            string wants = name == "camera" ? "Use your camera" : name == "mic" ? "Use your microphone" :
                name == "notify" ? "Send you notifications" : "Know your location";
            f.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Brush soft = new SolidBrush(Color.FromArgb(38, Theme.Accent))) g.FillEllipse(soft, Ui.S(18), Ui.S(20), Ui.S(42), Ui.S(42));
                TextRenderer.DrawText(g, icon, glyph, new Rectangle(Ui.S(18), Ui.S(20), Ui.S(42), Ui.S(42)), Theme.Accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            f.Words(wants + "?", title, Theme.Ink, Ui.S(72), Ui.S(20), Ui.S(222), Ui.S(22));
            f.Words(host, plain, Theme.Muted, Ui.S(72), Ui.S(43), Ui.S(250), Ui.S(20));
            // first, so Enter never allows by accident
            SoftButton block = f.Choice("Block", DialogResult.No, false, Ui.S(12), Ui.S(80), Ui.S(154));
            f.Choice("Allow", DialogResult.Yes, true, Ui.S(174), Ui.S(80), Ui.S(154));
            SoftButton shut = f.Choice("\u2715", DialogResult.Cancel, false, Ui.S(302), Ui.S(12), Ui.S(26));
            shut.Height = Ui.S(26);
            shut.BackColor = Theme.Back;
            f.ActiveControl = block;
            return f.ShowDialog(this);
        }
    }

    // "allow", "block", or "" when the site has to be asked about
    string KnownAnswer(string name, string key)
    {
        if (Get("perm-" + name) == "block") return "block";
        string answer;
        if (secret) return privatePerms.TryGetValue(key, out answer) ? answer : "";
        return Get(key);
    }

    // answers WebView2 kept from its own prompts would skip the settings above
    static async void ForgetSaved(CoreWebView2Profile profile)
    {
        try
        {
            foreach (CoreWebView2PermissionSetting p in await profile.GetNonDefaultPermissionSettingsAsync())
                if (PermissionName(p.PermissionKind) != null)
                    await profile.SetPermissionStateAsync(p.PermissionKind, p.PermissionOrigin, CoreWebView2PermissionState.Default);
        }
        catch (Exception) { }   // an older WebView2 runtime
    }

    void ForgetPermissions()
    {
        privatePerms.Clear();
        string mine = Get("profile") == "" ? "" : Get("profile") + "/";
        foreach (string key in new List<string>(cfg.Keys))
            foreach (string name in new string[] { "camera:", "mic:", "location:", "notify:" })
                if (key.StartsWith(name + mine) && key.IndexOf('/', name.Length + mine.Length) < 0) cfg.Remove(key);
        WriteCfg();
        Toast("Sites will ask again.");
    }
}
