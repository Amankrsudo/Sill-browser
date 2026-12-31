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
    async Task LoadExtensions(CoreWebView2Profile profile)
    {
        string root = Path.Combine(Application.StartupPath, "extensions");
        Directory.CreateDirectory(root);
        foreach (string folder in Directory.GetDirectories(root))
        {
            try { NoteFolder(await profile.AddBrowserExtensionAsync(folder), folder); }
            catch (Exception ex) { Tell("Could not load the extension", folder + "\n\n" + ex.Message); }
        }
    }

    async void Reader()
    {
        if (!Ready()) return;
        await current.View.CoreWebView2.ExecuteScriptAsync(
            "var a=document.querySelector('article')||document.querySelector('main')||document.body,c=a.cloneNode(true);" +
            "c.querySelectorAll('script,style,nav,aside,footer,iframe,form,button').forEach(function(e){e.remove()});" +
            "c.querySelectorAll('img').forEach(function(e){e.style.cssText='max-width:100%;height:auto'});" +
            "document.querySelectorAll('style,link[rel=stylesheet]').forEach(function(e){e.remove()});" +
            "document.body.replaceChildren(c);document.body.style.cssText='max-width:680px;margin:40px auto;padding:0 20px;font:19px/1.7 Georgia,serif'");
    }

    async void Capture()
    {
        if (!Ready()) return;
        using (SaveFileDialog d = new SaveFileDialog())
        {
            d.Filter = "PNG image|*.png";
            d.FileName = "capture.png";
            if (d.ShowDialog(this) != DialogResult.OK) return;
            using (Stream file = File.Create(d.FileName))
                await current.View.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        }
    }

    void Translate()
    {
        if (current != null && current.Url != null) Open("https://translate.google.com/translate?sl=auto&tl=en&u=" + Uri.EscapeDataString(current.Url));
    }

    static string Unescape(string text)
    {
        return text.Replace("\\/", "/").Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    static string Html(string text)
    {
        return (text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
    }

    void Zoom(int step)
    {
        if (!Ready()) return;
        double next = step == 0 ? 1 : current.View.ZoomFactor + step * 0.1;
        next = Math.Max(0.25, Math.Min(5, Math.Round(next * 10) / 10));
        current.View.ZoomFactor = next;
        Toast("Zoom " + Math.Round(next * 100) + "%");
    }

    // The find bar floats over the top-right of the page, like the one in Chrome.
    void BuildFind()
    {
        findBar.Size = new Size(Ui.S(320), Ui.S(40));
        findBar.Visible = false;
        findBar.Paint += delegate(object s, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Round(g, Theme.Lift, new Rectangle(0, 0, findBar.Width - 1, findBar.Height - 1), Ui.S(16));
            Frame(g, Theme.Line, new Rectangle(0, 0, findBar.Width - 2, findBar.Height - 2), Ui.S(16));
        };
        findBox.BorderStyle = BorderStyle.None;
        findBox.SetBounds(Ui.S(16), Ui.S(11), Ui.S(190), Ui.S(18));
        findBox.HandleCreated += delegate { SendMessage(findBox.Handle, 0x1501, (IntPtr)1, "Find in page"); };
        findBox.TextChanged += delegate { FindInPage(findBox.Text, true); };
        findBox.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindInPage(findBox.Text, (Control.ModifierKeys & Keys.Shift) == 0); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CloseFind(); if (Ready()) current.View.Focus(); }
        };
        findCount.Font = new Font("Segoe UI", 8f);
        findCount.TextAlign = ContentAlignment.MiddleRight;
        findCount.SetBounds(Ui.S(210), 0, Ui.S(78), Ui.S(40));
        findClose.Text = "\u2715";
        findClose.TextAlign = ContentAlignment.MiddleCenter;
        findClose.Cursor = Cursors.Hand;
        findClose.SetBounds(Ui.S(288), 0, Ui.S(26), Ui.S(40));
        findClose.Click += delegate { CloseFind(); };
        findBar.Controls.Add(findBox);
        findBar.Controls.Add(findCount);
        findBar.Controls.Add(findClose);
        stage.Controls.Add(findBar);
    }

    void PlaceFind()
    {
        findBar.Location = new Point(Math.Max(Ui.S(8), stage.ClientSize.Width - findBar.Width - Ui.S(18)), Ui.S(14));
    }

    void OpenFind()
    {
        if (!Ready()) return;
        PlaceFind();
        findBar.Visible = true;
        findBar.BringToFront();
        findBox.Focus();
        findBox.SelectAll();
        if (findBox.Text != "") FindInPage(findBox.Text, true);
    }

    void CloseFind()
    {
        if (!findBar.Visible) return;
        findBar.Visible = false;
        findCount.Text = "";
        if (Ready()) current.View.CoreWebView2.ExecuteScriptAsync(ClearFindScript);
    }

    // Marks every match with the CSS Custom Highlight API and scrolls to the current one.
    static string FindScript(string text, int dir)
    {
        return "(function(){var q=decodeURIComponent('" + Uri.EscapeDataString(text) + "'),dir=" + dir + ";" +
            "var S=window.__sillFind;" +
            "if(!S||S.q!==q){var ranges=[];" +
            "if(q){var w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT,null,false),n;" +
            "while((n=w.nextNode())){var p=n.parentElement;if(!p||!n.nodeValue)continue;" +
            "var tag=p.tagName;if(tag==='SCRIPT'||tag==='STYLE'||tag==='NOSCRIPT'||tag==='TEXTAREA')continue;" +
            "var low=n.nodeValue.toLowerCase(),needle=q.toLowerCase(),at=0,k;" +
            "while((k=low.indexOf(needle,at))>=0){var r=document.createRange();r.setStart(n,k);r.setEnd(n,k+needle.length);ranges.push(r);at=k+needle.length;}}}" +
            "if(!window.__sillFindStyle){var st=document.createElement('style');" +
            "st.textContent='::highlight(sill-find){background:#ffd84d;color:#111}::highlight(sill-find-cur){background:#ff9f1a;color:#111}';" +
            "(document.head||document.documentElement).appendChild(st);window.__sillFindStyle=1;}" +
            "S=window.__sillFind={q:q,i:-1,ranges:ranges};}" +
            "if(!S.ranges.length){if(window.CSS&&CSS.highlights){CSS.highlights.delete('sill-find');CSS.highlights.delete('sill-find-cur');}return '0|0';}" +
            "S.i=(S.i+dir+S.ranges.length)%S.ranges.length;var cur=S.ranges[S.i];" +
            "try{CSS.highlights.set('sill-find',new Highlight(...S.ranges));CSS.highlights.set('sill-find-cur',new Highlight(cur));}catch(e){}" +
            "var el=cur.startContainer.parentElement;if(el&&el.scrollIntoView)el.scrollIntoView({block:'center',inline:'nearest'});" +
            "return (S.i+1)+'|'+S.ranges.length;})()";
    }

    async void FindInPage(string text, bool forward)
    {
        if (!Ready() || !findBar.Visible) return;
        try
        {
            if (text == "")
            {
                await current.View.CoreWebView2.ExecuteScriptAsync(ClearFindScript);
                findCount.Text = "";
                return;
            }
            string reply = await current.View.CoreWebView2.ExecuteScriptAsync(FindScript(text, forward ? 1 : -1));
            if (findBox.Text != text) return;
            string[] parts = (reply ?? "").Trim('"').Split('|');
            int at, count;
            if (parts.Length != 2 || !int.TryParse(parts[0], out at) || !int.TryParse(parts[1], out count)) return;
            findCount.Text = count == 0 ? "No results" : at + " / " + count;
        }
        catch (Exception) { findCount.Text = ""; }
    }

    void ReloadPage()
    {
        if (!Ready()) return;
        if (current.Loading) current.View.CoreWebView2.Stop();
        else if (current.Page != null) RenderPage(current);
        else current.View.Reload();
    }

    string ShownText(Tab t)
    {
        if (t == null) return "";
        return t.Page != null ? "sill://" + t.Page : Pretty(t.Url);
    }

    static string JsonField(string text, string key)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return m.Success ? Unescape(m.Groups[1].Value) : null;
    }
}
