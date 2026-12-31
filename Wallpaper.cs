using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

class Paper
{
    public string Folder, Title, Type, Media, Preview;
}

partial class Browser
{
    static string Field(Dictionary<string, object> map, string key)
    {
        object value;
        return map.TryGetValue(key, out value) && value != null ? value.ToString() : "";
    }

    static Paper ReadPaper(string folder)
    {
        try
        {
            var map = (Dictionary<string, object>)Js.Tree(File.ReadAllText(Path.Combine(folder, "project.json")));
            Paper p = new Paper();
            p.Folder = folder;
            p.Title = Field(map, "title");
            p.Type = Field(map, "type").ToLowerInvariant();
            p.Media = Field(map, "file");
            p.Preview = Field(map, "preview");
            return p.Type == "video" || p.Type == "scene" || p.Type == "web" ? p : null;   // application: never
        }
        catch (Exception ex) { paperError = ex.Message; return null; }
    }

    static string paperError = "";
    static string paperReport = "";

    static List<Paper> FindPapers()
    {
        paperReport = "";
        List<Paper> found = new List<Paper>();
        try
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) { paperReport = "Steam was not found in the registry."; return found; }
            List<string> roots = new List<string>();
            roots.Add(Path.GetFullPath(steam));
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    roots.Add(Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\")));
            List<string> done = new List<string>();
            foreach (string root in roots)
            {
                string shop = Path.Combine(root, @"steamapps\workshop\content\431960");
                if (done.Contains(shop.ToLowerInvariant())) continue;
                done.Add(shop.ToLowerInvariant());
                if (!Directory.Exists(shop)) { paperReport += shop + ": not there\r\n"; continue; }
                int before = found.Count, all = 0;
                foreach (string folder in Directory.GetDirectories(shop))
                {
                    all++;
                    Paper p = ReadPaper(folder);
                    if (p != null) found.Add(p);
                }
                paperReport += shop + ": " + all + " folders, " + (found.Count - before) + " usable\r\n";
            }
        }
        catch (Exception ex) { paperReport += "Error: " + ex.Message; }
        found.Sort(delegate(Paper a, Paper b) { return string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase); });
        return found;
    }

    // "wepaper" is empty (off), a workshop folder, or a video file
    string PaperName()
    {
        string chosen = Get("wepaper");
        if (chosen == "") return "Off";
        if (File.Exists(chosen)) return Path.GetFileName(chosen);
        Paper p = ReadPaper(chosen);
        return p == null ? "Missing" : p.Title;
    }

    // Wallpaper folders are served under names made up on this PC. With a fixed name, a website opened
    // later in the same tab could ask for files in the folder, which may be the person's own video folder.
    static string LocalHost(string use)
    {
        string own = Get("wehost");
        if (own == "")
        {
            cfg["wehost"] = own = Guid.NewGuid().ToString("N");
            WriteCfg();
        }
        return use + "-" + own + ".sill";
    }

    static string PaperUrl(string folder, string name)
    {
        if (name == "" || !File.Exists(Path.Combine(folder, name))) return null;
        string[] parts = name.Split('/', '\\');
        for (int i = 0; i < parts.Length; i++) parts[i] = Uri.EscapeDataString(parts[i]);
        return "https://" + LocalHost("we") + "/" + string.Join("/", parts);
    }

    // Returns the <video> element for the home page, and sets the still background behind it
    string PaperHtml(CoreWebView2 core, ref string style)
    {
        string chosen = Get("wepaper"), folder, video = "", still = "";
        if (chosen == "") return "";
        if (File.Exists(chosen)) { folder = Path.GetDirectoryName(chosen); video = Path.GetFileName(chosen); }
        else
        {
            Paper p = ReadPaper(chosen);
            if (p == null) return "";
            folder = p.Folder;
            still = p.Preview;
            if (p.Type == "video") video = p.Media;
            if (p.Type == "web") video = p.Media;   // the page to load
        }
        string original = video == "" ? "" : Path.Combine(folder, video);
        core.SetVirtualHostNameToFolderMapping(LocalHost("we"), folder, CoreWebView2HostResourceAccessKind.Allow);
        string picture = PaperUrl(folder, still), source = PaperUrl(folder, video);
        // a copy already converted to a format the engine can draw
        string copy = original == "" ? "" : ConvertedPath(original);
        if (copy != "" && File.Exists(copy))
        {
            core.SetVirtualHostNameToFolderMapping(LocalHost("wc"), Path.GetDirectoryName(copy), CoreWebView2HostResourceAccessKind.Allow);
            source = "https://" + LocalHost("wc") + "/" + Path.GetFileName(copy);
        }
        style = "background:#101014";
        bool isWeb = chosen != "" && Directory.Exists(chosen) && ReadPaper(chosen).Type == "web";
        if (source == null && (picture == null || isWeb)) return "";
        // Auto fills the screen unless that would cut off much of the picture; then all of it
        // is shown over a blurred copy of itself
        string full = "position:fixed;inset:0;width:100%;height:100%;object-fit:cover";
        string under = picture == null ? "" : "<div style='position:fixed;inset:-60px;background:url(\"" + picture + "\") center/cover;filter:blur(30px) brightness(.6)'></div>" +
            "<img id=still src=\"" + picture + "\" style='" + full + "'>";
        string fit = "<script>function fit(e,w,h){if(!e||!w)return;var r=w/h/(innerWidth/innerHeight),m='" + Get("wallfit") +
            "';e.style.objectFit=m||(r>.75&&r<1.34?'cover':'contain')}" +
            "function all(){var i=document.getElementById('still'),b=document.getElementById('bg');" +
            "if(i){if(i.naturalWidth*2<innerWidth){" +
            // a small preview stays at most twice its size, centred on its blurred copy, not stretched to mush
            "var h=Math.min(innerHeight,i.naturalHeight*2),w=i.naturalWidth*h/i.naturalHeight;" +
            "i.style.cssText='position:fixed;left:'+(innerWidth-w)/2+'px;top:'+(innerHeight-h)/2+'px;width:'+w+'px;height:'+h+'px;border-radius:14px;box-shadow:0 18px 60px rgba(0,0,0,.45)'}" +
            "else fit(i,i.naturalWidth,i.naturalHeight)}if(b)fit(b,b.videoWidth,b.videoHeight)}" +
            "addEventListener('resize',all);addEventListener('load',all);document.addEventListener('loadedmetadata',all,true)</script>";
        // Reduce motion: the preview picture, or the first frame of a video file that has none
        if (On("calm"))
        {
            if (picture == null && source != null && !isWeb)
                return fit + "<video id=bg muted playsinline preload=auto src=\"" + source + "\" style='" + full + "'></video>";
            return under + fit;
        }
        if (source == null) return under + fit;
        // Chromium only starts sound after a "user gesture", so grant one to this page alone once it has loaded
        EventHandler<CoreWebView2NavigationCompletedEventArgs> wake = null;
        wake = delegate
        {
            core.NavigationCompleted -= wake;
            core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", "{\"expression\":\"window.p&&p()\",\"userGesture\":true}");
        };
        core.NavigationCompleted += wake;
        if (chosen != "" && Directory.Exists(chosen) && ReadPaper(chosen).Type == "web")
        {
            core.AddScriptToExecuteOnDocumentCreatedAsync(WebPaperScript);
            string page = source + (Get("wallmute") == "1" ? "#mute" : "");
            // clicks between the clock, search box and links reach the wallpaper; a hidden tab unloads it
            return "<style>body{align-items:flex-start}.wrap{pointer-events:none;margin-top:22px}.wrap form,.wrap a,.wrap .card,.wrap .goal{pointer-events:auto}</style>" +
                "<iframe id=bg allow=autoplay sandbox='allow-scripts allow-same-origin' style='position:fixed;inset:0;width:100%;height:100%;border:0'></iframe>" +
                "<script>var f=document.getElementById('bg'),u=\"" + page + "\";" +
                "function p(){var w=document.hidden?'about:blank':u;if(f.getAttribute('src')!==w)f.src=w}" +
                "document.addEventListener('visibilitychange',p);p()</script>";
        }
        if (copy != "" && !File.Exists(copy)) CheckPicture(core, original);
        string quiet = Get("wallmute") == "1" ? "true" : "false";
        // a hidden tab pauses the video; a format that will not play leaves the preview showing
        return under + fit + "<video id=bg muted loop autoplay playsinline crossorigin=anonymous src=\"" + source +
            "\" style='" + full + "'></video>" +
            "<script>var v=document.getElementById('bg'),s=document.getElementById('still');v.onerror=function(){v.remove();if(s)s.hidden=false};" +
            "v.onplaying=function(){if(s&&v.videoWidth)s.hidden=true};" +
            "function p(){if(document.hidden){v.pause();return}v.muted=" + quiet + ";v.play().catch(function(){v.muted=true;v.play()})}" +
            "document.addEventListener('visibilitychange',p);document.addEventListener('pointerdown',p);p()</script>";
    }

    // .NET gives a string a different GetHashCode on every run, so file names need their own
    static string StableKey(string text)
    {
        uint hash = 2166136261;   // FNV-1a
        foreach (char c in text) hash = unchecked((hash ^ c) * 16777619);
        return hash.ToString("x8");
    }

    static string ConvertedPath(string video)
    {
        if (video.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || !File.Exists(video)) return "";
        FileInfo info = new FileInfo(video);
        string key = StableKey(video.ToLowerInvariant() + info.Length);
        return Path.Combine(Dir, "wallcache", key + ".mp4");
    }

    bool converting;

    // Some videos play sound but draw nothing (or fail to load). Convert those once to H.264.
    async void CheckPicture(CoreWebView2 core, string original)
    {
        try
        {
            await System.Threading.Tasks.Task.Delay(4000);
            string state = await core.ExecuteScriptAsync("(function(){if(document.hidden)return 'later';var v=document.getElementById('bg');return v&&v.videoWidth?'ok':'blank'})()");
            if (state != "\"blank\"" || converting) return;
            string ffmpeg = Path.Combine(MediaTools, "ffmpeg.exe");
            if (!File.Exists(ffmpeg)) { Toast("This video needs converting. Get the download tools with the \u2b07 button first."); return; }
            converting = true;
            Toast("Converting this wallpaper once, please wait...");
            string copy = ConvertedPath(original), part = copy + ".part.mp4";
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            int code = await System.Threading.Tasks.Task.Run(delegate
            {
                var run = new System.Diagnostics.ProcessStartInfo(ffmpeg, "-y -v error -i \"" + original +
                    "\" -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -vf \"scale=trunc(min(1920\\,iw)/2)*2:-2\" -c:a aac \"" + part + "\"");
                run.UseShellExecute = false;
                run.CreateNoWindow = true;
                using (var p = System.Diagnostics.Process.Start(run)) { p.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; p.WaitForExit(); return p.ExitCode; }
            });
            converting = false;
            if (code != 0 || !File.Exists(part)) { Toast("Could not convert this video."); return; }
            if (File.Exists(copy)) File.Delete(copy);
            File.Move(part, copy);
            SetPaper(Get("wepaper"));   // reload open home tabs with the new copy
        }
        catch (Exception) { converting = false; }
    }

    // stands in for the functions Wallpaper Engine gives its web wallpapers; runs only inside them
    const string WebPaperScript = @"(function(){
if(!/^we-[0-9a-f]+\.sill$/.test(location.host)||window.sillPaper)return;window.sillPaper=1;
var none=function(){};
window.wallpaperRegisterAudioListener=function(cb){setInterval(function(){cb(new Array(128).fill(0))},33)};
['MediaStatus','MediaProperties','MediaThumbnail','MediaPlayback','MediaTimeline'].forEach(function(n){window['wallpaperRegister'+n+'Listener']=none});
window.wallpaperRequestRandomFileForProperty=none;
if(location.hash==='#mute'){
 var play=HTMLMediaElement.prototype.play;HTMLMediaElement.prototype.play=function(){this.muted=true;return play.call(this)};
 document.addEventListener('play',function(e){e.target.muted=true},true);
 var A=window.AudioContext;if(A)window.AudioContext=window.webkitAudioContext=class extends A{constructor(o){super(o);this.suspend()}resume(){return Promise.resolve()}};
}
addEventListener('load',function(){fetch('/project.json').then(function(r){return r.json()}).then(function(j){
 var l=window.wallpaperPropertyListener;if(!l)return;
 if(l.applyGeneralProperties)l.applyGeneralProperties({fps:30});
 if(l.applyUserProperties)l.applyUserProperties((j.general||{}).properties||{});
})})})();";

    string brightFor = null;
    bool brightClock, brightSearch;

    // how light the wallpaper is behind the clock (top left) and the search box (middle)
    void Brightness()
    {
        string chosen = Get("wepaper");
        if (chosen == brightFor) return;
        brightFor = chosen;
        brightClock = brightSearch = false;
        try
        {
            Paper p = Directory.Exists(chosen) ? ReadPaper(chosen) : null;
            if (p == null || p.Preview == "") return;
            using (Image full = Image.FromFile(Path.Combine(chosen, p.Preview)))
            using (Bitmap small = new Bitmap(full, 32, 32))
            {
                brightClock = Light(small, new Rectangle(0, 6, 11, 8));
                brightSearch = Light(small, new Rectangle(8, 13, 16, 6));
            }
        }
        catch (Exception) { }
    }

    static bool Light(Bitmap image, Rectangle part)
    {
        float sum = 0;
        for (int x = part.Left; x < part.Right; x++)
            for (int y = part.Top; y < part.Bottom; y++) sum += image.GetPixel(x, y).GetBrightness();
        return sum / (part.Width * part.Height) > 0.6f;
    }

    // a light see-through search bar; on bright wallpapers it gets dark text and a soft dark glow
    string PaperCss()
    {
        Brightness();
        string clock = brightClock ? "#t,#d,#g{color:#16161a!important;-webkit-text-fill-color:#16161a;text-shadow:0 0 14px rgba(255,255,255,.8)}"
            : "#t,#d,#g{color:#fff!important;-webkit-text-fill-color:#fff;text-shadow:0 1px 10px rgba(0,0,0,.55)}";
        // the goal sits in the middle, so it goes by what is behind the search box
        clock += brightSearch ? ".goal{color:#16161a!important;text-shadow:0 0 14px rgba(255,255,255,.8)}"
            : ".goal{color:#fff!important;text-shadow:0 1px 10px rgba(0,0,0,.55)}";
        string bar = brightSearch
            ? "form,.link,.card{background:rgba(255,255,255,.62)!important;color:#16161a!important;border:1px solid rgba(0,0,0,.14)!important;box-shadow:0 0 22px 3px rgba(0,0,0,.26)!important}" +
              "input,textarea{color:#16161a!important}input::placeholder,textarea::placeholder{color:rgba(0,0,0,.6)!important}"
            : "form,.link,.card{background:rgba(255,255,255,.12)!important;color:#fff!important;border:1px solid rgba(255,255,255,.24)!important;box-shadow:none!important}" +
              "input,textarea{color:#fff!important}input::placeholder,textarea::placeholder{color:rgba(255,255,255,.72)!important}";
        return "#t{font-weight:200!important}form{width:min(520px,80vw)!important;height:46px!important;border-radius:23px!important}" + clock + bar;
    }

    void SetPaper(string value)
    {
        cfg["wepaper"] = value;
        WriteCfg();
        foreach (Tab t in tabs)
            if (t.Page == null && Has(t) && t.View.CoreWebView2.DocumentTitle == "New tab") Wall(t.View.CoreWebView2);
    }

    // one wallpaper: its picture with rounded corners, the name under it
    void PaperTile(DrawListViewItemEventArgs e, ImageList pictures)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle all = e.Bounds;
        using (Brush back = new SolidBrush(Theme.Back)) g.FillRectangle(back, all);
        if (e.Item.Selected) Round(g, Theme.Glow, new Rectangle(all.X, all.Y, all.Width - 1, all.Height - 1), Ui.S(32));
        Size size = pictures.ImageSize;
        Rectangle art = new Rectangle(all.X + (all.Width - size.Width) / 2, all.Y + Ui.S(6), size.Width, size.Height);
        art.Height = Math.Max(1, Math.Min(art.Height, all.Height - Ui.S(30)));
        using (GraphicsPath round = Theme.Shape(art, Ui.S(20)))
        {
            GraphicsState before = g.Save();
            g.SetClip(round);
            int at = pictures.Images.IndexOfKey(e.Item.ImageKey);
            if (at >= 0) g.DrawImage(pictures.Images[at], art);
            else using (Brush none = new SolidBrush(Theme.Lift)) g.FillRectangle(none, art);
            g.Restore(before);
        }
        TextRenderer.DrawText(g, e.Item.Text, e.Item.ListView.Font, new Rectangle(all.X + Ui.S(4), art.Bottom + Ui.S(2), all.Width - Ui.S(8), all.Bottom - art.Bottom - Ui.S(2)),
            Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void PickPaper()
    {
        using (Form f = new Form())
        using (ImageList pictures = new ImageList())
        {
            f.Text = "Wallpaper Engine";
            f.Font = Font;
            f.ClientSize = new Size(Ui.S(640), Ui.S(460));
            f.StartPosition = FormStartPosition.CenterScreen;
            f.MinimizeBox = false;
            pictures.ColorDepth = ColorDepth.Depth32Bit;
            pictures.ImageSize = new Size(Math.Min(256, Ui.S(128)), Math.Min(256, Ui.S(128)));
            f.BackColor = Theme.Back;
            f.ForeColor = Theme.Ink;
            f.Shown += delegate { Dress(f); };
            ListView view = new ListView();
            view.Dock = DockStyle.Fill;
            view.BorderStyle = BorderStyle.None;
            view.BackColor = Theme.Back;
            view.ForeColor = Theme.Ink;
            view.OwnerDraw = true;
            view.HandleCreated += delegate { SetWindowTheme(view.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); };
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(view, true, null);
            view.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { PaperTile(e, pictures); };
            view.LargeImageList = pictures;
            view.MultiSelect = false;
            foreach (Paper p in FindPapers())
            {
                ListViewItem item = new ListViewItem(p.Title + (p.Type == "scene" ? " (still)" : p.Type == "web" ? " (web)" : ""));
                item.Tag = p.Folder;
                try
                {
                    using (Image image = Image.FromFile(Path.Combine(p.Folder, p.Preview)))
                        pictures.Images.Add(p.Folder, new Bitmap(image, pictures.ImageSize));
                    item.ImageKey = p.Folder;
                }
                catch (Exception) { }
                view.Items.Add(item);
            }
            string chosen = null;
            view.ItemActivate += delegate { chosen = (string)view.SelectedItems[0].Tag; f.Close(); };
            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Bottom;
            bar.AutoSize = true;
            bar.Padding = new Padding(Ui.S(8), Ui.S(8), Ui.S(8), Ui.S(8));
            Button off = Plain("Turn off", Ui.S(100)), file = Plain("Choose video file...", Ui.S(170));
            foreach (Button b in new Button[] { off, file })
            {
                b.Height = Ui.S(32);
                b.Margin = new Padding(Ui.S(4), 0, Ui.S(4), 0);
                b.TextAlign = ContentAlignment.MiddleCenter;
                b.BackColor = Theme.Lift;
                b.ForeColor = Theme.Ink;
            }
            off.Click += delegate { chosen = ""; f.Close(); };
            file.Click += delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Filter = "Videos|*.mp4;*.webm";
                    if (d.ShowDialog(f) == DialogResult.OK) { chosen = d.FileName; f.Close(); }
                }
            };
            Label hint = new Label();
            hint.AutoSize = true;
            hint.ForeColor = Theme.Muted;
            hint.Margin = new Padding(Ui.S(12), Ui.S(8), 0, 0);
            hint.Text = view.Items.Count == 0 ? "No Wallpaper Engine wallpapers found." : "Double-click a wallpaper to use it.";
            bar.Controls.Add(off);
            bar.Controls.Add(file);
            bar.Controls.Add(hint);
            f.Controls.Add(view);
            f.Controls.Add(bar);
            TextBox report = new TextBox();
            report.Multiline = true;
            report.ReadOnly = true;
            report.ScrollBars = ScrollBars.Both;
            report.WordWrap = false;
            report.BorderStyle = BorderStyle.None;
            report.BackColor = Theme.Lift;
            report.ForeColor = Theme.Muted;
            report.Dock = DockStyle.Fill;
            report.Text = paperReport;
            report.HandleCreated += delegate { SetWindowTheme(report.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); };
            Panel frame = new Panel();
            frame.Height = Ui.S(96);
            frame.Dock = DockStyle.Top;
            frame.Padding = new Padding(Ui.S(12), Ui.S(10), Ui.S(8), Ui.S(10));
            frame.Paint += delegate(object s, PaintEventArgs e)
            {
                Round(e.Graphics, Theme.Lift, new Rectangle(Ui.S(4), Ui.S(4), frame.Width - Ui.S(9), frame.Height - Ui.S(9)), Ui.S(24));
            };
            frame.Controls.Add(report);
            f.Controls.Add(frame);
            f.ShowDialog(this);
            if (chosen != null) SetPaper(chosen);
        }
    }
}
