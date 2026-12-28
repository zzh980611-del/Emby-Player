# Windows validation checklist

No Windows build, executable, or automated build workflow has been run or added.
 
1. Restore the pinned .NET 8 and Windows App SDK dependencies; compile x64 and start on Windows 10/11.
2. Place a compatible mpv.exe in mpv/ and mpv-2.dll or libmpv-2.dll in the application folder (plus matching native libraries); verify both engines and the uninstaller.
3. Test login, restart and DPAPI restore; confirm settings.json contains encrypted Secret only, not password or Token. Test different accounts and reverse-proxy base paths over HTTPS.
4. Browse >60 items, series/seasons, search, favorites, resume, poster load and version selection. Verify permissions and disabled transcode server behavior.
5. Verify direct play, direct stream, bitrate caps and resolution against server dashboard; validate HLS seeking, progress, stop, reconnect and next episode including season boundaries.
6. Test embedded/external mpv on different DPI monitors, fullscreen, keyboard, pause, seek, chapter, screenshot and external-player exit.
7. Test SRT, ASS fonts and effects, PGS, VobSub, dual track layout, subtitle offsets, server provider search, failed provider and unsupported format.
8. Test unencrypted ISO/BDMV from local and mapped paths, correct title selection and chapter navigation. Full menus and remote ISO streaming remain unsupported.
9. Test SDR, HDR10, HLG and Dolby Vision sources with a real HDR display. Record renderer state separately from the display's actual input signal. Never label Dolby Vision/FEL as verified without a real compatible pipeline.
10. Test TrueHD/Atmos, E-AC-3/Atmos and DTS-HD MA/DTS:X with an HDMI AVR, PCM fallback, exclusive mode, hardware decode and sustained high-bitrate media.
11. Test PotPlayer launch (user-installed), token warning, and inability to report authoritative progress; do not advertise full PotPlayer synchronization.
12. Validate third-party redistribution licenses, dependencies, publisher signing and install/uninstall before release.

Startup regression: run both architectures without existing settings; verify login screen, saved-account restore, settings, repeated library navigation, and opening the first video. Examine startup.log if any crash occurs.

v0.4.0: Verify home rails, hero backdrop and detail navigation in both themes. Verify custom and installation-directory logs with non-writable-folder fallback; both shortcut options on clean install/upgrade. CI smoke uses a generated AVI to exercise embedded IPC, decode, pause and seek. Reproduce the user's actual Emby playback on Windows; a smoke pass does not establish remote, HDR or device-specific compatibility.

v0.4.1: x64 only; test libmpv worker initialization, private pipe, decoded video, seek, pause and worker cleanup. Test remote Emby sources and actual Windows GPU separately.

Native runtime: inspect mpv-runtime-manifest.json for missing required imports (must be empty), run the worker --probe without MSYS2 installed, and test both packaged executables on a clean Windows x64 machine. Dynamic optional dependencies and GPU drivers require separate verification.

v0.4.2: Verify slow and disconnected servers, rapid home/library/settings switching, partial failure, retry and actual artwork loading. CI fixture intentionally delays requests, cancels via settings, injects a failed movie request and then verifies successful home/library. No actual server credentials are used in CI.

1.0: verify startup with unreachable saved server, navigation to settings while home/detail loading, cancelled stale requests, partial failure and retry, ordinary media-library browsing. Validate online-update version comparisons 1.0 vs 1.0.0.0 and 1.9 vs 2.0. No release until mandatory smoke tests pass.

Version policy: retries/fixes of an unreleased failed build stay on the same version. Run numbers and commits identify attempts; a successful candidate still requires real-machine validation. Regression: open settings while home is loading, before and after playback, with visible page layout. Capture crash diagnostics for native failures without publishing raw dumps.

EXE-only gate: verify EmbyPlayer.pri/App.xbf and runtime PRIs, run UI and video smoke in publish, build installer, install silently into a fresh CI directory, verify files and repeat the same smoke suite from the installed application. ZIP and x86 are paused. Test real machine installation, optional shortcuts and update afterward.

Initial video regression: open a movie at restored/default window size, without maximizing or dragging; verify sound and image appear together, resize, maximize/restore, toggle fullscreen and settings panel, reopen a second movie. CI checks visible native child and measured dimensions before and after resizing, and decoded frames. Real GPU presentation remains a manual test.

Navigation appearance: on a slow server first visit shows static theme-matched poster/hero shapes, not loading paragraphs. Return within 30s: reuse metadata and recent art without repeated API calls; after expiry fetch again. Verify both themes, rapid switching, empty sections, real failure/retry and account isolation. Existing video playback/installed EXE gates remain mandatory.

Performance regression: test a large library, fast scrolling and cancellation, verify recycled cards never display another item's image, 24-item pagination, latest endpoint compatibility, home rails only load near the viewport, and compare server request latency via startup.log. CI uses a 24-item fixture with delayed image responses; real scroll frame rate and actual server latency still need user validation.
