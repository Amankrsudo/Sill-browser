# Sill

Sill is a small Windows browser I'm making. The main thing I like about it is that your Wallpaper Engine wallpaper can be your home page.

I wanted a browser that looks nice and feels light, so I built this one with C# and Microsoft Edge WebView2.

**Status: beta.** It works, but you might still run into some bugs.

![A live Wallpaper Engine wallpaper as the Sill home page](screenshots/home.png)

| Dashboard home page | Analog clock and shortcuts |
|---|---|
| ![Dashboard with a to-do list and notes](screenshots/dashboard.png) | ![Home page with an analog clock](screenshots/clock.png) |

**Customising a wallpaper inside Sill**

<img src="screenshots/customise.png" alt="The Customise wallpaper panel with menus, sliders and switches" width="450">

## What you can do with it

**Home page**
- Use your Wallpaper Engine wallpapers (you don't need it, Sill works without it too)
- Change a scene wallpaper's style and settings right inside Sill
- Pick from 5 home page styles: Classic, Minimal, Speed dial, Dashboard (to-dos + notes) and Focus
- 7 clocks: Digital, Analog, Classic, Ring, Flip, Pixel and Stacked (Pixel is my favourite)
- Use a dark, black, light or coloured theme, and choose your accent colour

**Tabs**
- Sidebar tabs with pins, folders and spaces
- Search your tabs, or view two side by side

**Everyday things**
- Bookmarks, history, downloads, private windows and profiles
- Ad blocker using the [StevenBlack hosts list](https://github.com/StevenBlack/hosts)
- Extensions from the Chrome Web Store and Edge Add-ons (not all of them work)
- Optional media downloader using yt-dlp, FFmpeg and Deno
- Can be your default browser (Settings, Browsing)
- Reduce motion and Reduce transparency (Settings, Appearance)
- A welcome screen to set things up and import bookmarks

## What you need

- Windows 10 or 11, 64-bit
- Microsoft Edge WebView2 Runtime

## Install

Run `Sill-Setup.exe` from the latest release. It installs only for your user account and adds Start menu and desktop shortcuts. You can remove it under Settings, Apps, and your bookmarks, history and settings are kept.

The setup file isn't code-signed yet, so Windows may show a warning. Click "More info", then "Run anyway".

## Building it yourself

First install the .NET 10 SDK: `winget install Microsoft.DotNet.SDK.10`

1. Download the code and put the folder where you want to keep it.
2. Double-click `build.bat`. The first build downloads WebView2 from NuGet.
3. Open Sill from your Desktop or Start menu.

To make the setup file, install NSIS (`winget install NSIS.NSIS`) and double-click `package.bat`.

`Sill.sln` opens everything in Visual Studio. `Sill.csproj` says how Sill is built.

## Shortcuts

| Keys | Action |
|---|---|
| Ctrl+T / Ctrl+W | New tab / close tab |
| Ctrl+Shift+T | Reopen closed tab |
| Ctrl+Shift+N | Private window |
| Ctrl+L | Address bar |
| Ctrl+Tab / Ctrl+P | Next tab / search tabs |
| Ctrl+D / Ctrl+Shift+D | Pin tab / bookmark page |
| Ctrl+H / Ctrl+J / Ctrl+Shift+O | History / downloads / bookmarks |
| Ctrl+S / Ctrl+Shift+M | Hide sidebar / icons only |
| Ctrl+B | Ad blocker on or off |
| Ctrl+\\ | Split view |
| Ctrl+, / F11 | Settings / full screen |

## Your data

Everything is saved in `%LOCALAPPDATA%\Sill` on your PC. If you turn on a sync folder, bookmarks and pins are stored there.

Dashboard to-dos, notes and your Focus goal are saved as plain text, so please don't keep passwords in them.

"Clear browsing data" removes history, the download list, cookies, cache, saved passwords and per-site zoom, keep-awake and allowed-ads choices. Bookmarks, downloaded files, to-dos, notes and your goal stay.

## Privacy

Sill has no accounts, no analytics and no telemetry of its own. It sends nothing to me.

It does connect to:

- The sites you visit and the search engine you pick
- Sites on your Home page or bookmarks, to get their logo when you open them
- GitHub, when you update the block list or agree to download the media tools
- The Chrome Web Store or Edge Add-ons, when you use extensions from them
- Google Translate, when you choose to translate a page (the page address is sent)

Extensions you install have their own privacy rules.

Sill runs on Microsoft Edge WebView2. That includes Microsoft Defender SmartScreen, which is on by default and sends info to Microsoft to check sites and downloads. You can turn it off in Windows Security, under App & browser control, Reputation-based protection, "SmartScreen for Microsoft Edge". WebView2 also collects diagnostic data, which follows your Windows setting under Privacy & security, Diagnostics & feedback. More in the [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement).

## Code signing policy

Releases are not signed yet. If Sill is accepted by SignPath Foundation, they will use:
free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

- Committer and reviewer: [Amankrsudo](https://github.com/Amankrsudo)
- Approver: [Amankrsudo](https://github.com/Amankrsudo)

Only files built by GitHub Actions from this repository will be signed, and each release is approved by hand.
What Sill sends over the internet is described under [Privacy](#privacy).

## Small print

- Only download media you have the right to download.
- Sill isn't affiliated with Wallpaper Engine, Google or Microsoft. No wallpapers included.

## License

[MIT](LICENSE)
