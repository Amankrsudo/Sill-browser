// The welcome screen: shown once on a new install, and from Settings afterwards.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using Microsoft.Web.WebView2.Core;

partial class Browser
{
    bool firstRun;      // nothing saved yet when Sill started
    int welcomeStep;

    // its own key: this page shows the wallpaper, so it is given nothing but these choices
    readonly string welcomeKey = Guid.NewGuid().ToString("N");

    void OpenWelcome()
    {
        welcomeStep = 0;
        OpenPage("welcome");
    }

    void RenderWelcome(Tab t)
    {
        t.View.CoreWebView2.NavigateToString(WelcomeHtml(t.View.CoreWebView2));
    }

    // one choice made on the page; anything not listed here is ignored
    void WelcomeChoice(Tab t, string what, string value)
    {
        if (t.Page != "welcome" || !Has(t)) return;
        int number;
        if (!int.TryParse(value, out number)) number = -1;
        if (what == "step") { if (number >= 0 && number < 4) welcomeStep = number; return; }
        if (what == "done") { FinishWelcome(t); return; }
        if (what == "theme") { if (number < 0 || number > 7) return; cfg["light"] = value; }
        else if (what == "accent") { if (number < 0 || number >= Accents.Length) return; cfg["accent"] = value; }
        else if (what == "style")
        {
            if (Array.IndexOf(new string[] { "", "minimal", "speed", "dashboard", "focus" }, value) < 0) return;
            cfg["homestyle"] = value;
        }
        else if (what == "wall")
        {
            if (Array.IndexOf(WallKeys, value) < 0 || !PickWall(value)) return;
            cfg["wepaper"] = "";   // a Wallpaper Engine wallpaper would hide the one just picked
        }
        else if (what == "paper") PickPaper();
        else if (what == "import") Import();
        else return;
        Apply();
        if (Has(t)) RenderWelcome(t);
    }

    // the welcome tab turns into an ordinary new tab
    void FinishWelcome(Tab t)
    {
        t.Page = t.Own = null;
        SetPaper(Get("wepaper"));   // saves, and redraws any other home tabs
        Wall(t.View.CoreWebView2);
        if (t == current) address.Text = ShownText(t);
    }

    static string Choice(string what, string value, bool on, string inside, string css)
    {
        return "<button class='" + css + (on ? " on" : "") + "' data-what='" + what + "' data-value='" + value + "' aria-pressed=" +
            (on ? "true" : "false") + ">" + inside + "</button>";
    }

    static string Swatch(Color c) { return ColorTranslator.ToHtml(c); }

    string WelcomeHtml(CoreWebView2 core)
    {
        string kind, style, paper;
        bool dark;
        Backdrop(core, out kind, out style, out paper, out dark);
        Brightness();
        bool light = paper != "" ? brightSearch : !dark;
        string ink = light ? "#16161a" : "#f4f4f6";
        string mute = light ? "rgba(22,22,26,.66)" : "rgba(244,244,246,.7)";
        string glass = light ? "rgba(255,255,255,.66)" : paper != "" ? "rgba(18,18,24,.3)" : "rgba(255,255,255,.08)";
        string chip = light ? "rgba(0,0,0,.05)" : "rgba(255,255,255,.09)";
        string edge = light ? "rgba(0,0,0,.13)" : "rgba(255,255,255,.18)";
        // the same soft dark glow as the search bar over a bright wallpaper
        string shadow = light && paper != "" ? "0 0 26px 4px rgba(0,0,0,.24)" : "0 18px 50px rgba(0,0,0,.2)";
        string accent = ColorTranslator.ToHtml(Theme.Accent);
        string onAccent = Theme.Accent.GetBrightness() > 0.65f ? "#000" : "#fff";

        string blur = "backdrop-filter:blur(28px) saturate(1.2)";
        if (On("opaque"))
        {
            glass = light ? "#ffffff" : Theme.Dark ? Swatch(Theme.Lift) : "#2a2a30";
            blur = "";
        }

        StringBuilder themes = new StringBuilder();
        string[] themeNames = { "Dark", "Black", "Light", "Midnight", "Forest", "Plum", "Mocha", "Slate" };
        string[] themeKeys = { "0", "2", "1", "3", "4", "5", "6", "7" };
        string now = Get("light") == "" ? "0" : Get("light");
        for (int i = 0; i < themeKeys.Length; i++)
        {
            Color sample = i == 0 ? Color.FromArgb(40, 40, 44) : i == 1 ? Color.Black : i == 2 ? Color.FromArgb(243, 243, 245) : Tints[i - 3];
            themes.Append(Choice("theme", themeKeys[i], now == themeKeys[i], "<i style='background:" + Swatch(sample) + "'></i>" + themeNames[i], "chip"));
        }

        StringBuilder dots = new StringBuilder();
        for (int i = 0; i < Accents.Length; i++)
            dots.Append("<button class='dot" + (Num("accent", 0) % Accents.Length == i ? " on" : "") + "' data-what=accent data-value=" + i +
                " title='" + AccentNames[i] + "' aria-label='" + AccentNames[i] + "' style='background:" + Swatch(Accents[i]) + "'></button>");

        StringBuilder looks = new StringBuilder();
        string[] lookKeys = { "", "minimal", "speed", "dashboard", "focus" };
        string[] lookNames = { "Classic", "Minimal", "Speed dial", "Dashboard", "Focus" };
        string[] lookText = { "Clock, search and shortcuts", "Shortcuts as plain names", "Large tiles with site logos",
            "To-do list and notes", "Big clock and a goal for today" };
        for (int i = 0; i < lookKeys.Length; i++)
            looks.Append(Choice("style", lookKeys[i], Get("homestyle") == lookKeys[i], "<b>" + lookNames[i] + "</b><small>" + lookText[i] + "</small>", "tile"));

        bool engine = Get("wepaper") != "";
        StringBuilder walls = new StringBuilder();
        for (int i = 0; i < WallKeys.Length; i++)
        {
            string key = WallKeys[i];
            int gradient = i - 2;
            string fill = key == "colour" ? accent : gradient >= 0 && gradient < Gradients.Length ? Gradients[gradient] :
                key == "solid" && Get("wallcolour") != "" ? Html(Get("wallcolour")) : key == "" ? Swatch(Theme.Back) : chip;
            walls.Append(Choice("wall", key, !engine && Get("wall") == key,
                "<i style='background:" + fill + "'></i>" + WallNames[i].TrimEnd('.'), "swatch"));
        }

        int saved = marks.Count;
        string[] pages = {
            "<h1>Welcome to Sill</h1><p>Pick a look. You can change all of this later in Settings.</p>" +
                "<h2>Theme</h2><div class=row>" + themes + "</div><h2>Accent colour</h2><div class=row>" + dots + "</div>",
            "<h1>Home page</h1><p>This is what a new tab shows.</p><div class=grid>" + looks + "</div>",
            "<h1>Background</h1><p>Pick one for your new tabs.</p><div class=grid>" + walls + "</div>" +
                "<h2>Wallpaper Engine (optional)</h2><div class=row>" +
                Choice("paper", "", engine, engine ? Html(PaperName()) : "Choose a wallpaper", "chip wide") + "</div>",
            "<h1>Bookmarks</h1><p>Bring them over from Chrome, Edge or Brave.</p><div class=row>" +
                Choice("import", "", false, "Import bookmarks", "chip") + "</div>" +
                "<p class=note>" + (saved == 0 ? "No bookmarks in Sill yet." : saved == 1 ? "1 bookmark in Sill." : saved + " bookmarks in Sill.") + "</p>" };

        StringBuilder steps = new StringBuilder();
        for (int i = 0; i < pages.Length; i++) steps.Append("<section" + (i == welcomeStep ? "" : " hidden") + ">" + pages[i] + "</section>");

        return "<!doctype html><meta charset=utf-8><title>Welcome</title><style>" +
            "*{box-sizing:border-box}html{color-scheme:" + (light ? "light" : "dark") + "}html,body{height:100%}" +
            "body{margin:0;overflow:hidden;font:14px 'Segoe UI Variable Text','Segoe UI',sans-serif;" + style + "}" +
            ".stage{position:fixed;inset:0;overflow:auto;display:flex;justify-content:center;align-items:safe center;padding:18px}" +
            // corners stay concentric: 32 outside, 20 of space, 12 inside
            ".panel{width:min(620px,100%);flex:none;margin:auto;padding:20px;border-radius:32px;color:" + ink + ";background:" + glass + ";" +
            "border:1px solid " + edge + ";box-shadow:" + shadow + ";" + blur + "}" +
            "section{min-height:330px;padding:8px 8px 0}section[hidden]{display:none}" +
            "h1{margin:0 0 4px;font-size:28px;font-weight:300;letter-spacing:-.4px}" +
            "h2{margin:18px 0 9px;font-size:13px;font-weight:600}" +
            "p{margin:0 0 18px;color:" + mute + "}p.note{margin-top:14px}" +
            ".row{display:flex;flex-wrap:wrap;gap:8px}" +
            ".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(168px,1fr));gap:8px}" +
            "button{font:inherit;color:inherit;cursor:pointer;border:0;border-radius:12px;background:" + chip + "}" +
            "button:hover{box-shadow:0 0 0 1px " + edge + "}" +
            "button.on{box-shadow:0 0 0 2px " + accent + "}" +
            "button:focus-visible{outline:2px solid " + accent + ";outline-offset:3px}" +
            ".chip,.swatch{display:flex;align-items:center;gap:9px;height:38px;padding:0 13px}" +
            ".chip i,.swatch i{flex:none;width:18px;height:18px;border-radius:6px;border:1px solid " + edge + "}" +
            ".wide{max-width:100%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;display:block}" +
            ".dot{width:30px;height:30px;border-radius:50%}" +
            ".dot.on{box-shadow:0 0 0 2px " + ink + "}" +
            ".tile{display:flex;flex-direction:column;align-items:flex-start;gap:3px;padding:13px;text-align:left}" +
            ".tile b{font-weight:600}.tile small{font-size:12px;color:" + mute + "}" +
            "footer{display:flex;align-items:center;gap:8px;margin-top:20px}" +
            "footer button{height:38px;padding:0 18px}" +
            "#skip{background:transparent;color:" + mute + "}" +
            "#next{background:" + accent + ";color:" + onAccent + "}" +
            ".dots{flex:1;display:flex;justify-content:center;gap:7px}" +
            ".dots span{width:7px;height:7px;border-radius:4px;background:" + edge + "}.dots span.on{width:20px;background:" + accent + "}" +
            "#back[hidden]{display:none}" +
            "</style>" + paper + "<div class=stage><main class=panel>" + steps +
            "<footer><button id=skip>Skip</button><div class=dots><span></span><span></span><span></span><span></span></div>" +
            "<button id=back>Back</button><button id=next>Next</button></footer></main></div><script>(function(){" +
            "var at=" + welcomeStep + ",all=document.querySelectorAll('section'),marks=document.querySelectorAll('.dots span')," +
            "back=document.getElementById('back'),next=document.getElementById('next');" +
            "function send(what,value){chrome.webview.postMessage('" + welcomeKey + "|'+what+'|'+value)}" +
            "function show(){all.forEach(function(s,i){s.hidden=i!==at});marks.forEach(function(m,i){m.className=i===at?'on':''});" +
            "back.hidden=at===0;next.textContent=at===all.length-1?'Start browsing':'Next'}" +
            "function go(n){at=n;show();send('step',at)}" +
            "back.onclick=function(){go(at-1)};next.onclick=function(){if(at===all.length-1)send('done','');else go(at+1)};" +
            "document.getElementById('skip').onclick=function(){send('done','')};" +
            "document.querySelectorAll('[data-what]').forEach(function(b){b.onclick=function(){send(b.getAttribute('data-what'),b.getAttribute('data-value'))}});" +
            "show()})()</script>";
    }
}
