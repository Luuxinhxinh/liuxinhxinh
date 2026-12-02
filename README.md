<div align="center">

<img src="Assets/logo.png" width="112" alt="liuxinh logo">

# liuxinh

### Floating Dynamic Island for Windows 10 & 11

**A fast, 60 FPS desktop island at the top of your screen** — combining media & smart playlists, 2-way LAN file/text sharing, offline PDF & Office tools, AI Agent live monitoring, screen capture, weather, system monitor, and interactive pets.

[![Download](https://img.shields.io/badge/Download-liuxinh-30D158?style=for-the-badge&logo=github)](https://github.com/Luuxinhxinh/liuxinhxinh/releases)
![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0A84FF?style=for-the-badge&logo=windows)
![.NET 10](https://img.shields.io/badge/.NET-10-5E5CE6?style=for-the-badge&logo=dotnet)
[![MIT License](https://img.shields.io/badge/license-MIT-8E8E93?style=for-the-badge)](LICENSE)

<br>

<img src="docs/screenshots/liuxinh-island.jpg" width="680" alt="liuxinh Dynamic Island">

</div>

> 🌍 **8 languages:** Tiếng Việt, English, Русский, Українська, Español, Deutsch, Português, 中文 — auto-detected from Windows or selectable in **Settings → General → Language** (applies to both the Island and Settings window).

---

## Features

### 🏝️ Dynamic Island & Visual Effects
- **Compact Pill & Notch Modes:** Floats smoothly or docks flush to the top screen edge; auto-expands on hover/click, hides in fullscreen games, and supports multi-monitor placement.
- **60 FPS Spring & Morph Engine:** Hardware-light transitions with configurable roundness, scale, Dark/Light Settings theme, and 18+ built-in Island skins + custom photo backdrops.
- **Live Borders & Seasonal Scenes:** 12+ audio-reactive border/island effects (`Wave`, `Aurora`, `Neon`, `EQ`, `Breathe`, `Heartbeat`, `Sparkle`, etc.) and 4 seasonal particle scenes (`Spring`, `Summer`, `Autumn`, `Winter`).

### 🎵 Music, Saved Links & Smart Playlists
- **Universal Media Control:** Controls Spotify, Chrome/Edge/Firefox, YouTube, SoundCloud, Apple Music, and local/radio playback with live synced lyrics and real-time audio spectrum.
- **Heart = Save Track + Link:** Liking a track captures its name and direct browser tab URL (or service deep-link) for 1-click reopening.
- **Smart Playlists (Tab-Reuse & Zero-Bloat):** Organize saved tracks into custom playlists (`Tất cả`, `Chill`, `Code`, or create your own), group by source, merge all YouTube tracks into a single `watch_videos` tab, or play mixed web tracks sequentially inside a single reused `WebView2` tab with autoplay.

### 📱 2-Way LAN Share (PC ↔ Phone)
- **Instant QR Web Portal:** Scan the QR code on the same Wi-Fi or Windows Mobile Hotspot to transfer files, photos, videos, **text, and links** both ways with zero cables.
- **Device Management:** Approve/block devices, rename clients, target specific devices, and copy/open shared links in one click.

### 🧰 Offline Office & File Hub (19+ Local Tools)
- **Smart File Drop:** Drag and drop any file onto the Island or Settings dropzone to automatically surface matching tools:
  - **PDF:** Convert Word/Excel/PPT/Images to PDF, Merge, Split, Compress, PDF → PNG images, PDF → Word/Text (WinRT OCR).
  - **Images & Archives:** Format conversion (PNG/JPG/WebP/BMP), Image compression, ZIP pack & unpack.
  - **Office & Screen:** Merge Excel/CSV, Merge Word/Text, AI Document Reader (`.pdf`, `.pptx`, `.docx`), QR Scanner, Screen OCR, Color Picker, Clipboard Text Cleaner.
- **Custom Output Folder:** Save processed files next to the source file (default) or to a dedicated output folder in **Settings → Tools**.

### 🤖 AI Agent & Antigravity Live
- **Antigravity Live:** Real-time mirror of active Antigravity conversations with tool steps, live focus status, and markdown rendering right inside the Island.
- **Local CLI Integration:** Connect directly with `Claude Code`, `Gemini CLI`, and `Codex CLI` from the Agent tab.

### 🖥️ System Monitor, Weather, Productivity & Pets
- **System & Mini Task Manager:** Live CPU, GPU, RAM, Discord call status, mic/camera privacy indicator, headset battery, per-app volume mixer, and a built-in Task Manager (App/All filter, RAM/CPU/Name sort, End Task, Open Folder).
- **Clipboard, Notes, Bookmarks & Calendar:** Clipboard history (text & image preview with drag-out and folders), quick notes, bookmarks, and calendar view.
- **Capture & Screen Recorder:** Region/fullscreen screenshot editor and MP4 screen recorder with configurable FPS, cursor highlight, system audio, and microphone.
- **Accurate Weather:** Open-Meteo + OpenStreetMap Nominatim with **Windows Location GPS** button and direct `lat, lon` coordinate input.
- **Interactive Pets & LAN Friends:** 37 built-in animated characters + **Custom Pet Studio** (custom PNG or split head/body rig), detached Pet Orb / cursor-chasing walker, and 1-code 2-way LAN Friends with live status & stickers.

<div align="center">
<img src="docs/screenshots/liuxinh-settings.jpg" width="680" alt="liuxinh Settings & Tools">
</div>

---

## Project Structure

```text
liuxinhxinh/
├── Island/          # MainWindow partial modules (Media, Share, Agent, Tools, TaskMgr, PetOrb, Liquid, Glass…)
├── Services/        # Core services (LanShareService, OfficeToolsService, WeatherService, Loc, Settings…)
├── Views/           # Custom WPF controls & windows (SettingsWindow, CharacterView, IslandEffectView…)
├── Assets/          # App icon/logo, skins, localization tables (vi, en, ru, uk, es, de, pt, zh)
├── tests/           # Unit & render tests
├── MainWindow.xaml(.cs)
├── App.xaml(.cs)
└── DynamicIsland.csproj
```

---

## Build from Source

**Requirements:** Windows 10/11 (x64) and [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/Luuxinhxinh/liuxinhxinh.git
cd liuxinhxinh
dotnet build DynamicIsland.csproj -c Debug
dotnet run --project DynamicIsland.csproj
```

To publish a single-file self-contained `liuxinh.exe`:

```bash
dotnet publish DynamicIsland.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o ./publish
```

---

## License

[MIT](LICENSE)
