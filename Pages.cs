// Sill's own pages: history, downloads, bookmarks, and the frame the extensions page sits in.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using Microsoft.Web.WebView2.Core;

partial class Browser
{
    // ---------- internal pages: history, downloads, bookmarks, extensions ----------

    void OpenPage(string name)
    {
        foreach (Tab x in tabs)
            if (x.Page == name)
            {
                x.ExtDetail = null;
                if (x.Started) RenderPage(x);
                Show(x);
                return;
            }
        Tab t = Add(null);
        t.Page = t.Own = name;
        Show(t);
    }

    void RenderPage(Tab t)
    {
        if (!Has(t) || t.Page == null) return;
        if (t.Page == "extensions") { RenderExtensions(t); return; }
        if (t.Page == "welcome") { RenderWelcome(t); return; }
        t.View.CoreWebView2.NavigateToString(PageHtml(t.Page, ""));
    }

    void RefreshPages(string name)
    {
        foreach (Tab t in tabs) if (t.Page == name) RenderPage(t);
    }

    // only Sill's own pages are given this, so a website cannot pretend to be one
    readonly string pageKey = Guid.NewGuid().ToString("N");

    static bool StorePage(string url)
    {
        Uri u;
        return url != null && Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == "https" &&
            (u.Host == "chromewebstore.google.com" || u.Host == "microsoftedge.microsoft.com");
    }

    void OnPageMessage(Tab t, string message, string from)
    {
        // a store's "Add" button may ask to install; everything else must come from Sill's own pages
        if (message.StartsWith("storeclick|"))
        {
            string id = ExtensionId(message);
            if (id != "" && StorePage(from)) { Toast("Installing extension..."); InstallFromStore(t, id); }
            return;
        }
        if (message.StartsWith(homeKey + "|")) { HomeMessage(t, message.Substring(homeKey.Length + 1)); return; }
        if (message.StartsWith(welcomeKey + "|"))
        {
            string[] w = message.Split(new char[] { '|' }, 3);
            // later, not inside this event: a choice may open a dialog
            if (w.Length == 3) BeginInvoke((Action)delegate { WelcomeChoice(t, w[1], w[2]); });
            return;
        }
        if (!message.StartsWith(pageKey + "|")) return;
        message = message.Substring(pageKey.Length + 1);
        string[] a = message.Split(new char[] { '|' }, 3);
        string act = a[0], arg = a.Length > 1 ? a[1] : "", extra = a.Length > 2 ? a[2] : "";
        if (act == "open" && arg != "") Open(arg);
        else if (act == "file" && downloads.Exists(delegate(Download d) { return d.Path == arg; })) { try { Process.Start(new ProcessStartInfo(arg) { UseShellExecute = true }); } catch (Exception) { } }
        else if (act == "folder" && downloads.Exists(delegate(Download d) { return d.Path == arg; })) { try { Process.Start("explorer.exe", "\"" + arg + "\""); } catch (Exception) { } }
        else if (act.StartsWith("ext")) ExtensionAction(t, act, arg != "" ? arg : extra);
        else if (act == "refresh") RenderPage(t);
        else if (act == "clear")
        {
            if (t.Page == "history") { history.Clear(); if (!secret) File.WriteAllLines(Saved("history"), history.ToArray()); }
            else if (t.Page == "bookmarks") { marks.Clear(); File.WriteAllLines(Saved("marks"), marks.ToArray()); Relist(); }
            SaveTitles();
            RenderPage(t);
        }
        else if (act == "delh") { history.Remove(arg); if (!secret) File.WriteAllLines(Saved("history"), history.ToArray()); SaveTitles(); RenderPage(t); }
        else if (act == "delb") { marks.Remove(arg); titles.Remove(arg); File.WriteAllLines(Saved("marks"), marks.ToArray()); SaveTitles(); RenderPage(t); Relist(); }
        else if (act == "rename")
        {
            if (extra.Trim() != "") { titles[arg] = extra.Trim(); SaveTitles(); RenderPage(t); }
        }
    }

    string PageHtml(string name, string cards)
    {
        bool dark = Theme.Dark;
        string back = ColorTranslator.ToHtml(Theme.Back);
        string ink = dark ? "#f4f4f6" : "#1b1c20";
        string muted = dark ? "rgba(244,244,246,.58)" : "rgba(27,28,32,.56)";
        string field = dark ? "rgba(255,255,255,.07)" : "#ffffff";
        string line = dark ? "rgba(255,255,255,.12)" : "rgba(27,28,32,.12)";
        string glow = dark ? "rgba(255,255,255,.06)" : "rgba(27,28,32,.05)";
        string track = dark ? "rgba(255,255,255,.2)" : "rgba(27,28,32,.18)";
        string accent = ColorTranslator.ToHtml(Theme.Accent);
        string title = name == "history" ? "History" : name == "downloads" ? "Downloads" : name == "bookmarks" ? "Bookmarks" : "Extensions";
        string body, header;
        if (name == "extensions")
        {
            bool dev = On("extdev");
            body = cards;
            header = "<header><div class=bar><h1 style='margin:0;flex:1'>Extensions</h1>" +
                "<input class=q id=q placeholder='Search extensions' autocomplete=off spellcheck=false style='max-width:520px'></div>" +
                "<div class=bar style='margin-top:14px'>" + (dev ? "<button data-act=extunpacked>Load unpacked</button>" : "") +
                "<button data-act=extrefresh>Update</button><span style='flex:1'></span>" +
                "<label class=dev data-act=extdev>Developer mode <span class='sw " + (dev ? "on" : "") + "'></span></label></div></header>";
        }
        else
        {
            string tools = "";
            if (name == "history" && history.Count > 0) tools = "<button data-act=clear>Clear all</button>";
            if (name == "bookmarks" && marks.Count > 0) tools = "<button data-act=clear>Remove all</button>";
            body = name == "history" ? HistoryBody() : name == "downloads" ? DownloadsBody() : BookmarksBody();
            header = "<header><h1>" + title + "</h1><div class=bar><input class=q id=q placeholder='Search " + title.ToLower() + "' autocomplete=off spellcheck=false>" + tools + "</div></header>";
        }
        return "<!doctype html><meta charset=utf-8><title>" + title + "</title><style>" +
            "*{box-sizing:border-box}html{color-scheme:" + (dark ? "dark" : "light") + "}" +
            "body{margin:0;background:" + back + ";color:" + ink + ";font:14px 'Segoe UI Variable Text','Segoe UI',sans-serif}" +
            "header{position:sticky;top:0;z-index:2;padding:26px 28px 16px;background:" + back + ";border-bottom:1px solid " + line + "}" +
            "h1{margin:0 0 14px;font-size:26px;font-weight:600;letter-spacing:-.3px}" +
            "h2{font-size:15px;font-weight:600;margin:24px 0 12px}" +
            ".bar{display:flex;gap:10px;align-items:center}" +
            "input.q{flex:1;height:40px;padding:0 14px;border-radius:12px;border:1px solid " + line + ";background:" + field + ";color:" + ink + ";font:14px inherit;outline:0}" +
            "input.q:focus{border-color:" + accent + "}" +
            "button{height:36px;padding:0 14px;border-radius:10px;border:1px solid " + line + ";background:" + field + ";color:" + ink + ";font:inherit;cursor:pointer;white-space:nowrap}" +
            "button:hover{border-color:" + accent + "}" +
            "main{padding:10px 28px 44px}" +
            ".row{display:flex;align-items:center;gap:12px;padding:10px 12px;border-radius:12px}" +
            ".row:hover{background:" + glow + "}" +
            ".row a{flex:1;min-width:0;text-decoration:none;color:" + ink + ";display:block}" +
            ".row b{display:block;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}" +
            ".row em{font-style:normal;color:" + muted + ";font-weight:400;font-size:12px;margin-left:8px}" +
            ".row span{display:block;font-size:12px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}" +
            ".row input{width:230px;height:34px;padding:0 10px;border-radius:10px;border:1px solid " + line + ";background:" + field + ";color:" + ink + ";font:inherit;outline:0}" +
            ".row button,.row input{border-radius:6px}" +
            ".empty{padding:44px 0;text-align:center;color:" + muted + ";line-height:1.7}" +
            "code{padding:2px 6px;border-radius:6px;background:" + glow + "}" +
            ".store{padding:18px;border-radius:16px;border:1px solid " + line + ";background:" + field + ";margin-bottom:8px}" +
            ".store b{display:block;font-weight:600;margin-bottom:12px}" +
            ".hint{font-size:12px;color:" + muted + ";margin-top:12px;line-height:1.7}" +
            ".hint a{color:" + accent + ";cursor:pointer;text-decoration:none}" +
            ".hint a:hover{text-decoration:underline}" +
            ".notice{padding:12px 16px;border-radius:12px;border:1px solid " + line + ";background:" + field + ";margin-bottom:14px;font-size:13px;word-break:break-word}" +
            ".cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(340px,1fr));gap:14px}" +
            ".card{display:flex;flex-direction:column;gap:12px;padding:16px;border-radius:16px;border:1px solid " + line + ";background:" + field + "}" +
            ".card .top{display:flex;gap:12px;align-items:center}" +
            ".card .ic{flex:none;width:40px;height:40px;border-radius:12px;background:" + accent + ";color:#fff;display:flex;align-items:center;justify-content:center;font-weight:600;font-size:18px}" +
            ".card b{display:block;font-weight:600}" +
            ".card .id{display:block;font-size:12px;color:" + muted + ";word-break:break-all;margin-top:3px}" +
            ".card .foot{display:flex;align-items:center;gap:8px;margin-top:auto}" +
            ".card .meta{min-width:0}" +
            ".card .desc{font-size:12px;color:" + muted + ";margin-top:3px;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}" +
            ".card em{font-style:normal;font-weight:400;color:" + muted + ";font-size:12px;margin-left:6px}" +
            ".sub{font-size:12px;color:" + muted + ";word-break:break-all}" +
            ".back{display:inline-block;margin-bottom:18px;color:" + accent + ";cursor:pointer;text-decoration:none;font-size:13px}" +
            ".dhead{display:flex;align-items:center;gap:14px;margin-bottom:12px}" +
            ".dhead h2{font-size:22px;margin:0}" +
            ".dhead .ic{flex:none;width:44px;height:44px;border-radius:13px;background:" + accent + ";color:#fff;display:flex;align-items:center;justify-content:center;font-weight:600;font-size:20px}" +
            ".muted{color:" + muted + ";font-size:12px}" +
            ".desc2{color:" + muted + ";line-height:1.6;margin:0 0 18px;max-width:720px}" +
            ".dl{display:flex;flex-direction:column;gap:10px;max-width:860px}" +
            ".dl div{display:flex;gap:16px;padding:10px 14px;border-radius:12px;border:1px solid " + line + ";background:" + field + "}" +
            ".dl span{flex:none;width:110px;color:" + muted + ";font-size:12px}" +
            ".dl b{font-weight:500;word-break:break-word}" +
            ".sw{display:inline-block;width:40px;height:22px;border-radius:11px;background:" + track + ";position:relative;cursor:pointer;flex:none}" +
            ".sw:after{content:'';position:absolute;top:3px;left:3px;width:16px;height:16px;border-radius:50%;background:#fff;transition:left .15s}" +
            ".sw.on{background:" + accent + "}" +
            ".sw.on:after{left:21px}" +
            ".dev{display:flex;align-items:center;gap:10px;color:" + muted + ";font-size:13px;cursor:pointer}" + CalmCss() +
            "</style>" + header + "<main>" + body + "</main><script>" +
            "var q=document.getElementById('q');if(q){q.addEventListener('input',function(){var v=this.value.toLowerCase();document.querySelectorAll('.row,.card').forEach(function(r){r.style.display=r.textContent.toLowerCase().indexOf(v)<0?'none':'';});});q.focus();}" +
            "document.addEventListener('click',function(e){var b=e.target.closest('[data-act]');if(!b)return;var act=b.getAttribute('data-act'),val=b.getAttribute('data-val')||'',extra='';" +
            "if(act==='rename'){var i=b.parentNode.querySelector('input');extra=i?i.value:'';}" +
            "if(act==='extstore'){var s=document.getElementById('store');extra=s?s.value:'';}" +
            "chrome.webview.postMessage('" + pageKey + "|'+act+'|'+val+'|'+extra);});" +
            "</script>";
    }

    string HistoryBody()
    {
        if (history.Count == 0) return "<div class=empty>No history yet.<br>Pages you visit show up here.</div>";
        string rows = "";
        for (int i = history.Count - 1; i >= 0; i--)
        {
            string url = history[i];
            rows += "<div class=row><a data-act=open data-val='" + Html(url) + "'><b>" + Html(TitleOf(url)) + "</b><span>" + Html(url) + "</span></a>" +
                "<button data-act=delh data-val='" + Html(url) + "'>Remove</button></div>";
        }
        return rows;
    }

    string BookmarksBody()
    {
        if (marks.Count == 0) return "<div class=empty>No bookmarks yet.<br>Press Ctrl+Shift+D on a page to add one.</div>";
        string rows = "";
        for (int i = marks.Count - 1; i >= 0; i--)
        {
            string url = marks[i];
            rows += "<div class=row><a data-act=open data-val='" + Html(url) + "'><b>" + Html(TitleOf(url)) + "</b><span>" + Html(url) + "</span></a>" +
                "<input data-val='" + Html(url) + "' value='" + Html(TitleOf(url)) + "'>" +
                "<button data-act=rename data-val='" + Html(url) + "'>Save</button>" +
                "<button data-act=delb data-val='" + Html(url) + "'>Remove</button></div>";
        }
        return rows;
    }

    string DownloadsBody()
    {
        if (downloads.Count == 0) return "<div class=empty>No downloads yet.</div>";
        string rows = "";
        foreach (Download d in downloads)
        {
            string size = d.Total > 0 ? (d.Received * 100 / d.Total) + "% of " + Amount(d.Total) : d.Received > 0 ? Amount(d.Received) : "";
            rows += "<div class=row><a><b>" + Html(d.Name) + "</b><span>" + Html(d.State) + (size == "" ? "" : "  \u00b7  " + Html(size)) + "  \u00b7  " + Html(d.Url) + "</span></a>" +
                (d.State == "Done" ? "<button data-act=file data-val='" + Html(d.Path) + "'>Open</button><button data-act=folder data-val='" + Html(d.Path) + "'>Show in folder</button>" : "") +
                "</div>";
        }
        return rows;
    }
}
