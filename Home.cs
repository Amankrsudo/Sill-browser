// The home page (new tab) and picking its background.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

partial class Browser
{
    // the chosen background as CSS, any wallpaper layers over it, and whether text on it must be light
    void Backdrop(CoreWebView2 core, out string kind, out string style, out string paper, out bool dark)
    {
        kind = Get("wall");
        string picture = Path.Combine(Dir, "wall", "picture");
        style = "background:" + ColorTranslator.ToHtml(Theme.Back);
        if (kind == "colour") style = "background:" + ColorTranslator.ToHtml(Theme.Accent);
        int gradient = Array.IndexOf(WallKeys, kind) - 2;
        if (gradient >= 0 && gradient < Gradients.Length) style = "background:" + Gradients[gradient];
        if (kind == "solid" && Get("wallcolour") != "") style = "background:" + Get("wallcolour");
        if (kind == "picture" && File.Exists(picture))
        {
            core.SetVirtualHostNameToFolderMapping(LocalHost("wall"), Path.GetDirectoryName(picture), CoreWebView2HostResourceAccessKind.DenyCors);
            style = "background:url(https://" + LocalHost("wall") + "/picture) center/cover";
        }
        paper = PaperHtml(core, ref style);
        if (paper != "") kind = "paper";
        else if (Get("wepaper") != "" && style.Contains(LocalHost("we"))) kind = "paper";
        dark = Theme.Dark || kind != "";
        if (kind == "solid" && Get("wallcolour") != "") dark = !Bright(ColorTranslator.FromHtml(Get("wallcolour")));
    }

    void Wall(CoreWebView2 core)
    {
        string kind, style, paper;
        bool dark;
        Backdrop(core, out kind, out style, out paper, out dark);
        string action = Engines[engine * 2 + 1];
        action = action.Substring(0, action.IndexOf('?'));
        string ink = dark ? "#f4f4f6" : "#1b1c20";
        string mute = dark ? "rgba(244,244,246,.6)" : "rgba(27,28,32,.58)";
        string field = dark ? "rgba(255,255,255,.08)" : "rgba(255,255,255,.8)";
        string edge = dark ? "rgba(255,255,255,.14)" : "rgba(27,28,32,.1)";
        string accent = ColorTranslator.ToHtml(Theme.Accent);
        string glow = "rgba(" + Theme.Accent.R + "," + Theme.Accent.G + "," + Theme.Accent.B + ",.26)";
        string ring = "rgba(" + Theme.Accent.R + "," + Theme.Accent.G + "," + Theme.Accent.B + ",.22)";
        bool dash = Get("homestyle") == "dashboard", focus = Get("homestyle") == "focus";
        string links = On("nolinks") || focus ? "" : HomeLinks();
        core.NavigateToString("<!doctype html><meta charset=utf-8><title>New tab</title><style>" +
            "*{box-sizing:border-box}html,body{height:100%}" +
            "body{margin:0;overflow:hidden;display:flex;align-items:center;justify-content:center;font-family:'Segoe UI Variable Display','Segoe UI',sans-serif;color:" + ink + ";" + style + "}" +
            ".glow{position:fixed;inset:-30%;pointer-events:none;background:radial-gradient(circle at 50% 42%," + (Theme.Black || kind == "solid" ? "transparent" : glow) + ",transparent 56%)}" +
            ".wrap{position:relative;display:flex;flex-direction:column;align-items:center;gap:20px}" +
            "#t{font-weight:200;font-size:92px;line-height:1;letter-spacing:-3px;margin:0;text-shadow:0 4px 28px rgba(0,0,0,.22)}" +
            "#g{font-size:20px;margin-bottom:-10px;color:" + mute + "}" +
            "#d{font-size:14px;letter-spacing:.3px;color:" + mute + ";margin-top:-12px}" +
            "form{display:flex;align-items:center;gap:12px;width:min(620px,84vw);height:54px;padding:0 20px;border-radius:27px;background:" + field + ";" +
            "border:1px solid " + edge + ";box-shadow:0 12px 34px rgba(0,0,0,.18);transition:border-color .15s,box-shadow .15s}" +
            "form:focus-within{border-color:" + accent + ";box-shadow:0 12px 34px rgba(0,0,0,.2),0 0 0 4px " + ring + "}" +
            "svg{flex:none;opacity:.55}" +
            "input{flex:1;min-width:0;border:0;outline:0;background:transparent;color:" + ink + ";font:16px 'Segoe UI',sans-serif}" +
            "input::placeholder{color:" + mute + "}" +
            ".links{display:flex;flex-wrap:wrap;justify-content:center;gap:10px;max-width:min(680px,86vw)}" +
            ".link{display:flex;align-items:center;gap:9px;padding:7px 14px 7px 7px;border-radius:14px;text-decoration:none;color:" + ink + ";" +
            "background:" + field + ";border:1px solid transparent;font-size:13px;transition:transform .12s,border-color .12s}" +
            ".link:hover{border-color:" + edge + ";transform:translateY(-1px)}" +
            ".link span{flex:none;width:24px;height:24px;border-radius:7px;display:flex;align-items:center;justify-content:center;" +
            "font-weight:600;font-size:12px;background:" + accent + ";color:#fff}" +
            ".link i{font-style:normal;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}" +
            (dash ? CardCss(field, edge, accent) : focus ? GoalCss(accent) : "") + HomeCss() + (paper == "" ? "" : ".glow{display:none}" +
                PaperCss() + "") + SolidCss(paper != "" ? brightSearch : !dark) + CalmCss() + StyleCss(Get("homestyle"), kind == "", Num("clockpos", 0) == 1, Get("speedshow")) + FaceCss(Get("clockface"), Num("clockpos", 0) == 1) + "</style>" + paper + "<div class=glow></div><div class=wrap>" + (On("greet") ? "<div id=g></div>" : "") + "<h1 id=t></h1><div id=d></div>" + (focus ? GoalHtml() : "") +
            (On("nosearch") ? "" : "<form action='" + action + "'><svg width=18 height=18 viewBox='0 0 24 24' fill=none stroke=currentColor stroke-width=2 stroke-linecap=round>" +
            "<circle cx=11 cy=11 r=7 /><path d='m20 20-3.5-3.5' /></svg>" +
            "<input name=q placeholder='Search " + Engines[engine * 2] + "' autocomplete=off spellcheck=false></form>") +
            (links == "" ? "" : "<div class=links>" + links + "</div>") +
            (dash ? CardHtml() : "") +
            "</div><script>var t=document.getElementById('t'),d=document.getElementById('d'),K='" + Get("clockface") + "';" + FaceJs + "function c(){var n=new Date();" +
            "var g=document.getElementById('g'),h=n.getHours();if(g)g.textContent=h<5?'Good night':h<12?'Good morning':h<17?'Good afternoon':'Good evening';" +
            "if(K)t.innerHTML=face(n,K);else t.textContent=n.toLocaleTimeString([],{hour:'2-digit',minute:'2-digit',hour12:false});" +
            "d.textContent=n.toLocaleDateString([],{weekday:'long',day:'numeric',month:'long'})}c();setInterval(c,1000)</script>");
    }

    // new tab backgrounds: the saved value, the menu name, and for gradients the CSS
    static readonly string[] WallKeys = { "", "colour", "aurora", "sunset", "ocean", "nebula", "ember", "solid", "picture" };
    static readonly string[] WallNames = { "None", "Accent colour", "Aurora", "Sunset", "Ocean", "Nebula", "Ember", "Solid colour...", "Picture..." };
    static readonly string[] Gradients = {
        "linear-gradient(150deg,#0b1026,#12485a 55%,#1f8a70)",
        "linear-gradient(160deg,#1d1438,#7a2f62 55%,#d9734e)",
        "linear-gradient(170deg,#061325,#0d3b66 55%,#1b7a9c)",
        "radial-gradient(circle at 25% 20%,#4b2a7b,transparent 55%),radial-gradient(circle at 80% 75%,#14506e,transparent 55%),#0c0a1d",
        "linear-gradient(155deg,#160b0b,#5c1f1f 55%,#b4532a)" };

    // extra CSS for the chosen home style; "" is the classic look and adds nothing
    static string StyleCss(string look, bool plain, bool cornerClock, string show)
    {
        if (look == "minimal")
            return ".link{padding:5px 12px!important;opacity:.85}.link span{display:none}.link:hover{opacity:1}" +
                (plain ? ".link{background:transparent!important}" : "");
        if (look == "speed")
            return (cornerClock ? "" : "#t{font-size:64px}") +
                ".links{max-width:min(708px,90vw)}" +
                ".link{flex-direction:column;justify-content:center;width:108px;height:98px;padding:8px;border-radius:20px}" +
                ".link span{width:40px;height:40px;border-radius:13px;font-size:17px}.link i{max-width:92px}" +
                ".link span.logo{background:rgba(255,255,255,.16)}.link img{width:28px;height:28px;object-fit:contain;border-radius:7px}" +
                (show == "logo" ? ".link i{display:none}.link{width:84px;height:84px}" : "") +
                (show == "name" ? ".link span{display:none}.link{width:132px;height:54px}" : "");
        if (look == "dashboard")
            return (cornerClock ? "@media(max-width:1100px){.wrap{padding-top:170px!important}}" : "#t{font-size:60px}") +
                "body{overflow:auto;align-items:safe center}.wrap{gap:18px;padding:18px 0}" +
                ".link span.logo{background:rgba(255,255,255,.16)}.link img{width:18px;height:18px;object-fit:contain;border-radius:4px}";
        if (look == "focus")
            return (cornerClock ? "" : "#t{font-size:124px}#d{font-size:17px;margin-top:-4px}") +
                "body{overflow:auto;align-items:safe center}.wrap{gap:18px;padding:18px 0}#g{font-size:27px;margin-bottom:-4px}" +
                "form{width:min(440px,80vw);height:46px;border-radius:23px;opacity:.7}form:hover,form:focus-within{opacity:1}";
        return "";
    }

    // the tall faces need the date moved down when the clock sits in the corner
    static string FaceCss(string face, bool cornerClock)
    {
        if (!cornerClock) return "";
        if (face == "flip") return "#d{top:106px}";
        return face == "analog" || face == "classic" || face == "ring" || face == "stack" ? "#d{top:146px}" : "";
    }

    // draws the chosen clock face into the big clock; sizes are in em so it follows the clock's size
    const string FaceJs = @"function face(n,k){
var h=n.getHours(),m=n.getMinutes(),p=function(v){return(v<10?'0':'')+v},s=p(h)+':'+p(m),out='',i,x;
var svg=function(box,size,body){return '<svg viewBox=""0 0 '+box+'"" style=""display:block;margin:0 auto;opacity:1;'+size+'"">'+body+'</svg>'};
var line=function(a,from,to,w,o){var r=a*Math.PI/180;return '<line x1='+(50+from*Math.sin(r))+' y1='+(50-from*Math.cos(r))+' x2='+(50+to*Math.sin(r))+' y2='+(50-to*Math.cos(r))+' stroke=currentColor stroke-width='+w+' stroke-opacity='+o+' stroke-linecap=round />'};
if(k==='analog'||k==='classic'){
out='<circle cx=50 cy=50 r=48 fill=""rgba(128,128,128,.16)"" stroke=currentColor stroke-opacity=.4 />';
for(i=0;i<12;i++)if(k==='analog'||i%3)out+=line(i*30,40,44,i%3?1:2,.7);
if(k==='classic')[['XII',50,15],['III',86,53.5],['VI',50,91],['IX',14,53.5]].forEach(function(t){out+='<text x='+t[1]+' y='+t[2]+' text-anchor=middle fill=currentColor style=""font:10px Georgia,serif;letter-spacing:0"">'+t[0]+'</text>'});
out+=line((h%12+m/60)*30,0,24,3.6,1)+line(m*6,0,36,2.2,1)+'<circle cx=50 cy=50 r=2.8 fill=currentColor />';
return svg('100 100','width:1.9em;height:1.9em',out)}
if(k==='ring')return svg('100 100','width:2em;height:2em','<circle cx=50 cy=50 r=46 fill=none stroke=currentColor stroke-opacity=.18 stroke-width=4 />'+
'<circle cx=50 cy=50 r=46 fill=none stroke=currentColor stroke-width=4 stroke-linecap=round stroke-dasharray=""'+(289*m/60)+' 289"" transform=""rotate(-90 50 50)"" />'+
'<text x=50 y=59 text-anchor=middle fill=currentColor style=""font:300 25px Segoe UI,sans-serif;letter-spacing:0"">'+s+'</text>');
if(k==='flip'){for(i=0;i<s.length;i++)out+=s[i]===':'?'<span style=""opacity:.6;margin:0 .04em"">:</span>':
'<b style=""display:inline-block;width:.74em;margin:0 .03em;padding:.1em 0;border-radius:.14em;font-weight:600;letter-spacing:0;background:linear-gradient(rgba(127,127,127,.34) 49%,rgba(0,0,0,.4) 49% 51%,rgba(127,127,127,.22) 51%)"">'+s[i]+'</b>';
return out}
if(k==='pixel'){var F=['111101101101111','010110010010111','111001111100111','111001111001111','101101111001001','111100111001111','111100111101111','111001001001001','111101111101111','111101111001111'];
x=0;var dot=function(cx,cy){out+='<rect x='+cx+' y='+cy+' width=.86 height=.86 fill=currentColor />'};
for(i=0;i<s.length;i++){if(s[i]===':'){dot(x,1);dot(x,3);x+=2;continue}var bits=F[+s[i]];for(var b=0;b<15;b++)if(bits[b]==='1')dot(x+b%3,Math.floor(b/3));x+=4}
return svg((x-1)+' 5','height:.85em;width:'+((x-1)*.17)+'em',out)}
if(k==='stack')return '<span style=""display:block;font-weight:800;line-height:.88;letter-spacing:-.03em"">'+p(h)+'</span><span style=""display:block;font-weight:800;line-height:.88;letter-spacing:-.03em;opacity:.55"">'+p(m)+'</span>';
return s}
";

    // site logos come from the sites themselves and are kept on this PC: no logo service is asked
    static string IconDir() { return Path.Combine(Path.GetDirectoryName(Saved("history")), "icons"); }

    static string IconName(string url)
    {
        string host = Host(url).ToLower();
        if (host.StartsWith("www.")) host = host.Substring(4);
        return host == "" || host.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? "" : host + ".png";
    }

    void KeepIcon(string url, Image icon)
    {
        string name = IconName(url);
        if (secret || icon == null || name == "") return;
        try { Directory.CreateDirectory(IconDir()); icon.Save(Path.Combine(IconDir(), name), System.Drawing.Imaging.ImageFormat.Png); }
        catch (Exception) { }   // the letter is shown instead
    }

    // the large logo, when there is one, replaces the small tab icon on the home page
    static string LogoFile(string url)
    {
        string name = IconName(url);
        return name == "" ? "" : Path.Combine(IconDir(), name.Substring(0, name.Length - 4) + ".logo");
    }

    static string IconData(string url)
    {
        string name = IconName(url);
        if (name == "") return "";
        try
        {
            string file = LogoFile(url);
            if (!File.Exists(file)) file = Path.Combine(IconDir(), name);
            if (!File.Exists(file)) return "";
            byte[] data = File.ReadAllBytes(file);
            return "data:" + LogoType(data) + ";base64," + Convert.ToBase64String(data);
        }
        catch (Exception) { return ""; }
    }

    static bool IsSvg(byte[] data)
    {
        string start = System.Text.Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 1000)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n').ToLower();
        return start.StartsWith("<svg") || (start.StartsWith("<") && !start.StartsWith("<!doctype html") && !start.StartsWith("<html") && start.Contains("<svg"));
    }

    static bool IsWebp(byte[] data) { return data.Length > 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'E'; }

    static string LogoType(byte[] data) { return IsSvg(data) ? "image/svg+xml" : IsWebp(data) ? "image/webp" : "image/png"; }

    // a downloaded logo made ready to keep, or null when it is not a picture or too small to look sharp.
    // They stay small because the whole home page has to fit in one 2 MB string.
    static byte[] LogoBytes(byte[] raw)
    {
        if (raw == null || raw.Length < 16) return null;
        try
        {
            if (IsSvg(raw) || IsWebp(raw)) return raw.Length <= 40000 ? raw : null;
            using (Image picture = ReadPicture(raw))
            {
                int w = picture.Width, h = picture.Height;
                if (w < 48 || h < 48 || w > 2048 || h > 2048 || Math.Max(w, h) > Math.Min(w, h) * 1.1) return null;
                int size = Math.Min(128, Math.Max(w, h));
                using (Bitmap small = new Bitmap(size, size))
                {
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(picture, new Rectangle(0, 0, size, size));
                    }
                    using (MemoryStream png = new MemoryStream())
                    {
                        small.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                        return png.ToArray();
                    }
                }
            }
        }
        catch (Exception) { return null; }
    }

    // an .ico holds several sizes: take the largest one
    static Image ReadPicture(byte[] raw)
    {
        if (raw[0] != 0 || raw[1] != 0 || raw[2] != 1 || raw[3] != 0) return Image.FromStream(new MemoryStream(raw));
        int best = -1, side = 0, bits = 0;
        for (int i = 0; i < BitConverter.ToUInt16(raw, 4); i++)
        {
            int at = 6 + i * 16, width = raw[at] == 0 ? 256 : raw[at], depth = BitConverter.ToUInt16(raw, at + 6);
            if (width > side || (width == side && depth > bits)) { best = at; side = width; bits = depth; }
        }
        int length = BitConverter.ToInt32(raw, best + 8), offset = BitConverter.ToInt32(raw, best + 12);
        byte[] one = new byte[length];
        Array.Copy(raw, offset, one, 0, length);
        if (one.Length > 8 && one[0] == 0x89 && one[1] == 'P') return Image.FromStream(new MemoryStream(one));
        MemoryStream single = new MemoryStream();
        single.Write(new byte[] { 0, 0, 1, 0, 1, 0 }, 0, 6);
        single.Write(raw, best, 12);
        single.Write(BitConverter.GetBytes(22), 0, 4);
        single.Write(one, 0, one.Length);
        single.Position = 0;
        using (Icon icon = new Icon(single, side, side)) return icon.ToBitmap();
    }

    // the logo addresses a page offers, best first
    const string LogoJs = @"(function(){var out=[],add=function(u,s){out.push([u,s])};
document.querySelectorAll('link[rel][href]').forEach(function(l){var r=' '+l.rel.toLowerCase()+' ',n=parseInt(l.getAttribute('sizes'),10)||0;
if(r.indexOf(' apple-touch-icon ')>=0||r.indexOf(' apple-touch-icon-precomposed ')>=0)add(l.href,400+Math.min(n,256)/10);
else if(r.indexOf(' icon ')>=0){if(/svg/i.test(l.type)||/\.svg(\?|$)/i.test(l.href))add(l.href,700);else if(n>=48)add(l.href,500+Math.min(n,256)/10);else if(!n)add(l.href,200)}});
var m=document.querySelector('meta[itemprop=image]');if(m&&m.content)try{add(new URL(m.content,location.href).href,300)}catch(e){}
add(location.origin+'/apple-touch-icon.png',100);add(location.origin+'/favicon.ico',50);
return out.sort(function(a,b){return b[1]-a[1]}).map(function(x){return x[0]})})()";

    readonly HashSet<string> logoTried = new HashSet<string>();

    // once a site on Home or in bookmarks has loaded, fetch its large logo from the site itself
    async void FetchLogo(CoreWebView2 core, string url)
    {
        string name = IconName(url);
        if (secret || core == null || name == "" || !url.StartsWith("https://")) return;
        if (!HomeSites().Exists(delegate(string u) { return IconName(u) == name; }) && !marks.Exists(delegate(string u) { return IconName(u) == name; })) return;
        try
        {
            string file = LogoFile(url);
            if (File.Exists(file) && (DateTime.Now - File.GetLastWriteTime(file)).TotalDays < 7) return;
            if (!logoTried.Add(name)) return;
            List<string> found = Js.Read<List<string>>(await core.ExecuteScriptAsync(LogoJs));
            string agent = core.Settings.UserAgent;
            byte[] logo = await Task.Run(delegate { return BestLogo(found, agent); });
            if (logo == null) return;
            Directory.CreateDirectory(IconDir());
            File.WriteAllBytes(file, logo);
        }
        catch (Exception) { }   // the small icon or the letter is shown instead
    }

    static byte[] BestLogo(List<string> addresses, string agent)
    {
        List<string> tried = new List<string>();
        foreach (string address in addresses)
        {
            if (address == null || tried.Contains(address)) continue;
            if (tried.Count == 6) break;
            tried.Add(address);
            byte[] logo = LogoBytes(FetchBytes(address, agent));
            if (logo != null) return logo;
        }
        return null;
    }

    // a small https download; the address comes from a web page, so size and time are limited
    static byte[] FetchBytes(string address, string agent)
    {
        try
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != "https" || uri.IsLoopback) return null;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent = agent;
            request.Timeout = 8000;
            request.ReadWriteTimeout = 8000;
            request.MaximumAutomaticRedirections = 5;
            DateTime stop = DateTime.UtcNow.AddSeconds(15);
            using (WebResponse response = request.GetResponse())
            using (Stream body = response.GetResponseStream())
            using (MemoryStream all = new MemoryStream())
            {
                if (response.ResponseUri.Scheme != "https") return null;
                byte[] part = new byte[8192];
                int got;
                while ((got = body.Read(part, 0, part.Length)) > 0)
                {
                    all.Write(part, 0, got);
                    if (all.Length > 1 << 20 || DateTime.UtcNow > stop) return null;
                }
                return all.ToArray();
            }
        }
        catch (Exception) { return null; }
    }

    // after clearing data, keep logos only for sites on Home and in bookmarks
    void ForgetIcons()
    {
        List<string> keep = new List<string>();
        foreach (string url in HomeSites()) keep.Add(IconName(url));
        foreach (string url in marks) keep.Add(IconName(url));
        try
        {
            if (Directory.Exists(IconDir()))
                foreach (string file in Directory.GetFiles(IconDir()))
                    if (!keep.Contains(Path.GetFileNameWithoutExtension(file) + ".png")) File.Delete(file);
        }
        catch (Exception) { }
    }

    // bright backgrounds need dark text
    static bool Bright(Color c) { return c.R * 299 + c.G * 587 + c.B * 114 > 150000; }

    string WallName()
    {
        int at = Array.IndexOf(WallKeys, Get("wall"));
        return at < 0 ? "None" : WallNames[at].TrimEnd('.');
    }

    void WallMenu(Action done)
    {
        ContextMenuStrip m = new ContextMenuStrip();
        for (int i = 0; i < WallKeys.Length; i++)
        {
            string key = WallKeys[i];
            Item(m.Items, WallNames[i], delegate { PickWall(key); done(); }).Checked = Get("wall") == key;
        }
        Present(m);
    }

    // false when a colour or picture dialog was cancelled
    bool PickWall(string key)
    {
        if (key == "solid")
        {
            Color picked = Get("wallcolour") != "" ? ColorTranslator.FromHtml(Get("wallcolour")) : Theme.Accent;
            if (!PickColour(ref picked)) return false;
            cfg["wallcolour"] = HexText(picked);
            cfg["wall"] = "solid";
            return true;
        }
        if (key != "picture") { cfg["wall"] = key; return true; }
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp";
            if (d.ShowDialog(this) != DialogResult.OK) return false;
            Directory.CreateDirectory(Path.Combine(Dir, "wall"));
            File.Copy(d.FileName, Path.Combine(Dir, "wall", "picture"), true);
            cfg["wall"] = "picture";
        }
        return true;
    }
}
