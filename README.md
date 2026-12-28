# Emby Player · v0.3.0 development

Windows 10/11 x64 native WinUI 3 client. This is source code, not a verified release or installer. No GitHub Actions workflow is included at the user's request.

## Implemented in source (Windows build and runtime validation pending)
- Emby authentication, saved multi-server accounts and DPAPI encrypted tokens; no passwords saved.
- Poster browsing, movie/series folders, search, favorites, recent and resume sections, pagination, sort, details, playback versions, original and bitrate-limited playback requests.
- Embedded libmpv HWND, independent mpv using named pipe IPC, optional installed PotPlayer.
- Play/pause, seek, volume, fullscreen, speed, chapter selection, aspect ratio, screenshot, track selection, dual subtitles, local and server external subtitles, subtitle font/color/position/outline and audio/subtitle delays.
- Playback start/progress/stop check-ins for libmpv and external mpv; auto-next through the server episode endpoint, with a current-list fallback; manual intro/credits skip when server markers are available.
- Local or mapped unencrypted ISO/BDMV through a libbluray-enabled mpv build, title number selection; original file download to a chosen local path.
- HDR render configuration, SDR conversion, hardware decode, WASAPI bitstream settings and diagnostic properties.
- Light/dark/system themes; manual Inno Setup installer definition.

## Dependencies and verification
- Windows App SDK 1.6 and .NET 8 x64; pin/verify package versions before packaging.
- Provide a compatible x64 mpv executable and libmpv DLL (and all runtime dependencies) from a trusted build with FFmpeg, libass, libbluray and gpu-next enabled. Review redistribution license/source requirements before releasing.
- Windows compile, app startup, DPI / HWND layout, real Emby server tests, subtitles and HDR/HDMI passthrough hardware tests are still required.
- Blu-ray menus, AACS/BD+ encrypted discs, network ISO/BDMV browsing and complete seamless branching are not claimed. The current UI opens an unencrypted local/mapped disc. Playlist number entry is not full playlist enumeration.
- True Dolby Vision output, FEL reconstruction, HDR10+ dynamic metadata passthrough, Dolby MAT/AC-4 and Atmos output are not verified. Source tags and renderer stats are not proof of actual display/receiver output.
- PotPlayer is not redistributed; its remote URL contains the access token (explicit warning). Its resume/progress/track control is not synchronized. External mpv IPC is intended for the current local session only.
- Bitrate and resolution requests depend on server-supported transcoding; original mode fails rather than silently transcoding. Optional experimental one-way bitrate reduction after repeated cache stalls; manual custom bitrate and max width settings. No guaranteed adaptive bitrate or automatic quality upgrade.
- Online subtitle search and download use the configured Emby server provider. A background download manager, robust live adaptive bitrate switching, full playlist enumeration, native Dolby Vision output and actual output-device capability detection are not yet implemented.
- This public repo contains no server credentials. Use HTTPS when possible. Only connect to a trusted server, since playback engines may follow media redirects.

Additional source changes: compact overlay, topmost toggle, frame stepping, custom bitrate/resolution, optional disk cache and subtitle encoding, foreground download progress and cancellation. Still requires Windows build and device validation.

## v0.3.2 startup diagnostics
Login-first startup, lazy playback controls, persistent library view, and local startup log at `%LOCALAPPDATA%\EmbyPlayer\logs\startup.log`. The Windows workflow checks that the initial window loads and remains running before packaging. This does not establish playback compatibility.

## v0.4.0
UI is independently implemented with Mambo (https://github.com/Aaleo73/Mambo, GPL-3.0-or-later) as a visual reference: icon navigation and search, monochrome light/dark surfaces, featured backdrop and horizontal rails, full-page detail, collapsible playback controls. No Mambo source/assets are copied; not pixel-identical. Default embedded mpv now runs as a bundled isolated child process hosted in the client window; native libmpv implementation remains experimental and is not used by default. Select log folder in Settings; installers have optional Start Menu and desktop shortcuts. Cloud gate tests local video decoding, pause and seek; real Emby media, GPU/HDR, subtitle and device compatibility still need tests.

## v0.4.1
x64-only release (x86 paused). The embedded player now uses a dedicated .NET worker hosting libmpv directly and a private current-user named pipe verified against the worker PID. The mpv executable remains available as a separate external engine. CI requires decoded local video, pause and seek before packaging. This is an independently implemented Mambo-inspired interface, not a port of its UI or D3D11 composition engine.

UI refinement uses a 208-DIP sidebar, neutral selection indicator, larger hero artwork, rounded poster/landscape cards, grouped settings and a dark playback control surface. Native caption bar and separate HWND video surface remain for compatibility; visual parity with Mambo is not verified.

Native startup diagnostics now include an independent x64 DLL/API/handle probe, explicit dependency-directory loading, exact required-option return values, and configuration-stage errors. The Windows video smoke test requests software D3D11 (WARP when supported) and null audio because the hosted runner may lack an audio device or physical GPU. Video playback, pause and seek remain required; this does not validate real GPU/audio output.

### Native dependency fix (Win32 126)
The x64 workflow now obtains mpv from MSYS2 UCRT64 using the package manager to resolve matching native dependencies, then recursively inspects PE imports for both libmpv and mpv.exe and copies/verifies the DLL closure. Package versions, hashes, imported modules and license files are recorded. Packages are resolved at build time (not yet pinned to an immutable dependency lock). A native API probe and embedded video test remain mandatory before either installer or portable archive is created. Release remains a draft pending runtime and license validation.

## v0.4.2 home responsiveness
Home and library requests release the action gate immediately, use cancellable page-scoped operations, show progress and per-section errors, and limit list payloads/artwork. The Windows smoke now also uses an injected local HTTP fixture to exercise slow home requests, settings navigation, cancellation, partial API failure, successful home and library rendering. Real Emby server and crash logs remain necessary to diagnose any machine-specific failure.

## Version 1.0
Version numbering starts at 1.0 and advances 1.1–1.9, 2.0–2.9, etc. Only x64 is built. Startup restore, home and detail fetching no longer hold the global UI action gate; obsolete requests cancel on navigation. Automatic update checks are non-modal and only notify of stable releases. Home and detail regression tests use a deliberately slow/failing local fake server. Real-server crash diagnosis still requires the affected PC's startup.log. Existing account/settings format is preserved.

### 1.0 build repairs (same release version)
Failed builds and unreleased fixes do not increment the product version. Build numbers and commit IDs distinguish attempts. After the stable release, the next release is 1.1, with 1.9 followed by 2.0. The current WinUI crash investigation removes animated loading controls, builds settings groups without reparenting XAML elements, cancels obsolete requests asynchronously, and exercises slow-home navigation both before and after video playback. CI logs Windows crash events and analyzes a local WER minidump if the debugger is available; raw dumps are not published. The exact cause of 0xC000027B remains unconfirmed until runtime diagnostics and regression tests pass.

### 1.0 EXE-only stabilization
Current distribution target is Windows x64 Inno Setup EXE and SHA256SUMS.txt; ZIP portable and x86 builds are paused. Previous build 24 crashed in Microsoft.UI.Xaml.dll default-style lookup (stowed 0x800f1000). The publish log generated EmbyPlayer.pri and App.xbf in bin but did not show either being copied to publish. The workflow now explicitly copies these application resources, checks them alongside runtime PRIs, and runs the same mandatory home/navigation and playback smoke suite from both publish and the actual installed EXE. Existing portable users are offered the installer on future updates. Version stays 1.0 until a stable release succeeds. The missing resource hypothesis still requires runtime confirmation.

### 1.0 initial embedded video geometry repair
The first x64 EXE candidate passed build 25 and real-user playback was reported, but the video only appeared after resizing/maximizing. The embedded HWND is now created visible at measured, stable XAML bounds before libmpv initializes; native child dimensions are synchronized after renderer configuration and during layout changes. The smoke test verifies visible native child geometry before any window resize, then after resizing and restoring. This checks renderer configuration and window geometry, not actual pixel presentation on every GPU. Version 1.0 is retained because the previous candidate is still a draft. EXE-only, x64-only.

### 1.0 quieter navigation
The previous EXE candidate (build 26) passed CI and the user confirmed normal playback. This change is limited to navigation: theme-aware static hero/poster placeholders instead of loading paragraphs, hide empty home rails, reuse recent metadata for 30 seconds and bounded in-memory artwork for five minutes (48 posters, six backdrops). Caches are isolated per live account/session, cleared on account change and metadata invalidated on playback return and favorites/watched changes. Slow or failing requests remain cancellable and real errors retain retry controls. No player engine, installer format or product version changes; x64 EXE only. New smoke assertions verify cached navigation and the cold library placeholder.

### 1.0 navigation performance
Use WinUI ItemsWrapGrid recycling with phased thumbnail realization, single data-source assignment and 24-item pages (library roots remain up to 60). Home requests use 10 items per rail and the Emby latest endpoint (with compatibility fallback); metadata fields are lighter, HTTP compression is enabled, and recent data is reused for 60 seconds. Home rail thumbnails are requested near the viewport; small artwork has separate cache keys from the hero, 3 thumbnail slots and a dedicated hero slot. No full-size empty featured placeholder on cold home. CI adds a multi-item slow-thumbnail scroll fixture, data-source and pagination checks, dispatcher heartbeat, and records browse timings. These are structural optimizations, not measured real-server speedups. Playback engine and EXE-only x64 v1.0 unchanged.
