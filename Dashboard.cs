// What can be typed on the home page: the Dashboard's to-do list and notes, and Focus's
// goal for the day. All of it is kept on this PC, per profile.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

partial class Browser
{
    // lets the home page save what is typed on it, and nothing else
    readonly string homeKey = Guid.NewGuid().ToString("N");
    Tab editTab;   // typing on the dashboard over a live scene: the scene steps aside

    void HomeMessage(Tab t, string message)
    {
        int bar = message.IndexOf('|');
        if (bar < 0) return;
        string act = message.Substring(0, bar), value = message.Substring(bar + 1);
        if (act == "load") SendDash(t);
        else if (act == "edit") { if (value == "1") editTab = t; else if (editTab == t) editTab = null; }
        else if (act == "todo" || act == "notes" || act == "goal")
        {
            KeepText(act, act == "todo" ? CleanTodo(value) : act == "goal" ? CleanGoal(value) : value.Length > 20000 ? value.Substring(0, 20000) : value);
            ShareDash(t);
        }
    }

    // one task a line: 1 (done) or 0, then the words
    static string CleanTodo(string text)
    {
        List<string> lines = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length < 2 || (line[0] != '0' && line[0] != '1')) continue;
            lines.Add(line.Length > 201 ? line.Substring(0, 201) : line);
            if (lines.Count == 100) break;
        }
        return string.Join("\n", lines.ToArray());
    }

    // the day it was written, then 1 (done) or 0 and the words; anything else clears it
    static string CleanGoal(string text)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{4}-\d\d-\d\d\n[01][^\r\n]{1,200}\z") ? text : "";
    }

    void KeepText(string name, string text)
    {
        try
        {
            string file = Saved(name), part = file + ".new";
            File.WriteAllText(part, text);
            if (File.Exists(file)) File.Replace(part, file, null); else File.Move(part, file);
        }
        catch (Exception) { Toast("Could not save your " + (name == "todo" ? "to-do list." : name == "goal" ? "goal." : "notes.")); }
    }

    static string ReadText(string name)
    {
        try { string file = Saved(name); return File.Exists(file) ? File.ReadAllText(file) : ""; }
        catch (Exception) { return ""; }
    }

    async void SendDash(Tab t)
    {
        try
        {
            Dictionary<string, object> data = new Dictionary<string, object>();
            data["todo"] = CleanTodo(ReadText("todo")).Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            data["notes"] = ReadText("notes");
            data["goal"] = CleanGoal(ReadText("goal"));
            // only Sill's home page knows the key, so nothing else can be handed the notes
            await t.View.CoreWebView2.ExecuteScriptAsync("if(window.HK==='" + homeKey + "'&&window.dash)dash(" + Js.Write(data) + ")");
        }
        catch (Exception) { }
    }

    // other open home tabs, in every window, show what was just saved
    void ShareDash(Tab from)
    {
        foreach (Form form in Application.OpenForms)
        {
            Browser window = form as Browser;
            if (window == null) continue;
            foreach (Tab t in window.tabs)
                if (t != from && t.Page == null && Has(t) && t.View.CoreWebView2.Source == "about:blank") window.SendDash(t);
            window.frontKey = "";   // redraw what sits over a live scene
        }
    }

    string CardHtml()
    {
        bool todo = !On("notodo"), notes = !On("nonotes");
        if (!todo && !notes) return "";
        return "<div class='cards" + (todo && notes ? "" : " one") + "'>" +
            (todo ? "<div class=card><div class=head><b>To-do</b><span id=left></span><button id=clear hidden>Clear done</button></div>" +
                "<div id=list></div><input id=add readonly maxlength=200 autocomplete=off placeholder='Add a task, then press Enter'></div>" : "") +
            (notes ? "<div class=card><div class=head><b>Notes</b></div>" +
                "<textarea id=notes readonly maxlength=20000 spellcheck=false placeholder='Write something...'></textarea></div>" : "") +
            "</div>" + PageScript(DashJs);
    }

    string PageScript(string own) { return "<script>var HK='" + homeKey + "';" + own + HomeJs + "</script>"; }

    string GoalHtml()
    {
        if (On("nogoal")) return "";
        return "<div class=goal><div id=ask hidden>What is your main focus today?</div>" +
            "<input id=goalin hidden maxlength=200 autocomplete=off spellcheck=false>" +
            "<div id=set hidden><button id=tick title=Done></button><span id=words></span><button id=drop title=Remove>\u00d7</button></div>" +
            "</div>" + PageScript(GoalJs);
    }

    static string GoalCss(string accent)
    {
        return ".goal{display:flex;flex-direction:column;align-items:center;gap:8px;width:min(560px,84vw);min-height:74px;margin-top:6px;text-align:center}" +
            ".goal [hidden]{display:none!important}#ask{font-size:23px;font-weight:300}" +
            "#goalin{flex:none;width:min(420px,100%);padding:4px 0 7px;text-align:center;font-size:19px;border-bottom:2px solid rgba(150,150,150,.55)}" +
            "#goalin:focus{border-bottom-color:" + accent + "}" +
            "#set{display:flex;align-items:center;gap:12px;margin-top:14px;font-size:24px;font-weight:300}" +
            "#words{min-width:0;overflow-wrap:anywhere}#set.done #words{opacity:.55;text-decoration:line-through}" +
            ".goal button{flex:none;border:0;background:transparent;color:inherit;font:inherit;cursor:pointer;padding:0;width:22px;height:22px}" +
            ".goal #tick{border-radius:11px;border:1.5px solid currentColor;font-size:13px;line-height:19px;opacity:.75}" +
            "#set.done #tick{background:" + accent + ";border-color:" + accent + ";color:#fff;opacity:1}" +
            "#drop{font-size:21px;line-height:20px;opacity:0}#set:hover #drop{opacity:.7}";
    }

    static string CardCss(string field, string edge, string accent)
    {
        return ".cards{display:flex;flex-wrap:wrap;justify-content:center;gap:14px;width:min(700px,90vw)}.cards.one{width:min(440px,90vw)}" +
            ".card{flex:1 1 300px;min-width:0;height:250px;display:flex;flex-direction:column;gap:8px;padding:14px 16px;border-radius:20px;font-size:13.5px;" +
            "background:" + field + ";border:1px solid " + edge + ";box-shadow:0 12px 34px rgba(0,0,0,.18)}" +
            ".card:focus-within{border-color:" + accent + "}" +
            ".head{display:flex;align-items:baseline;gap:8px}.head span{font-size:12px;opacity:.6}" +
            ".card button{border:0;background:transparent;color:inherit;font:inherit;cursor:pointer;padding:0}" +
            ".card #clear{margin-left:auto;font-size:12px;opacity:.65}.card #clear:hover{opacity:1}#clear[hidden]{display:none}" +
            "#list{flex:1;min-height:0;overflow-y:auto}" +
            ".item{display:flex;align-items:flex-start;gap:9px;padding:4px 0}.item span{flex:1;min-width:0;overflow-wrap:anywhere;line-height:18px}" +
            ".item.done span{opacity:.5;text-decoration:line-through}" +
            ".card .tick{flex:none;width:18px;height:18px;border-radius:9px;border:1.5px solid currentColor;font-size:11px;line-height:15px;opacity:.7}" +
            ".card .done .tick{background:" + accent + ";border-color:" + accent + ";color:#fff;opacity:1}" +
            ".card .del{flex:none;width:18px;height:18px;font-size:17px;line-height:16px;opacity:0}.item:hover .del{opacity:.7}" +
            ".none{opacity:.5;padding:4px 0}" +
            "#add{flex:none;width:100%;padding:9px 0 0;border-top:1px solid " + edge + ";font-size:13.5px;color:inherit}" +
            "#notes{flex:1;min-height:0;width:100%;resize:none;border:0;outline:0;padding:0;background:transparent;color:inherit;font:13.5px/1.55 'Segoe UI',sans-serif}" +
            "#add::placeholder,#notes::placeholder{color:inherit;opacity:.55}" +
            "::-webkit-scrollbar{width:6px}::-webkit-scrollbar-thumb{background:rgba(128,128,128,.45);border-radius:3px}";
    }

    // the page asks for the saved text when it appears, and may not change it before that arrives
    const string DashJs = @"(function(){
var $=function(i){return document.getElementById(i)},list=$('list'),add=$('add'),notes=$('notes'),clear=$('clear'),left=$('left');
var items=[],shown=null,ready=false,timer=0,editing=false;
var el=function(tag,cls,text){var e=document.createElement(tag);e.className=cls;if(text)e.textContent=text;return e};
var join=function(){return items.map(function(t){return(t.done?'1':'0')+t.text}).join('\n')};
function draw(){if(!list)return;var top=list.scrollTop,open=0;list.textContent='';
items.forEach(function(it,i){if(!it.done)open++;
var row=el('div',it.done?'item done':'item'),tick=el('button','tick',it.done?'\u2713':''),del=el('button','del','\u00d7');
tick.title=it.done?'Not done':'Done';del.title='Delete';
tick.onclick=function(){it.done=!it.done;keep()};del.onclick=function(){items.splice(i,1);keep()};
row.appendChild(tick);row.appendChild(el('span','',it.text));row.appendChild(del);list.appendChild(row)});
if(!items.length)list.appendChild(el('div','none','Nothing to do yet'));
left.textContent=open?open+' left':'';clear.hidden=open===items.length;list.scrollTop=top}
function keep(){shown=join();draw();send('todo',shown)}
function flush(){if(!timer)return;clearTimeout(timer);timer=0;send('notes',notes.value)}
window.dash=function(d){var saved=d.todo.join('\n');
if(saved!==shown){shown=saved;items=d.todo.map(function(l){return{done:l.charAt(0)==='1',text:l.slice(1)}});draw()}
if(notes&&!timer&&notes.value!==d.notes)notes.value=d.notes;
ready=true;if(add)add.readOnly=false;if(notes)notes.readOnly=false};
if(add){add.onkeydown=function(e){var text=add.value.trim();
if(e.key!=='Enter'||e.isComposing||!ready||!text||items.length>=100)return;
items.push({done:false,text:text});add.value='';keep();list.scrollTop=list.scrollHeight};
clear.onclick=function(){items=items.filter(function(t){return!t.done});keep()}}
if(notes){notes.oninput=function(){if(!ready)return;clearTimeout(timer);timer=setTimeout(flush,300)};notes.onblur=flush}
addEventListener('pagehide',flush);
document.addEventListener('visibilitychange',function(){if(document.hidden)flush()})})();";

    // the goal is for one day: tomorrow the question is asked again
    const string GoalJs = @"(function(){
var $=function(i){return document.getElementById(i)},ask=$('ask'),input=$('goalin'),set=$('set'),words=$('words'),tick=$('tick');
var saved='',ready=false;
var today=function(){var n=new Date(),p=function(v){return(v<10?'0':'')+v};return n.getFullYear()+'-'+p(n.getMonth()+1)+'-'+p(n.getDate())};
function draw(){if(!ready)return;var mine=saved.slice(0,10)===today(),done=mine&&saved.charAt(11)==='1';
ask.hidden=input.hidden=mine;set.hidden=!mine;set.className=done?'done':'';
words.textContent=mine?saved.slice(12):'';tick.textContent=done?'\u2713':''}
function keep(v){saved=v;draw();send('goal',v)}
input.onkeydown=function(e){var text=input.value.trim();if(e.key!=='Enter'||e.isComposing||!ready||!text)return;
input.blur();input.value='';keep(today()+'\n0'+text)};
tick.onclick=function(){keep(saved.slice(0,11)+(saved.charAt(11)==='1'?'0':'1')+saved.slice(12))};
$('drop').onclick=function(){keep('')};
window.dash=function(d){saved=d.goal;ready=true;draw()};
setInterval(draw,30000)})();";

    // saving, and telling Sill when typing starts and stops, for any page with something to type in
    const string HomeJs = @"
var send=function(a,v){chrome.webview.postMessage(HK+'|'+a+'|'+(v||''))};
(function(){var editing=false;
var field=function(e){return!!e&&!!e.matches&&e.matches('.card input,.card textarea,.goal input')};
var tell=function(on){if(on!==editing){editing=on;send('edit',on?'1':'0')}};
document.addEventListener('focusin',function(e){if(field(e.target))tell(true)});
document.addEventListener('focusout',function(){setTimeout(function(){tell(document.hasFocus()&&field(document.activeElement))},200)});
document.addEventListener('keydown',function(e){if(e.key==='Escape'&&field(document.activeElement))document.activeElement.blur()});
document.addEventListener('mousedown',function(e){if(e.target.closest('.card button,.goal button'))e.preventDefault()});
var load=function(){send('load')};
addEventListener('pageshow',load);addEventListener('focus',load);
document.addEventListener('visibilitychange',function(){if(!document.hidden)load()});
load()})()";
}
