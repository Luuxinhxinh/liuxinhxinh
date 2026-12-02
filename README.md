<div align="center">

<img src="Assets/logo.png" width="112" alt="liuxinh icon">

<br>

<img src="docs/screenshots/en/compact-music.png" width="420" alt="liuxinh compact island playing music">
<br>
<img src="docs/screenshots/en/compact-idle.png" width="420" alt="liuxinh compact island idle">

# liuxinh

### Floating Dynamic Island for Windows 10 & 11

**A fast, 60 FPS desktop island at the top of your screen.**
Music with live lyrics, saved track links & smart playlists, 2-way LAN file/text sharing, 19+ offline PDF & Office tools, AI Agent live monitoring, weather with GPS/coordinates, timers, screenshots with OCR & translation, clipboard history, bookmarks, notes, calendar, mini task manager, and custom animated pets — all in one smooth, springy island.

**English** · [Русский](README.ru.md)

[![Download](https://img.shields.io/badge/Download-liuxinh-30D158?style=for-the-badge&logo=github)](https://github.com/Luuxinhxinh/liuxinhxinh/releases)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0A84FF?style=for-the-badge&logo=windows)
![.NET 10](https://img.shields.io/badge/.NET-10-5E5CE6?style=for-the-badge&logo=dotnet)
[![MIT License](https://img.shields.io/badge/license-MIT-8E8E93?style=for-the-badge)](LICENSE)

</div>

> 🌍 **8 languages:** Tiếng Việt, English, Русский, Українська, Español, Deutsch, Português, 中文 — auto-detected from Windows,
> or switchable in **Settings → General → Language** (applies to both the Island and the Settings window).

---

## Contents

- [What's new in liuxinh](#whats-new-in-liuxinh)
- [Features](#features)
- [Offline Office & Smart File Tools](#offline-office--smart-file-tools)
- [Pets & Custom Pet Studio](#pets--custom-pet-studio)
- [AI Agents & Antigravity Live](#ai-agents--antigravity-live)
- [Install (2 minutes, no admin rights)](#install)
- [How to use it](#how-to-use-it)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Privacy and security](#privacy-and-security)
- [FAQ](#faq)
- [Build from source](#build-from-source)

---

## What's new in liuxinh

### Latest upgrades
- 🐾 **Pet Studio · Custom Cutout:** Import any photo (`PNG`, `JPG`, `WebP`, or paste `Ctrl+V`), auto-remove background, split **Head / Body** rigs, attach animated eyes & accessories, and pick motion styles (**Bouncy**, **Smooth Float**, **Bass Beat**). Pets can also float in a **Detached Pet Orb** with liquid metaball merge or hop out to chase your cursor.
- 🧰 **19+ Offline Office & File Tools + Smart File Drop:** Drop any file onto the Island or Settings dropzone to auto-surface matching tools (Word/Excel/PPT/Images → PDF, Merge/Split/Compress PDF, PDF → PNG/Word, Image Convert/Compress, ZIP Pack/Unpack, Merge Excel/Word, QR, OCR, Color Picker, AI Document Reader) + configurable **Processed Files Output** folder in Settings.
- 📱 **Redesigned 2-Way LAN Share (Files + Text & Links):** Scan the QR code over Wi-Fi or Windows Mobile Hotspot to send/receive files, photos, videos, **links, and text** both ways with device approval, per-device targeting, and 1-click Copy/Open.
- 🎵 **Heart = Save Track + Link & Smart Playlists:** Liking any playing track saves its title + direct browser tab URL; organize tracks into custom playlists (`Tất cả`, `Chill`, `Code`, or your own), group by source, merge YouTube tracks into **1 `watch_videos` tab**, or play mixed web tracks sequentially inside **1 reused `WebView2` tab** with autoplay.
- 🤖 **Agent Tab & Antigravity Live:** Real-time mirror of active Antigravity conversations alongside local `Claude Code`, `Gemini CLI`, and `Codex CLI`, plus an Antigravity quota bar on Home.
- 👥 **1-Tap LAN Friends:** Pair with friends using a single 8-character code or LAN IP (only one side enters the code), see live online/activity status, and send pet sticker reactions.
- ⚡ **Locked 60 FPS Animations & Smooth Wave/Pet Curves:** Removed per-frame `CombinedGeometry`/redundant `Clip` passes during morphs, deferred heavy tab builds until transitions finish, and upgraded pet bounce & water wave (`QuadraticBezierTo`) rendering.
- 📍 **Exact Weather Coordinates & GPS:** Added a **Windows Location GPS** button and direct `lat, lon` coordinate parsing + district/ward Nominatim lookup.
- 🪟 **Redesigned Settings, Quick Tools Hub & Dark/Light Modes:** Unified sidebar Settings window with Dark/Light theme toggle, Quick Tools capsule popup, and full 8-language translation.

### Earlier milestones (1.1 – 1.8)
- ↔️ **Edge-drag resize & customizable layout:** Drag tabs and Home buttons into your order, hide unused tabs, configure idle pill display (time/date/weather/battery).
- 🎚️ **App volume & Mini Task Manager:** Per-app volume sliders, CPU/GPU/RAM cards, process list (`Apps`/`All`, sort by `RAM`/`CPU`/`A-Z`, End Task, Open Folder), Discord call pill, Focus mode, mic/camera privacy indicators, and headset battery.
- 🫧 **Liquid glass, 18+ Skins & 4 Seasonal Scenes:** Frosted glass with edge refraction, built-in landscape/dream/dark-art skins, custom photo backdrop, 12+ audio-reactive border effects (`Wave`, `Aurora`, `Neon`, `EQ`, `Breathe`, `Heartbeat`, `Sparkle`…), and animated `Spring`, `Summer`, `Autumn`, `Winter` particle scenes.
- 💬 **Web AI Chat, Clipboard, Notes, Bookmarks, Calendar & Widgets:** Embedded Web AI (Claude, Gemini, ChatGPT, DeepSeek), Clipboard history with image zoom & text utilities, Notes, Bookmarks, ICS/natural-language Calendar, and 9 desktop/island widgets.

---

## Features

<p align="center">
  <img src="docs/screenshots/en/home.png" width="49%" alt="Home">
  <img src="docs/screenshots/en/music.png" width="49%" alt="Music & Lyrics">
</p>
<p align="center">
  <img src="docs/screenshots/en/weather.png" width="49%" alt="Weather with GPS & Coordinates">
  <img src="docs/screenshots/en/timer.png" width="49%" alt="Timer, Pomodoro & Stopwatch">
</p>

**Collapsed**, the island shows the time, date, weather, and notification count, and switches automatically to a "live activity" when something happens:

| Activity | What shows on the pill |
|---|---|
| 🎵 **Music** | cover art, spectrum equaliser, and optional synced karaoke lyric line right inside the pill |
| ⏱ **Timer / Pomodoro / Stopwatch** | progress ring and live countdown |
| ⬇️ **Long Jobs & Transfers** | progress ring for zipping, converting, or LAN file transfers |
| 📅 **Calendar** | upcoming event countdown and 1-click meeting join |
| 🎧 **Discord** | separate side pill showing active voice channel / speaking state |
| 🌙 **Do Not Disturb** | remaining focus time |
| 🎮 **Game Mode** | live FPS, CPU, and GPU load overlay |
| 🟠🟢 **Mic & Camera** | active privacy dots whenever an app uses your mic or camera |
| 💬 **Messages & Friends** | unread counter and incoming friend stickers / LAN messages |
| 🤖 **AI Agents** | live Antigravity status and Claude Code Allow / Deny prompts |

**Expanded**, the island gives you full access to every workspace tab:

| Tab | What it does |
|---|---|
| 🏠 **Home** | quick actions (`Screenshot`, `QR code`, `Color picker`, `Clean text`, `Record screen`), mini music player, weather card, notification stack, pinned apps, and **Antigravity quota bar** |
| 🎵 **Music** | controls Spotify, Chrome/Edge/Firefox, YouTube, SoundCloud, Apple Music, local files & radio; synced lyrics ([LRCLIB](https://lrclib.net)), **Heart = save track + direct link**, and **Smart Playlists** (auto-group by site & reuse single tab) |
| ☀️ **Weather** | city, district/ward, **Windows GPS button**, or exact `lat, lon` coordinates: wind compass, humidity, pressure, sun arc, UV index, precipitation, hourly forecast ([Open-Meteo](https://open-meteo.com) + Nominatim) |
| 📝 **Notes** | quick notes organized by folder (`Enter` saves, `Shift+Enter` new line) |
| 📋 **Clipboard** | copied text & image previews with drag-out and folders, **File Shelf**, and **Text Tools** (`Layout`, `UPPER`, `lower`, `Sentence case`, `Transliterate`, `Plain text`, `JSON`, `Base64`, `URL`, `QR`, `Translate`) |
| ⏱ **Timer** | countdown timer, Pomodoro (optional Do Not Disturb), stopwatch |
| 📤 **Share** | 2-way LAN file, photo, video, **text & link** transfer between PC and phone via QR (supports Wi-Fi & Windows Mobile Hotspot) |
| 🔖 **Bookmarks** | pinned files, folders, and web URLs organized into folders |
| 🤖 **Agent** | **Antigravity Live** realtime conversation viewer + `Claude Code`, `Gemini CLI`, `Codex CLI` |
| 👥 **Friends** | 1-side friend code pairing on LAN, live status, and pet reaction stickers |
| 🖥 **System** | Control Center (Wi-Fi, Bluetooth, Airplane, VPN, Clean Desktop, Power), CPU/GPU/RAM, per-app volume sliders, **Mini Task Manager**, Discord/Focus/Privacy/Battery |
| 📅 **Calendar** | natural-language reminders (`18:30`, `tomorrow 9:00`, `in 20 min`) and Google/Outlook ICS sync |
| 🧩 **Widgets** | Clock, EQ, Lyrics, Music, Notes, Photos, System, Visualizer, Weather |
| ⚙️ **Settings & Tools** | full Settings window (`Dark`/`Light`), **19+ offline file tools**, Skins, Custom Pet Studio, Water Reminder, Capture & Language |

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

## Offline Office & Smart File Tools

`liuxinh` includes **19+ local, zero-cloud file tools** accessible from the **Quick Tools** button on the top bar or **Settings → Tools**:

- **Smart File Drop:** Drag and drop any file onto the Island or Settings dropzone to automatically highlight matching tools for `.pdf`, `.docx`, `.pptx`, `.xlsx`, images, or `.zip`.
- **PDF & Office:** Word/Excel/PowerPoint/Images → PDF, Merge PDF, Split PDF, Compress PDF, PDF → PNG images, PDF → Word/Text (WinRT OCR), Merge Excel/CSV, Merge Word/Text, AI Document Reader (`.pdf`, `.pptx`, `.docx`).
- **Images, Archives & Screen:** Image format conversion (`PNG`/`JPG`/`WebP`/`BMP`), Image compression, ZIP pack/unpack, QR Scanner, Screen OCR, Color Picker, Clipboard Text Cleaner.
- **Custom Output Location:** Save results next to the source file (default) or to a dedicated folder configured in **Settings → Tools → Processed Files Output**.

---

## Pets & Custom Pet Studio

<p align="center">
  <img src="docs/screenshots/en/settings-pets.png" width="49%" alt="Settings & Custom Pet Studio">
  <img src="docs/screenshots/en/friends.png" width="49%" alt="LAN Friends & Pet Reactions">
</p>

- **Pet Studio · Custom Cutout:** Import any photo (`PNG`, `JPG`, `WebP`, or `Ctrl+V` from Clipboard), automatically remove the background, optionally split **Head / Body** for rigged bounce, add animated eyes or headphones, and pick a motion style (**Bouncy**, **Smooth Float**, **Bass Beat**).
- **Detached Pet Orb & Cursor Walker:** Float your pet inside a circular orb beside the compact pill that liquid-merges into the Island when expanded, or let it hop out and chase your cursor across the screen.
- **37 Built-in Characters:** Eyes, Cat, Ghost, Robot, Fish, Planet, Slime, Pulse, Bunny, Owl, Dino, Star, Cloud, Claude, Claude Code, Dog, Fox, Panda, Bear, Frog, Penguin, Chick, Pig, Koala, Mouse, Bee, Octopus, Mushroom, Cactus, Alien, Bat, Moon, Sun, Flame, Drop, Heart, Pumpkin — with blinking, cursor-following eyes, music dance, sleep mode, 7 click emotions, and optional 12 fps hand-drawn mode.

---

## AI Agents & Antigravity Live

<p align="center"><img src="docs/screenshots/en/agent.png" width="60%" alt="Agent Tab & Antigravity Live"></p>

- **Antigravity Live:** Mirrors your active Antigravity session in real time inside the **Agent** tab, plus shows live model & token quota on the **Home** tab.
- **Claude Code / Gemini CLI / Codex CLI:** Chat directly with local CLI agents or handle **Claude Code** tool permission prompts (**Allow / Deny / In terminal**) right from the island.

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
| Hover or click the island | it opens (configurable in Settings) |
| Move the mouse away / click outside | it folds back |
| **Drag** it | moves anywhere and remembers position per monitor / app |
| **Flick up** | hides it into a thin top handle |
| Click / pull the handle | brings it back |
| **Click the pet** | shows a random emotion 🙂 |
| Right-click | menu: hide, theme, settings, exit |
| Drop a file on it | smart file tools (PDF, images, ZIP, LAN share) |

## Keyboard shortcuts

| Keys | Action |
|---|---|
| `Ctrl` + `Alt` + `I` | show / hide the island |
| `Ctrl` + `Alt` + `S` | screenshot of a region |
| `Ctrl` + `Alt` + `R` | start / stop screen recording |
| `Ctrl` + `Alt` + `T` | dark ↔ light theme |
| `Alt` + `Space` or `Ctrl` + `Alt` + `Space` | command bar (configurable in Settings) |

In the screenshot editor: `Ctrl+Z` undo, `Ctrl+C` copy, `Ctrl+S` save, `Esc` close.

---

## Privacy and security

`liuxinh` collects nothing and has no telemetry. Network requests happen only for features you explicitly use:

| Feature | Where | What is sent |
|---|---|---|
| Weather | open-meteo.com / nominatim.openstreetmap.org | your city name / coordinates |
| Lyrics | lrclib.net | track title and artist |
| "Translate" in screenshot editor / Text tools | translate.googleapis.com | the text you choose to translate |
| Web AI Chat | the chat site you picked | what you type into the chat |
| Calendar | your ICS link | — |
| LAN Share & Friends | Local Wi-Fi / Hotspot only | files, text, and stickers between your devices |

OCR, PDF/Office tools, QR codes, screen recording, and clipboard history work **100% locally**. Settings and notes are stored in `%APPDATA%\DynamicIsland`, WebView2 profiles in `%LOCALAPPDATA%\DynamicIsland\WebView2`, and logs in `%LOCALAPPDATA%\DynamicIsland\log.txt`.

Security measures are described in **[SECURITY.md](SECURITY.md)**.

---

## FAQ

**Is it free?** Yes, completely: no subscription, no ads, MIT license.

**Is there a Linux or macOS version?** No, Windows 10 and 11 only (built with WPF).

**Does it need the internet?** Only for weather, song lyrics/translation, Web AI chats, updates, and optional web music. All 19+ PDF/Office/Image/ZIP tools, OCR, QR, screen recording, clipboard, and LAN Share work offline / on local Wi-Fi.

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
├── Services/        # Core services (LanShareService, OfficeToolsService, WeatherService, CustomPetService, Loc, Settings…)
├── Views/           # Custom WPF controls & windows (SettingsWindow, CustomPetStudioWindow, CharacterView, IslandEffectView…)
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
