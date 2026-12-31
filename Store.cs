// Installing extensions from the Chrome Web Store and Edge Add-ons.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

partial class Browser
{
    // The store's own "Add to Chrome" / "Get" button cannot install into WebView2, so we catch the
    // click, take the extension id from the address and install it the same way as a pasted link.
    async void StoreHook(CoreWebView2 core)
    {
        string host = Host(core.Source);
        if (host != "chromewebstore.google.com" && host != "microsoftedge.microsoft.com") return;
        string script =
            "(function(){if(window.__sillStore)return;window.__sillStore=1;" +
            "var m=location.pathname.match(/[a-p]{32}/);if(!m)return;var id=m[0];" +
            "document.addEventListener('click',function(e){var path=e.composedPath?e.composedPath():[e.target];var hit=null;" +
            "for(var i=0;i<path.length&&i<8;i++){var el=path[i];if(!el||!el.textContent)continue;" +
            "var tag=(el.tagName||'').toLowerCase();if(tag!=='button'&&tag!=='a'&&tag!=='cr-button'&&!(el.getAttribute&&el.getAttribute('role')==='button'))continue;" +
            "var t=(el.textContent||'').replace(/\\s+/g,' ').trim().toLowerCase();" +
            "if(t.length<40&&(t.indexOf('add to chrome')>=0||t.indexOf('add to edge')>=0||t.indexOf('add to browser')>=0||t==='get')){hit=el;break;}}" +
            "if(!hit)return;e.preventDefault();e.stopPropagation();chrome.webview.postMessage('storeclick|'+id+'|');},true);})()";
        try { await core.ExecuteScriptAsync(script); }
        catch (Exception) { }
    }

    static string ExtensionId(string input)
    {
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(input ?? "", "([a-p]{32})");
        return m.Success ? m.Value : "";
    }

    static readonly HashSet<string> installing = new HashSet<string>();

    async Task InstallFromStore(Tab t, string input)
    {
        string id = ExtensionId(input);
        if (id == "") { extNotice = "That is not an extension ID or a store link."; return; }
        CoreWebView2 core = null;
        if (t != null && Has(t)) core = t.View.CoreWebView2;
        if (core == null) foreach (Tab x in tabs) if (Has(x)) { core = x.View.CoreWebView2; break; }
        if (core == null) return;
        CoreWebView2Profile profile = core.Profile;
        string[] urls = StoreUrls(id, input.ToLower().Contains("microsoftedge"), core.Environment.BrowserVersionString);
        if (!installing.Add(id)) return;
        extNotice = "Downloading " + id + "...";
        RefreshPages("extensions");
        List<string> fails = new List<string>();
        string dir = Path.Combine(Dir, "store");
        string folder = Path.Combine(dir, id);
        // unpacked outside "store", so a half-finished package is never taken for an installed one
        string work = Path.Combine(Dir, "store-staging", Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string url in urls)
            {
                try
                {
                    RemoveQuietly(work);
                    Directory.CreateDirectory(work);
                    string crx = Path.Combine(work, "package.crx");
                    await Download(url, crx);
                    if (new FileInfo(crx).Length < 16) { fails.Add("store returned no file (204)"); continue; }
                    string staged = Path.Combine(work, "new");
                    Directory.CreateDirectory(staged);
                    await Task.Run(delegate { UnpackCrx(crx, staged, id); });
                    Directory.CreateDirectory(dir);
                    string old = SwapFolder(staged, folder, Path.Combine(work, "old"));
                    try { NoteFolder(await profile.AddBrowserExtensionAsync(folder), folder); }
                    catch (Exception)
                    {
                        // the new one will not load: put back what was there before
                        RemoveQuietly(folder);
                        if (old != "") Directory.Move(old, folder);
                        throw;
                    }
                    extNotice = "Installed " + id + ".";
                    RefreshPages("extensions");
                    return;
                }
                catch (Exception ex) { fails.Add(ex.Message); }
            }
        }
        finally
        {
            RemoveQuietly(work);
            installing.Remove(id);
        }
        extNotice = "Could not install " + id + ": " + string.Join(" | ", fails.ToArray());
        RefreshPages("extensions");
    }

    // Both stores are asked, the likelier one first. Chrome's store gives nothing to a browser it thinks
    // is too old, so it is told the real version.
    static string[] StoreUrls(string id, bool edgeFirst, string version)
    {
        string chrome = "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=" + version.Split(' ')[0] +
                        "&acceptformat=crx3&x=id%3D" + id + "%26uc";
        string edge = "https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D" + id + "%26installsource%3Dondemand%26uc";
        return edgeFirst ? new string[] { edge, chrome } : new string[] { chrome, edge };
    }

    static async Task Download(string url, string file)
    {
        using (CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
        using (HttpClientHandler manual = new HttpClientHandler { AllowAutoRedirect = false })
        using (HttpClient web = new HttpClient(manual))
        {
            web.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
            // Followed by hand because Edge hands the file over to a plain http address, which .NET would
            // not follow. That is safe here: the package's signature is checked after downloading.
            Uri address = new Uri(url);
            HttpResponseMessage reply = await web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop.Token);
            for (int hop = 0; hop < 10 && (int)reply.StatusCode / 100 == 3 && reply.Headers.Location != null; hop++)
            {
                address = new Uri(address, reply.Headers.Location);
                reply.Dispose();
                reply = await web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop.Token);
            }
            using (HttpResponseMessage answer = reply)
            {
                if (!answer.IsSuccessStatusCode) throw new Exception("HTTP " + (int)answer.StatusCode);
                if (answer.Content.Headers.ContentLength > MostDownload) throw new Exception("The download is too large.");
                using (Stream input = await answer.Content.ReadAsStreamAsync(stop.Token))
                using (FileStream output = File.Create(file))
                {
                    byte[] part = new byte[81920];
                    long total = 0;
                    int got;
                    while ((got = await input.ReadAsync(part, 0, part.Length, stop.Token)) > 0)
                    {
                        if ((total += got) > MostDownload) throw new Exception("The download is too large.");
                        await output.WriteAsync(part, 0, got, stop.Token);
                    }
                }
            }
        }
    }
}
