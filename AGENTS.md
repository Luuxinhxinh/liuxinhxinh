# liuxinh (Atoll Fork) — Project Guidelines

## Build, Test & Packaging Workflow
- **Iterative testing (default):** Do NOT publish a single-file executable after every edit. Run a fast Debug build and launch it on the real desktop:
  1. Kill running instance if needed: `Stop-Process -Name "liuxinh","DynamicIsland" -Force -ErrorAction SilentlyContinue`
  2. Build: `dotnet build -c Debug --no-restore -p:DebugType=None`
  3. Launch GUI: ALWAYS use `agent-desktop` (`desktop_launch`) on `C:\Users\ADMIN\.gemini\antigravity\scratch\atoll\bin\Debug\net10.0-windows10.0.19041.0\liuxinh.exe`. Never launch the GUI via `run_command` (isolated session will not show on the user's desktop).
- **Release packaging (ONLY when the user asks, e.g. "gói đi"):**
  - Always keep `-p:IncludeAllContentForSelfExtract=true` (required for `ScreenRecorderLib.dll`).
  - Publish command:
    `dotnet publish -c Release -r win-x64 --self-contained false --no-restore -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o "publish\liuxinh-single"`
  - Copy output to `D:\Downloads\liuxinh.exe`.

## Performance & UI Guardrails
- **Keep RAM lightweight (~95–110 MB):** Keep `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly`, zero WebView2, no window-wide blur/`FrostLoop` in `Lite` mode, and never call `SetProcessWorkingSetSize(-1, -1)`.
- **Text legibility over custom wallpapers:** Keep the dark scrim (`#06080E`, `PhotoDim`), smoky cards (`CardDim`), and `TextShadow` drop shadow on all visible text styles (`Caption`, `Body`, `Muted`, `IslandContent` implicit `TextBlock`, `TrackTitle`, `MusicChips`).
- **Overlay behavior:** Keep PiP-style solid clickable overlay; do not re-introduce auto-dim or click-through lock.
- **Smooth transitions:** Keep tab-switch animations calm and well-damped (avoid large `Kick()` bounces).

## WPF & Multi-Monitor Invariants (Solved Pitfalls)
- **Topmost Popups / ToolTips:** `WatchFullscreen` periodically calls `Native.KeepTopmost(_hwnd)`. Any floating preview, menu, or ToolTip above the island MUST increment `_menusOpen` while open and call `Native.KeepTopmost` on open so it never sinks behind the island.
- **Mixed-DPI Multi-Monitor Capture:** Capture only the monitor under the cursor and position full-screen overlays using physical-pixel `SetWindowPos` (never capture `VirtualScreen` across mixed-DPI displays).
- **Reloading Wallpaper Images:** Load local photo bytes into a `MemoryStream` without `BitmapCreateOptions.IgnoreImageCache` (which throws on `StreamSource`) so replacing an existing wallpaper path updates immediately.
- **Tab Bar & Music Dock Transforms:** Keep `TabStrip` and `MusicChips` excluded in `MainWindow.Apple.cs` `SwellPill()` so mouse-down does not overwrite the `TransformGroup` used for Dock magnification and Taskbar-style tab drag-reorder.
- **Compact-Mode CPU Safety:** Keep the equality guard (`if (_kind == value) return;`) in `Views/CharacterView.cs` and keep background animation timers at low/background priority to avoid UI-thread freezes.

## Key Local Paths
- Logs: `C:\Users\ADMIN\AppData\Local\DynamicIsland\log.txt`
- Settings: `C:\Users\ADMIN\AppData\Roaming\DynamicIsland\settings.json`
