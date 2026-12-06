<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/smouj/voryda-down/main/assets/logo-dark.png?v=4f13fad2ad34f1086d4275045e30e6ec832cca22d27448ff84ec0b835fb0a65f">
    <source media="(prefers-color-scheme: light)" srcset="https://raw.githubusercontent.com/smouj/voryda-down/main/assets/logo.png?v=4f13fad2ad34f1086d4275045e30e6ec832cca22d27448ff84ec0b835fb0a65f">
    <img src="https://raw.githubusercontent.com/smouj/voryda-down/main/assets/logo.png?v=4f13fad2ad34f1086d4275045e30e6ec832cca22d27448ff84ec0b835fb0a65f" alt="Voryda Down app icon" width="180">
  </picture>
</p>

<h1 align="center">Voryda Down</h1>

<p align="center">
  <strong>Preview a media link, choose a format and download with confidence.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%202004%2B%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 version 2004 or later and Windows 11">
  <img src="https://img.shields.io/badge/.NET-8-512BD4?style=flat-square" alt=".NET 8">
  <img src="https://img.shields.io/badge/UI-WinForms-5C2D91?style=flat-square" alt="Windows Forms">
  <img src="https://img.shields.io/badge/engine-yt--dlp%20%2B%20FFmpeg-555?style=flat-square" alt="yt-dlp and FFmpeg">
  <img src="https://img.shields.io/badge/license-MIT-2EA44F?style=flat-square" alt="MIT License">
</p>

<p align="center">
  <a href="#overview">Overview</a> ·
  <a href="#features">Features</a> ·
  <a href="#project-status">Status</a> ·
  <a href="#build-from-source">Build</a> ·
  <a href="#privacy">Privacy</a>
</p>

## Overview

**Voryda Down** is a native Windows front end for [yt-dlp](https://github.com/yt-dlp/yt-dlp). The C# and .NET 8 Windows Forms app provides a focused workflow for HTTP or HTTPS media URLs, quality selection, optional time ranges and local downloads. It launches yt-dlp as a child process and reports progress when yt-dlp provides it.

**yt-dlp is required and is not included in this repository.** Full YouTube extraction also needs Deno 2.3 or later, or Node.js 22 or later; the app detects an installed runtime and passes its path to yt-dlp. FFmpeg is required for clipping, merging separate audio and video streams, converting audio to M4A, and embedding metadata. Without FFmpeg, standard video downloads fall back to a single stream that already contains audio, when the source provides one.

## Features

- Preview title, channel, duration, upload date, thumbnail, approximate size and available resolutions before downloading.
- Preview YouTube inside its embedded player, or play a direct MP4 in a clean player-only view. The player stays centered in a 16:9 viewport, YouTube receives the app identity required by WebView playback, and Voryda Down never loads the source webpage inside the preview. If inline playback is unavailable, it shows the thumbnail and an external source link.
- Mark a clip by dragging the Inicio (I) and Fin (F) handles or typing exact timestamps. The timeline shows its time scale and selected duration; crossing one handle swaps the range ends. Use the arrow keys to move the active handle by one second (five with Shift) and up/down to switch handles.
- Download a video using Best, 1080p, 720p or 480p quality options.
- Save the best available audio stream in M4A format.
- Set optional start and end timestamps using seconds, <code>MM:SS</code> or <code>HH:MM:SS</code>.
- View progress, speed and estimated time when yt-dlp reports those values.
- Embed media metadata and thumbnails, and optionally save available subtitles.
- Customize the download folder and output filename template.
- Check yt-dlp and FFmpeg availability in the app.
- Open **Radar de clips** to browse Trends24 locations, search YouTube, filter reaction/commentary titles and send a selected clip to the download workspace.
- Set an optional channel or project name and search topic. Import your own JSON, CSV or TXT post history, and keep a local list of clips marked as published; possible repeats are flagged for review.
- Export a selected segment as 1280×720 H.264/AAC MP4 with a centered 16:9 crop.
- Cancel an active download.
- Keep playlists disabled; each operation targets a single item.
- Minimize the app to the system tray and restore it later.

## Project status

The project metadata declares version **1.0.0**. No public GitHub Release or release download is available yet.

## Runtime dependencies

The app looks for its command-line tools in this order:

| Tool | Lookup locations |
| --- | --- |
| <code>yt-dlp.exe</code> | Application folder, <code>extraResources</code> folder, then system <code>PATH</code> |
| <code>ffmpeg.exe</code> | Application folder, <code>extraResources</code> folder, then system <code>PATH</code> |
| <code>deno.exe</code> or <code>node.exe</code> | Application folder, <code>extraResources</code> folder, then system <code>PATH</code> |

Place the executables in one of those locations before using the corresponding workflow. yt-dlp is required for downloads. YouTube needs the JavaScript runtime described above; X and other extractors can work without it. FFmpeg is required for time-range downloads and the processing paths described above. Embedded playback uses the Microsoft Edge WebView2 Runtime; if playback is blocked or the runtime is unavailable, the app keeps the thumbnail and offers a link to open the source in your browser. The preview itself contains only an embedded player or direct video player, never the source site's full page.

The available streams and extraction behavior depend on the source service and the installed yt-dlp version.

## Usage

1. Enter an HTTP or HTTPS media URL. Preview details with **Ver video** if you want; preview is optional.
2. Select a video quality or **Audio only (M4A)**.
3. After loading a preview, drag the timeline handles to mark a segment. You can also enter start and end times directly, with or without a preview. Set the output filename and metadata/subtitle options as needed.
4. Choose the destination folder and start the download. Use **Cancelar** to stop it.

Timestamp examples:

    83
    1:23
    0:01:23

## Local data

| Item | Location or default |
| --- | --- |
| Settings | <code>%APPDATA%\AreaDown\settings.json</code> |
| Radar history | <code>%APPDATA%\AreaDown\radar-history.json</code> |
| Default download folder | <code>%USERPROFILE%\Downloads</code> |
| Remembered values | Last URL, quality, destination folder, filename template, metadata/subtitle options, Radar channel/profile and search topic |

The <code>AreaDown</code> settings path and internal project names are retained for compatibility while the public product name is Voryda Down.

The Radar reads trends from [Trends24](https://trends24.in/) when opened and refreshes every 30 minutes while open. It starts with an empty history: import your own JSON, CSV or TXT posts to check for likely repeats, and add selected clips with **Marcar publicado**. Title matching is a warning aid, not a guarantee that a clip is unique; review the source before posting. The reaction filter checks the search title and channel name.

**Copiar brief IA** places a Spanish research request on the clipboard, including the selected country, current trends, optional channel/profile, search topic, selected result and a sample of your imported history. Paste it into the assistant chat to request a manual search.

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11.
- .NET 8 Desktop Runtime to run a framework-dependent build. The documented self-contained build bundles .NET.
- Microsoft Edge WebView2 Runtime for in-app playback; metadata and thumbnail preview remain available without it.
- .NET 8 SDK to build from source.
- yt-dlp for all downloads; Deno 2.3+ or Node.js 22+ for full YouTube support.
- FFmpeg for time-range downloads, stream merging, M4A conversion, and metadata embedding.

## Build from source

    git clone https://github.com/smouj/voryda-down
    cd voryda-down
    dotnet build -c Release
    dotnet run --project src\AreaDown.App\AreaDown.App.csproj

Create a self-contained Windows x64 build with the runtime files beside the app. This avoids the extraction step required by single-file publishing and gives faster cold starts:

    dotnet publish src\AreaDown.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -p:PublishReadyToRun=true -o publish\win-x64

This build includes the .NET runtime. Run `AreaDown.exe` from the publish folder. `yt-dlp.exe` and `ffmpeg.exe` remain separate tools; place them next to `AreaDown.exe` (or install them on `PATH`). The `publish/win-x64` output is local build output and is not tracked in Git.

This repository keeps its product and developer guidance in this README.

## Privacy and responsible use

Voryda Down stores settings locally and has no account system or application telemetry in the current code. Downloading is a network operation: yt-dlp connects to the URL and may contact services required by the source site.

Use the app only for content you are authorized to download. yt-dlp and FFmpeg are independent projects and are distributed under their own licenses.

## License

Voryda Down is distributed under the [MIT License](LICENSE).

---

<p align="center">
  <strong>Voryda</strong><br>
  Focused Windows utilities.
</p>

<p align="center">
  <a href="https://github.com/smouj/voryda-snap">Snap</a> ·
  <a href="https://github.com/smouj/voryda-rec">Rec</a> ·
  <a href="https://github.com/smouj/voryda-down">Down</a> ·
  <a href="https://github.com/smouj/voryda-cut">Cut</a>
</p>
