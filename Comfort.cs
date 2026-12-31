// Reduce motion and Reduce transparency. Both are off unless chosen in Settings.
using System.Drawing;

partial class Browser
{
    // no sliding or lifting on Sill's own pages
    static string CalmCss()
    {
        return On("calm") ? "*,*:before,*:after{transition:none!important;animation:none!important}.link:hover{transform:none!important}" : "";
    }

    // plain solid boxes on the home page instead of see-through ones; light means dark text on white
    static string SolidCss(bool light)
    {
        if (!On("opaque")) return "";
        string fill = light ? "#ffffff" : Theme.Dark ? ColorTranslator.ToHtml(Theme.Lift) : "#2a2a30";
        string ink = light ? "#16161a" : "#f4f4f6";
        return "form,.link,.card{background:" + fill + "!important;color:" + ink + "!important;opacity:1!important}" +
            "input,textarea{color:" + ink + "!important}";
    }

    void ComfortSwitch(SettingRow row, string key, System.Action paint)
    {
        row.State = delegate { return On(key); };
        row.Click += delegate
        {
            cfg[key] = On(key) ? "" : "1";
            Apply();
            SetPaper(Get("wepaper"));   // redraws open home tabs
            paint();
        };
    }
}
