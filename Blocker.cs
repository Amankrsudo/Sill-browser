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
    static async Task LoadBlocklist()
    {
        blocked.UnionWith(("doubleclick.net googlesyndication.com googleadservices.com adservice.google.com " +
            "google-analytics.com adnxs.com taboola.com outbrain.com criteo.com criteo.net pubmatic.com " +
            "rubiconproject.com openx.net amazon-adsystem.com scorecardresearch.com popads.net").Split(' '));
        string[] files = { Saved("blocklist"), Path.Combine(Application.StartupPath, "blocklist.txt") };
        // a full list is very long, so it is read off the interface thread
        List<string> listed = await Task.Run(delegate { return ListedDomains(files); });
        blocked.UnionWith(listed);
    }

    // the last word of each line of a hosts file, comments left out
    static List<string> ListedDomains(string[] files)
    {
        List<string> found = new List<string>();
        foreach (string file in files)
        {
            if (!File.Exists(file)) continue;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] parts = line.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && !parts[0].StartsWith("#")) found.Add(parts[parts.Length - 1]);
            }
        }
        return found;
    }

    async void UpdateBlocklist()
    {
        try
        {
            using (System.Net.WebClient web = new System.Net.WebClient())
            {
                // into a second file first: a download that stops half way must not replace the old list
                string part = Saved("blocklist") + ".new";
                await web.DownloadFileTaskAsync(new Uri("https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts"), part);
                File.Move(part, Saved("blocklist"), true);
            }
            await LoadBlocklist();
            Tell("Block list updated", blocked.Count + " domains now blocked.");
        }
        catch (Exception ex) { Tell("Could not update the block list", "Check your connection.\n\n" + ex.Message); }
    }

    void Block(object sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        Uri uri;
        if (!blocking || e.ResourceContext == CoreWebView2WebResourceContext.Document) return;
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out uri)) return;
        string host = uri.Host;
        while (host.Contains("."))
        {
            if (blocked.Contains(host))
            {
                if (AdsAllowed(((CoreWebView2)sender).Source)) return;   // the person let this site show ads
                e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
                return;
            }
            host = host.Substring(host.IndexOf('.') + 1);
        }
    }
    // per-site choices belong to one profile; the Default profile keeps its old keys
    static string SiteKey(string kind, string host)
    {
        string profile = Get("profile");
        return kind + ":" + (profile == "" ? "" : profile + "/") + host;
    }

    // the site a page belongs to, with or without www
    static string AdSite(string url)
    {
        string host = Host(url).ToLower();
        return host.StartsWith("www.") ? host.Substring(4) : host;
    }

    bool AdsAllowed(string page)
    {
        string site = AdSite(page);
        if (site == "") return false;
        bool here;
        return privateAds.TryGetValue(site, out here) ? here : On(SiteKey("ads", site));
    }

    void ToggleAds()
    {
        if (!Ready()) return;
        string page = current.View.CoreWebView2.Source, site = AdSite(page);
        if (site == "") return;
        bool allow = !AdsAllowed(page);
        if (secret) privateAds[site] = allow;
        else
        {
            cfg[SiteKey("ads", site)] = allow ? "1" : "";
            WriteCfg();
        }
        Toast(allow ? "Ads are allowed on " + site : "Ads are blocked on " + site);
        current.View.Reload();
    }

    // zoom, keep-awake, ad and permission keys name sites; true only for the given profile's own
    static bool SiteChoice(string key, string profile)
    {
        string mine = profile == "" ? "" : profile + "/";
        foreach (string kind in new string[] { "zoom:", "awake:", "ads:", "camera:", "mic:", "location:", "notify:" })
            if (key.StartsWith(kind + mine) && key.IndexOf('/', kind.Length + mine.Length) < 0) return true;
        return false;
    }

    static void ForgetSiteChoices(string profile)
    {
        foreach (string key in new List<string>(cfg.Keys))
            if (SiteChoice(key, profile)) cfg.Remove(key);
        WriteCfg();
    }

    static void Protect(CoreWebView2 core)
    {
        core.Profile.PreferredTrackingPreventionLevel = On("strict") ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
        core.Settings.IsPasswordAutosaveEnabled = On("passwords");
    }

    void ToggleBlocker()
    {
        blocking = !blocking;
        Text = Title();
        if (Ready()) current.View.Reload();
    }
}
