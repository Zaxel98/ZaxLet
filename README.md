# ZaxLet

**A tiny dynamic island for Windows 11: music with live lyrics, phone notifications, AI quota, timers and a toolbox of 63 tools, all in one pill at the top of your screen.**

[![Release](https://img.shields.io/github/v/release/Zaxel98/ZaxLet?label=release)](https://github.com/Zaxel98/ZaxLet/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Zaxel98/ZaxLet/total?label=downloads)](https://github.com/Zaxel98/ZaxLet/releases)

<p align="center"><img src="docs/img/island-music.png" width="820" alt="The ZaxLet island hanging from the top of the screen, open on the Media tab: cover art, progress bar, controls, synced lyrics and the tab bar"><br><sub>Every screenshot here is the real app, filled with sample data.</sub></p>

[New in 1.6](#new-in-16) · [Why](#why-zaxlet) · [Features](#features) · [Install](#install) · [Quick start](#quick-start) · [Privacy](#privacy) · [FAQ](#faq) · [Build](#build-from-source)

## New in 1.6

- A built-in [Task Manager](#system-and-ai-usage), opened from the Monitor tab.
- Brightness and contrast control for external monitors.
- Your PC's Windows notifications in the island, if you turn that on.
- An audio visualizer in the closed pill, and a scene of its own behind each tab.
- An optional warning screen at 90 °C.
- Redesigned tool studios, Network & DNS page and Settings.

## Why ZaxLet

- **Light.** An installer of about 8 MB. Screen capture, video encoding, media controls and the microphone all come from Windows itself. Heavier extras (WebView, ffmpeg, the script pack) are optional downloads you start yourself.
- **Yours.** No account, no server, no telemetry.
- **Connected.** An Android companion app brings phone notifications to the PC and lets you answer chats from the keyboard.
- **Out of the way.** Hold Alt or right-click the pill to hide it, and it steps back by itself when a fullscreen app is running. Open it by hovering or, if you prefer, by left click.

## Features

The default tabs are Media, AI, Monitor, Today, Sky, Water, Communication, Control Panel, Shelf, Capture and Timer. Tools and Settings sit in the corners of the bar. Tabs can be hidden and reordered.

### Media and lyrics
- Track, cover art and controls for Spotify, YouTube and any player Windows can see, with volume and shuffle in the Media tab.
- Synced lyrics that fill word by word, following the singer. The fill listens to the audio playing on your PC (never recorded), so instrumental breaks hold still.
- Lyrics are found automatically across several sources, even for YouTube videos with messy titles such as "Artist - Song (Audio)". For compilation videos with a track list in the description, the title, lyrics and progress bar follow the song that is playing now. Click or drag the progress bar to jump around, also for YouTube in a browser.
- A song-recognition button identifies a track with no usable title by listening to the PC's audio (needs your own free AudD token).
- Lyrics in other scripts can be shown in Latin letters: romaji, pinyin, Korean, Cyrillic, Greek and Arabic. Only Japanese kanji and Mandarin need the optional script pack (one download).
- Lyric timing can be shifted per song, and a "Wrong lyrics?" button throws out the shown lyrics and looks for another version.
- Spotify ads are recognised (no lyrics lookup, not counted), and a weekly recap shows your top songs and artists, kept only on this PC.
- The YouTube, Spotify and WhatsApp Web buttons open each site in its own locked ZaxLet window, and they can be open at the same time. They share one browser process and one sign-in. The buttons need the optional WebView + Adblock add-on (about 13 MB, which bundles uBlock Origin Lite alongside built-in YouTube ad filtering), and the first press offers to install it. Minimize a window and it moves to the tray for music mode: the view is hidden, memory stays low, and the island keeps showing the song and its position. Bring it back from the tray menu or with the button in the Media tab.

### Tools

The Tools button opens a window with 63 tools in seven categories (six unified studios plus utilities).

<p align="center"><img src="docs/img/tools-home.png" width="820" alt="The Tools window: a drop zone on top, favorites, and the tool categories"><br><sub>The Tools window: drop a file on the home page, or pick a category.</sub></p>

| Category | Examples |
|---|---|
| Images (15) | Image Studio: compress and resize, convert format, crop to ratio, rotate and flip, combine, split grid, watermark, remove metadata, image to ICO, image info, redact area, side-by-side compare with PSNR, rounded frame, remove white background, offline AI background remover (add-on) |
| PDF (1) | PDF Studio, inside the Tools window: every page as a thumbnail; drag to reorder, delete, rotate, duplicate, crop a single page, large preview, insert or replace pages from other PDFs or images, keep or remove a page range, reverse order, one Save as dialog (PDF, one PDF per page, PNG, JPG), page numbers, watermark, digital signature, password, compress to a target size |
| Data & Dev (16) | Data & Dev Studio: format JSON and XML, CSV to JSON, JSON to CSV, YAML to JSON, number statistics, Base64, URL encode, hash, UUID, timestamp, JWT reader, regex tester, number bases, px to rem, color and WCAG contrast |
| Text (10) | Text Studio: word count, case, find and replace, diff, clean spaces or single line, sort lines, remove duplicate lines, extract URLs and emails, slug, lorem ipsum |
| Files (8) | File Studio: create and extract ZIP, file hash, bulk rename, file info, duplicate finder, NTFS `$MFT` Disk Space Analyzer, Port Killer and File Locksmith (with automatic Explorer "File In Use" detection) |
| Utilities (7) | OCR of a screen area, color picker, QR code (text, URL, or WiFi), random password, date difference, calculator and converter, percentage calculator |
| Media (6) | Media Studio: extract audio, compress video, convert to MP4, trim, video to GIF, convert audio |

- Drop a file or folder on the home page and it offers the tools that accept it. The home page also keeps recent files, recent tools and favorites.
- Each tool page shows input and result side by side, with a drop zone, examples and a live result or preview.
- Everything runs on your PC. Only the six Media tools need the ffmpeg add-on (about 100 MB).

### Capture and recording
- Screenshots of the full screen, an area, a window, or a scrolling area; an area can be pinned directly on top of other windows from the annotation bar. Screenshots go to `Pictures\ZaxLet`, or the folder you pick in Settings.
- Screen recording (full screen or an area) uses the Windows capture API and the H.264 encoder that ships with Windows, so it needs no download. A switch adds the microphone for the current session. Recordings go to `Videos\ZaxLet`.
- Offline voice dictation (optional Whisper add-on) records from the microphone and pastes transcribed text into the active cursor via the Capture tab or a global hotkey.

<p align="center"><img src="docs/img/tab-capture.png" width="720" alt="The Capture tab: screenshot tiles, record screen and record area, and the microphone switch"><br><sub>The Capture tab.</sub></p>

### Phone
- Notifications from the apps you pick appear in the pill. Chats such as WhatsApp can be answered from the PC.
- The PC's own Windows notifications can appear there too. This is off by default, and Windows asks for notification access when you turn it on.
- Send files both ways through the Shelf, use the phone camera as a webcam, or scan documents on the phone and extract text via PC OCR.
- Send text both ways: share text to ZaxLet HP and it lands on the PC clipboard, and the Shelf has a "Text to phone" button for the other direction.
- One-time codes (OTP) in notifications get a Copy button, and the code stays out of the clipboard history.
- Pair by scanning a QR code in the phone app (the APK QR URL automatically uses Tailscale when active). The app restarts itself after a reboot, reconnects when the network changes, sends phone audio to the PC over encrypted UDP Opus (with a WebSocket fallback), and reports its battery level with a low-battery warning.
- Share the phone screen to the PC and control it with the mouse and keyboard (needs the Accessibility service turned on in the phone app), or stream the PC screen and audio to the phone with optional remote PC control and a visible sharing indicator on the PC.

### Everyday tools
- Timer and stopwatch, water reminders, and a calendar with to-dos and recurring reminders. A routine reminder stays on the island until you dismiss it.
- The Sky tab shows offline prayer times (with an optional adhan sound of your own choosing) alongside weather (open-meteo) with rain alerts, imsak and break-fast reminders, an inline city picker, and a weekly schedule for other worship.
- The Shelf tab has two sections: **File** (drag files in, select multiple files, and drag them back out) and **Clipboard** (history kept in memory only, with a plain-text toggle and one-click smart actions for URLs, HEX colors, JWTs, JSON, timestamps, and Base64; copies from password managers are skipped).
- A Command Palette (own shortcut) searches Start Menu apps, all 63 Toolbox tools, and WebView apps, alongside quick actions (`t 10m`, `catat <text>`, `minum 250`, `tema neon`, `buka monitor`, `perf`, `bt`) and a calculator/unit converter (`= 12*5`, `5 km mi`).
- Battery of Bluetooth headsets that report it to Windows, with a low-battery warning.
- Rarely used features are kept out of the build in `extras/` (eye-break reminder, Pomodoro with Focus mode, quiet hours, meeting mode, and the Wishlist with its browser extension). `extras/README.md` explains how to bring one back.

<table>
<tr>
<td width="50%"><img src="docs/img/tab-clipboard.png" alt="Clipboard history"><br><sub>Clipboard history, kept in memory only</sub></td>
<td width="50%"><img src="docs/img/tab-prayer.png" alt="Prayer times tab with the sun's path"><br><sub>Prayer times, computed offline</sub></td>
</tr>
</table>

### In the island itself
- Each tab has its own quiet scene behind it, and the closed pill shows a small audio visualizer while sound plays (you can turn the visualizer off).
- Scroll over the island for volume, double-click the closed island to play or pause, swipe two fingers sideways to switch tabs.
- Small popups for volume, brightness, Caps Lock, Bluetooth connections and microphone mute, plus which app is using the microphone or camera, and finished downloads.
- Right-click hides the island (move to the top edge to peek, right-click again to keep it shown), or pin it open with the top-left pin button. Optionally it moves away by itself when it covers another app's buttons.
- One-choice notification style (Quiet, Balanced, Full) for new users, with every switch still available in Advanced mode. The accent color can follow Windows, an optional shortcut opens and closes the island, and local scripts can show alerts (`POST /notify`) or live progress (`POST /live`, shown as an idle pill chip and open-island banner) through the token-protected loopback listener.
- Themes (Black, Aurora, Matcha, Senja, Neon), island size, edge docking (top, bottom, left, or right), monitor choice or simultaneous islands on all monitors, and a choice of always shown, only when something is happening, or hidden until opened from the tray. Music and lyrics can stay on screen over borderless fullscreen games.
- A context line in the idle pill (weather and next prayer, today's tasks, water left, tomorrow's schedule), an automatic battery saver, and a Ctrl+F search across all settings.
- Updates itself from GitHub Releases, and settings can be backed up to one file.

### System and AI usage

- CPU, RAM, GPU, network, battery and temperatures at a glance, with a shortcut to the Disk Space Analyzer and an optional click-through overlay for games (FPS, CPU, GPU, VRAM, RAM, disk, network).
- The **Details** button on the Monitor tab opens ZaxLet's Task Manager: processes, performance graphs with CPU details, services, startup apps, network connections, history and components. End a process or its whole tree, export the list to CSV, drag the Find window button onto a window to see which process owns it, and switch on privacy mode to mask user names, paths, command lines and IP addresses.
- An optional full-screen warning flashes red for 3 seconds when the CPU or GPU reaches 90 °C. It is off until you turn it on.
- The AI tab follows one or two providers of your choice (Claude, Codex, Antigravity): quota windows with a projection of when each runs out, tokens, cost, session counts for today, this week and this month, and a Claude Code subagent panel.
- The Control Panel tab sets the volume of each app separately, changes brightness and contrast on external monitors that support DDC/CI (a laptop screen is left to its keyboard keys), and includes a Network & DNS switcher (copy LAN/Tailscale IP, one-click DHCP, Cloudflare, Google, or AdGuard DNS, and Flush DNS).

<table>
<tr>
<td width="50%"><img src="docs/img/tab-ai-usage.png" alt="AI tab with Claude and Antigravity quota windows and a projection of when one runs out"><br><sub>AI: quota windows, tokens and cost, with a projection of when a window runs out (sample data)</sub></td>
<td width="50%"><img src="docs/img/tab-ai-workers.png" alt="AI tab with one provider, session statistics and a list of workers"><br><sub>AI with one provider: session statistics and workers (sample data)</sub></td>
</tr>
</table>

<p align="center"><img src="docs/img/tab-monitor.png" width="720" alt="Monitor tab with CPU, RAM, GPU, network and top memory"><br><sub>Monitor: CPU, RAM, GPU, network, battery (sample data)</sub></p>

## Install

Requires Windows 11 and the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (the installer offers to fetch it if it is missing).

1. Download `ZaxLetSetup.exe` from the [latest release](https://github.com/Zaxel98/ZaxLet/releases/latest).
2. Run it. It installs for the current user and does not need admin rights.
3. If SmartScreen warns that the publisher is unknown, choose **More info**, then **Run anyway**. The installer is not code-signed.

Updates arrive inside the app. A new version installs only if its archive carries a valid signature from the maintainer's key and matches the published SHA-256.

Five features download extra files only when you ask, from Settings > Add-ons. Each file is verified against a pinned SHA-256.

| Add-on | Size | Needed for |
|---|---|---|
| Latin script pack | about 15 MB | Japanese kanji and Mandarin pinyin in lyrics |
| WebView + Adblock | about 13 MB | YouTube, Spotify, and WhatsApp Web window with uBlock Origin Lite |
| ffmpeg | about 100 MB | The six Media tools (screen recording does not need it) |
| Offline AI background remover | about 5 MB | `u2netp.onnx` model for Image Studio |
| Offline voice dictation | about 85 MB | `whisper.cpp` and `ggml-tiny.bin` model |

**Uninstall:** Windows Settings > Apps > Installed apps > ZaxLet. You are asked whether to delete your data as well.

## Quick start

1. Move the cursor to the top centre of the screen and the pill opens. Pick a tab from the icons.
2. Open Settings with the gear icon to choose your location, tabs and what the idle pill shows.
3. To link a phone, open Settings > Phone > Phone connection guide: it shows one QR code to install the app and one to pair, then walks through notification access. Allow the Windows Firewall prompt for private networks and grant notification access on the phone.

Handy keys: hold **Alt** over the pill to hide it for a moment, **Ctrl+Alt+I** to hide it for longer.

## Privacy

- ZaxLet has no server and sends nothing to its author.
- It only makes the requests behind features you use: song title, artist and duration to find lyrics; the title and channel of a video of 8 minutes or more to youtube.com, to read its track list (can be turned off in Settings > Music); 12 seconds of PC audio to api.audd.io, only when you press the song-recognition button and have entered your own AudD token; a place name for prayer times if you choose online lookup; and your own Claude or Codex logins for the usage numbers, sent only to those services.
- The YouTube and Spotify window opens only https pages on those sites.
- Vocal detection analyses the playing audio on your PC and keeps nothing. Screen and microphone recordings are written to local files and go nowhere else.
- Update checks ask GitHub for the latest release of this repository (at most once a day, can be turned off), and downloads are verified against a signature and a SHA-256 published with the release.
- The clipboard history, microphone and camera indicator, and download alerts all stay on your PC.
- The exact position of a YouTube video is read from the page's progress bar through Windows accessibility, only while that tab is the active one. This stays on your PC and can be turned off in Settings > Music.
- The phone link is encrypted with a pinned certificate and accepts paired devices only. Message contents are never logged.

Your settings, tasks and cached lyrics stay in `%LOCALAPPDATA%\ZaxLet`.

## FAQ

**The phone will not connect.**
Check that both devices are on the same Wi-Fi (or both on [Tailscale](https://tailscale.com)), that Windows Firewall allows private networks, and that the phone app is exempt from battery limits. After changing networks, scan the second QR code again.

**It works on home Wi-Fi but not at school, work or a café.**
Guest and public networks often block devices from talking to each other. Use Tailscale or your phone's hotspot there.

**My phone and PC use different Tailscale accounts.**
They are then on separate networks. Share the PC to the phone's account from the Tailscale admin console (Machines > Share).

**Do I need ffmpeg to record the screen?**
No. Recording, with or without the microphone, is built in. ffmpeg is only for the six Media tools.

**My recording has no sound.**
Turn on the microphone switch in the Capture tab before you start. It resets with each session. Without a working default microphone, ZaxLet records the video alone and tells you so.

**The pill covers something.**
Hold Alt while hovering to hide it, or press Ctrl+Alt+I.

**Can I change the language?**
Yes: Settings > General > Language offers Indonesian and English (automatic follows Windows). The change applies after ZaxLet restarts; the settings page has a button for that.

**Why is there no usage for Claude or Codex on my other PC?**
ZaxLet reads the logins that the Claude Code and Codex command-line tools store on that same PC (`~/.claude`, `~/.codex`, or the folders in `CLAUDE_CONFIG_DIR` / `CODEX_HOME`). If that login is missing, ZaxLet falls back to the quota figures that the Claude Desktop app itself records (percent for the 5-hour and weekly windows, without reset times, with their age shown). For exact numbers and reset times, run `claude auth login` once in a terminal; it uses the same subscription. The AI tab says exactly what is missing.

## Build from source

Needs the .NET 8 SDK.

```powershell
git clone https://github.com/Zaxel98/ZaxLet.git
cd ZaxLet
eng\build.cmd
artifacts\dev\ZaxLet.exe
```

Run the self-checks with `dotnet run` inside `tests\ZaxLet.Tests`. The app lives in `src\ZaxLet` (split by feature), with the Android app, installer and virtual-camera build scripts in `android`, `installer` and `native`. `eng\release.ps1` builds the installer and the signed update archive into `artifacts\release`. How everything fits together is in [docs/technical.md](docs/technical.md).

## Contributing

Bug reports and ideas are welcome in [Issues](https://github.com/Zaxel98/ZaxLet/issues). ZaxLet is a personal project tested mainly on one PC and one phone, so details that look off on your setup are useful to hear about.

## License

[MIT](LICENSE). Third-party components and services are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
