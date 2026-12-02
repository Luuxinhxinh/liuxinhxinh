<div align="center">

<img src="Assets/logo.png" width="112" alt="liuxinh icon">

<br>

<img src="docs/screenshots/en/compact-music.png" width="420" alt="liuxinh compact island playing music">
<br>
<img src="docs/screenshots/en/compact-idle.png" width="420" alt="liuxinh compact island idle">

# liuxinh

### The Dynamic Island–style island for Windows

**The iPhone "island", reimagined for your PC.**
Music with live lyrics & smart playlists, 2-way LAN file/text sharing, offline PDF & Office tools, AI Agent live monitoring, weather with GPS/coordinates, timers, screenshots with OCR & translation, clipboard history, notes, calendar, notifications, and an interactive pet — all in one smooth, 60 FPS springy island at the top of the screen.

**English** · [Русский](README.ru.md)

[![Download](https://img.shields.io/badge/Download-liuxinh-30D158?style=for-the-badge&logo=github)](https://github.com/Luuxinhxinh/liuxinhxinh/releases)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0A84FF?style=for-the-badge&logo=windows)
![.NET 10](https://img.shields.io/badge/.NET-10-5E5CE6?style=for-the-badge&logo=dotnet)
[![MIT License](https://img.shields.io/badge/license-MIT-8E8E93?style=for-the-badge)](LICENSE)

</div>

> 🌍 **8 languages:** Tiếng Việt, English, Русский, Українська, Español, Deutsch, Português, 中文 — picked automatically from Windows,
> or in **Settings → General → Language** (applies to both the Island and Settings window).

---

## Contents

- [What's new in liuxinh](#whats-new-in-liuxinh)
- [Features](#features)
- [Install (2 minutes, no admin rights)](#install)
- [How to use it](#how-to-use-it)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Characters](#characters)
- [AI Agents & Claude Code on the island](#ai-agents--claude-code-on-the-island)
- [Privacy and security](#privacy-and-security)
- [FAQ](#faq)
- [Build from source](#build-from-source)

---

## What's new in liuxinh

### Latest upgrades
- 🧰 **19+ Offline Office & File Tools + Smart File Drop:** Drag and drop any file onto the Island or Settings dropzone to auto-detect matching tools (Word/Excel/PPT/Images → PDF, Merge/Split/Compress PDF, PDF → PNG/Word, Image Convert/Compress, ZIP Pack/Unpack, Merge Excel/Word, QR Scanner, Screen OCR, Color Picker, Clean Text, AI Document Reader) with **customizable output folder** in Settings.
- 📱 **Redesigned 2-Way LAN Share (Files + Text & Links):** Scan the QR code on your phone (Wi-Fi or Windows Mobile Hotspot) to send/receive files, photos, videos, **links, and text** both ways with device approval and per-device targeting.
- 🎵 **Heart = Save Track + Link & Smart Playlists:** Liking any playing track saves its title + direct browser tab URL; organize tracks into custom playlists (`Tất cả`, `Chill`, `Code`, or your own), group by site, merge YouTube tracks into **1 `watch_videos` tab**, or play mixed web tracks sequentially inside **1 reused `WebView2` tab** with autoplay.
- 🤖 **Agent Tab & Antigravity Live:** Real-time mirror of active Antigravity conversations alongside local `Claude Code`, `Gemini CLI`, and `Codex CLI` integration.
- ⚡ **Locked 60 FPS Transitions & Smooth Pets:** Eliminated per-frame `CombinedGeometry`/redundant `Clip` passes during Island morphs, deferred heavy tab builds until animations settle, and upgraded pet bounce/wave curves (`QuadraticBezierTo`) for stutter-free motion.
- 📍 **Exact Weather Coordinates & GPS:** Added a **Windows Location GPS** button and direct `lat, lon` coordinate parsing + district/ward Nominatim lookup.
- 🐾 **Custom Pet Studio, Detached Pet Orb & LAN Friends:** Upload custom PNGs or split head/body rigs, let your pet float in a detached orb or chase your cursor, and pair with friends via a 1-side friend code with live status & stickers.
- 🪟 **Redesigned Settings & Full 8-Language Localization:** Dark & Light Settings themes, Quick Tools popup hub, and full translation across both the Island and Settings window.

### Earlier, in 1.8
- ↔️ **Resize the island by pulling its edge**, and **arrange it your way**: drag tabs and Home buttons into your order, hide what you don't use, choose what the idle pill shows.
- 🎚️ **App volume**: a slider for every program that makes sound, plus a built-in **Mini Task Manager** (`System` tab).
- 👋 **Welcome steps** on the first start, and a **Check** page in settings that says what works, what doesn't and why — with a fix button.
- 🔊 **Volume and brightness** beside the island while they change.
- 📦 **Long jobs** (copying, unpacking, encoding) show in the pill with a ring.
- 💬 **Messages even without the Windows notification center** ("new message", from the messenger's unread counter).
- 📅 **Join a call** from a calendar notice in one click.
- 🫧 **Glass keeps working** while the island is visible to screenshots and screen recording.
- 🎨 **Your own theme**, shared as one line of text, plus **18+ built-in skins** and custom photo backdrops.
- 🖥️ **Follows the mouse to another monitor** (optional).

### Earlier, in 1.7
- 🫧 **1.7.1 — Liquid glass**: clear frosted glass that bends what's behind it at the edges, with a thin colour fringe; no grey flash when the island opens.
- 🌸☀️🍂❄️ **Season themes**: animated spring, summer, autumn and winter scenes inside the island.
- 🧠 **Smart island**: opens on what matters now or on your usual tab, stays quiet while you type, saves battery.
- 🎧 **Discord call** as its own little island beside the main one.
- 🖐️ **Dragging** follows the cursor without lag.

### Earlier, in 1.6
- 🛠️ **1.6.1**: FPS in games without signing out, weather without a VPN, Caps Lock / layout no longer fold the island, NVIDIA recording works, a smoothness report.
- 📏 **Island size** from 80 to 130 %, and **lock in place** so it can't be dragged.
- 🙈 **Hide over chosen apps** (a windowed game, a call app) and a switch to **show or hide the island in screenshots** and screen sharing.
- ⌨️ **Caps Lock and keyboard layout** notices on the island.
- 📝 **Notes** keep long pasted texts in full; Shift+Enter for a new line.
- 💬 **Larger chat** so sign-in captchas fit. 🛡️ The **VPN tile** opens your VPN app (Happ, Hiddify, v2rayN, Amnezia…).

### Earlier, in 1.5
- 🪶 **Smoother**: steady 60 fps animations, a drag that follows the mouse, light graphics for weak PCs.
- 🎵 **Music**: a wave that moves with the sound, repeat for any player, ♥ favourites, Yandex Music.
- 🔀 **Several activities at once**: the mouse wheel over the pill switches between a call, the music, a timer…
- ⌨️ **Ctrl+Alt+O** opens the island. 🎨 **Themes**, an online theme gallery and your own photo.
- 🤖 **Codex** on the island and **9 AI assistants** in the chat.
- 🔒 Passwords from password managers stay out of the clipboard history.

### Earlier, in 1.4
- 🚀 **Apps on Home**: your favourite programs in one row at the bottom of the island. Press **+**, type a name, done (Microsoft Store apps too).
- 🎛️ **Control center**: Wi‑Fi, Bluetooth, airplane mode, VPN, battery, lock / sleep / restart / shut down.
- 🧹 **Clean desktop**: hide the desktop icons with one toggle; the taskbar stays.
- 🎮 **FPS in games**: the pill shows the game's frame rate with CPU / GPU load.
- 👆 **Click outside to close** the open island.

### Earlier, in 1.1 – 1.3
The full list is in **[CHANGELOG.md](CHANGELOG.md)**. Highlights:
- 🧸 **37 characters** live in the pill *and* in the open menu, react to what you do, and show **7 emotions** on click; **Hand-drawn mode** (12 fps ink boil).
- 💧 **Reactive reach**, frosted glass, shimmering glow, **Docked notch mode**, **Command bar** (`Alt+Space` / `Ctrl+Alt+Space`), **File Shelf**, and **Text tools**.
- 🌍 **8 languages** with localized dates, units, and natural-language reminders.

---

## Features

<p align="center">
  <img src="docs/screenshots/en/home.png" width="49%" alt="Home">
  <img src="docs/screenshots/en/music.png" width="49%" alt="Music">
</p>
<p align="center">
  <img src="docs/screenshots/en/weather.png" width="49%" alt="Weather">
  <img src="docs/screenshots/en/timer.png" width="49%" alt="Timer">
</p>

**Collapsed**, the island shows the time and weather, and switches to a "live activity" when something happens:

| | |
|---|---|
| 🎵 **Music** | cover art and an equaliser; optionally the current lyric line right in the pill (karaoke) |
| ⏱ **Timer / Pomodoro / stopwatch** | progress ring and countdown |
| ⬇️ **Downloads** | file name and speed, a notice when it's done |
| 📅 **Calendar** | "Call · in 12 min" and a reminder 10 minutes before |
| 🎧 **Discord** | "in a channel" / "speaking" during a call |
| 🌙 **Do not disturb** | how much quiet time is left |
| 🎮 **Game mode** | CPU / GPU / RAM instead of hiding completely in games |
| 🟠🟢 **Mic and camera** | dots like on iPhone while something uses them |
| 💬 **Messages** | Telegram, Discord, Viber… pop up on the island with an unread counter |
| 🤖 **Claude Code & Agents** | permission requests with Allow / Deny buttons, Antigravity Live status |

**Expanded**, the island includes:

| Page | What it does |
|---|---|
| 🏠 Home | quick actions: region / full screenshot, text from screen (OCR), QR code, colour picker, clean text, screen recording, custom apps; mini player and weather |
| 🎵 Music | any player in Windows volume flyout (Spotify, browsers, Apple Music, SoundCloud, AIMP…); seek, per-app volume, synced lyrics from [LRCLIB](https://lrclib.net), saved track links & smart playlists |
| ☀️ Weather | city, district/ward, **GPS button**, or `lat, lon` coordinates: wind compass, humidity, pressure, sun arc, UV, rain, hourly forecast ([Open-Meteo](https://open-meteo.com) + OpenStreetMap Nominatim) |
| 💬 Web AI | Claude, Gemini, ChatGPT, or DeepSeek inside the island; sign in once, no API keys |
| 🤖 Agent | **Antigravity Live** realtime mirror + `Claude Code`, `Gemini CLI`, and `Codex CLI` |
| 📤 Share | 2-way LAN file, photo, video, **text & link** transfer between PC and phone via QR |
| ⏱ Timer | timer, Pomodoro (can turn on Do Not Disturb), stopwatch |
| 📋 Clipboard | copied items (text, images with zoom preview, files), drag-out, folders, file shelf, and text tools |
| 📝 Notes | quick notes with folders; Enter saves, Shift+Enter is a new line |
| 🔖 Bookmark | pinned files, folders, and web URLs organized into folders |
| 👥 Friends | 1-code 2-way LAN friend pairing, live activity status, and pet stickers |
| 📅 Calendar | reminders in plain words (`18:30`, `tomorrow 9:00`, `in 20 min`) and Google / Outlook calendar via ICS |
| 🖥 System | CPU / GPU / RAM, **Mini Task Manager**, Discord mic & deafen, Do Not Disturb, mic/camera privacy, headset battery |
| 🧩 Widgets | customizable desktop/island widgets (Clock, EQ, Lyrics, Music, Notes, Photos, System, Visualizer, Weather) |
| ⚙️ Settings & Tools | 19+ offline PDF/Office/Image/ZIP tools, Smart Drop, Skins, Custom Pet Studio, Water Reminder, Capture & Language |

**Also:** a screenshot editor with pen, marker, eraser, OCR, translation and QR; drag a file onto the island to auto-suggest matching tools, share, zip or convert it;
drag the island anywhere or **flick it up** to hide it; it hides itself in games and fullscreen video; dark and light themes.

<p align="center">
  <img src="docs/screenshots/en/clipboard.png" width="49%" alt="Clipboard History">
  <img src="docs/screenshots/en/text-tools.png" width="49%" alt="Clipboard Text Tools">
</p>
<p align="center">
  <img src="docs/screenshots/en/share.png" width="49%" alt="2-Way LAN Share">
  <img src="docs/screenshots/en/tools-popup.png" width="49%" alt="Offline Quick Tools Hub">
</p>
<p align="center">
  <img src="docs/screenshots/en/bookmarks.png" width="49%" alt="Bookmarks">
  <img src="docs/screenshots/en/system.png" width="49%" alt="System & Mini Task Manager">
</p>

---

<a id="install"></a>
## Install (2 minutes, no admin rights)

**Single-file Executable / Portable**

1. Open **[Releases](https://github.com/Luuxinhxinh/liuxinhxinh/releases)** and download **`liuxinh.exe`** (or the portable `.zip`).
2. Run it directly — everything (.NET 10 runtime & dependencies) is self-contained, no admin rights required.
3. Windows may show a blue **"Windows protected your PC"** window because the app isn't signed with a paid certificate.
   Click **More info → Run anyway**. You only need to do this once.

**Requirements**

| What | Why | Where |
|---|---|---|
| Windows 10 (2004+) or 11, 64-bit | — | — |
| Microsoft Edge WebView2 Runtime | Web AI chat & embedded web music | already in Windows 11; otherwise [download](https://developer.microsoft.com/microsoft-edge/webview2/) |
| Visual C++ Redistributable 2015–2022 (x64) | screen recording | usually installed; otherwise [download](https://aka.ms/vs/17/release/vc_redist.x64.exe) |

---

## How to use it

| Do this | What happens |
|---|---|
| Hover the island | it opens (or on click — see Settings) |
| Move the mouse away | it folds back |
| **Drag** it | it moves anywhere and remembers the spot |
| **Flick up** | it hides; a thin strip stays at the top |
| Click / pull the strip | it comes back |
| **Click the character** | it shows a random emotion 🙂 |
| Right-click | menu: hide, theme, settings, exit |
| Drop a file on it | smart file tools (PDF, images, ZIP, LAN share) |

## Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl` + `Alt` + `I` | show / hide the island |
| `Ctrl` + `Alt` + `S` | screenshot of a region |
| `Ctrl` + `Alt` + `R` | start / stop screen recording |
| `Ctrl` + `Alt` + `T` | dark ↔ light theme |
| `Alt` + `Space` or `Ctrl` + `Alt` + `Space` | command bar (another shortcut or none: Settings → General) |

In the screenshot editor: `Ctrl+Z` undo, `Ctrl+C` copy, `Ctrl+S` save, `Esc` close.

---

## Characters

<p align="center">
  <img src="docs/screenshots/en/settings-pets.png" width="49%" alt="Settings & Custom Pet Studio">
  <img src="docs/screenshots/en/friends.png" width="49%" alt="LAN Friends & Pet Reactions">
</p>

<p align="center"><img src="docs/screenshots/characters.png" width="80%" alt="Built-in characters"></p>

Pick one in **Settings → Pets** (37 built-in characters or import your own PNG in **Custom Pet Studio**). It lives in the pill, detached orb, or open menu, and it:

- follows the cursor with its eyes and blinks;
- dances to music, thinks while AI agents work, and falls asleep when you're away;
- hops when you press buttons or switch pages, cheers when you switch something on, types along when you type;
- can hop out of the detached orb and chase your cursor around the screen.

**Click it** for one of seven emotions: love, anger, surprise, sadness, dizziness, laughter or cool sunglasses.

<p align="center"><img src="docs/screenshots/emotions.png" width="95%" alt="Seven emotions"></p>

**Claude** is the orange starburst and **Claude Code** is the pixel mascot that types on a laptop when you chat. **Hand-drawn mode** animates characters on twos (12 fps) with a trembling ink outline.

<p align="center"><img src="docs/screenshots/chat-buddy-sketch.png" width="90%" alt="Claude Code typing on a laptop, hand-drawn"></p>

---

## AI Agents & Claude Code on the island

<p align="center"><img src="docs/screenshots/en/agent.png" width="60%" alt="Agent Tab & Antigravity Live"></p>

- **Antigravity Live:** Mirrors your active Antigravity session in real time inside the **Agent** tab.
- **Claude Code / Gemini CLI / Codex CLI:** Connect your local CLI tools and handle permission prompts (**Allow / Deny / In terminal**) right on the island.

---

## Privacy and security

`liuxinh` collects nothing and has no telemetry. Network requests happen only for features you explicitly use:

| Feature | Where | What is sent |
|---|---|---|
| Weather | open-meteo.com / nominatim.openstreetmap.org | your city name / coordinates |
| Lyrics | lrclib.net | track title and artist |
| "Translate" in screenshot editor | translate.googleapis.com | the recognised text, **only when you click** |
| Web AI Chat | the chat site you picked | what you type into the chat |
| Calendar | your ICS link | — |
| LAN Share & Friends | Local Wi-Fi / Hotspot only | files/text/stickers between your devices |

OCR, PDF/Office tools, QR codes, screen recording, and clipboard history work **100% locally**. Settings and notes are in `%APPDATA%\DynamicIsland`, chat logins in `%LOCALAPPDATA%\DynamicIsland\WebView2`, and logs in `%LOCALAPPDATA%\DynamicIsland\log.txt`.

Security measures are described in **[SECURITY.md](SECURITY.md)**.

---

## FAQ

**Is it free?** Yes, completely: no subscription, no ads, MIT license.

**Is there a Linux or macOS version?** No, Windows 10 and 11 only (built with WPF).

**Does it need the internet?** Only for weather, song lyrics/translation, Web AI chats, updates, and optional web music. All PDF/Office/Image/ZIP tools, OCR, QR, screen recording, clipboard, and LAN Share work offline/on local Wi-Fi.

**The blue "Windows protected your PC" window.** The app isn't signed with a paid certificate. Click *More info → Run anyway*.

**The island disappears in games.** That's on purpose ("Hide in games and full screen"). Turn on "In games, show FPS and load instead of hiding", or switch exclusive fullscreen games to borderless windowed.

**The island is missing from my screenshots.** By default it stays out of screenshots, recordings and screen sharing. Turn off *Hide the island in screenshots and screen sharing* in Settings if you want to capture it.

**My headset battery isn't shown.** Some headsets (for example Logitech G435) don't report battery to the PC at all.

---

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/Luuxinhxinh/liuxinhxinh.git
cd liuxinhxinh
dotnet run --project DynamicIsland.csproj -c Release
```

Publish a single-file self-contained `liuxinh.exe`:

```bash
dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o ./publish
```

### Project layout

```text
liuxinhxinh/
├── Island/          # MainWindow partial modules (Media, Weather, Share, Agent, Tools, TaskMgr, PetOrb, Liquid, Glass…)
├── Services/        # Core services (LanShareService, OfficeToolsService, WeatherService, Loc, Settings, Updater…)
├── Views/           # Custom WPF controls & windows (SettingsWindow, CharacterView, IslandEffectView…)
├── Assets/          # App icon/logo, skins, localization tables (vi, en, ru, uk, es, de, pt, zh)
├── tests/           # Unit & render tests
├── MainWindow.xaml(.cs)
├── App.xaml(.cs)
└── DynamicIsland.csproj
```

---

<div align="center">

Made with love for the little things · [MIT License](LICENSE)

</div>
