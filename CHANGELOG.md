# Changelog

## Unreleased

- Enabled YouTube’s JavaScript extraction runtime when a supported Deno or Node.js installation is available.
- Restored YouTube in-app playback by adding the app identity to YouTube requests in WebView2, and kept the external source link outside the player.
- Kept video previews inside an embedded player or a standalone direct-media player, centered in a 16:9 viewport instead of loading the source webpage.
- Improved the clip-range editor with distinct Inicio/Fin handles, a visible time scale, exact timestamp validation, range-duration feedback, keyboard adjustment and handle swapping when dragged past one another.
- Added the Radar de clips with Trends24 location browsing and yt-dlp-powered YouTube search.
- Made the Radar reusable for any channel, profile or topic; channel/profile and query preferences are configurable and saved locally.
- Added optional JSON, CSV and TXT history imports, local published-clip tracking, and repeat-match hints without a preloaded channel snapshot.
- Added assistant-brief copying and a 16:9 landscape H.264/AAC export path for selected clips.
- Made timestamp clipping and other FFmpeg-dependent operations fail early with a clear requirement message; use a progressive stream when FFmpeg is unavailable for a full video download.
- Preserved yt-dlp’s failure details in the UI and distinguished cancellation from download errors.
- Fixed clipped option labels and controls by replacing the auto-sized options flow with a width-aware grid and scroll area.
- Gave the footer buttons a fixed-height row and sized the startup window to the display's working area and DPI.
- Kept settings actions in a fixed footer and made the preferences content scroll when the display is short.
- Rebuilt the main window around a pre-download video preview with thumbnail and media details.
- Added persistent filename, metadata, thumbnail and subtitle preferences.
- Switched process invocation to structured arguments so URLs and paths with spaces or query strings are preserved.
- Added a self-contained Windows x64 publishing workflow.
- Added links to project help and the other Voryda utilities.
- Reworked the options column to scroll cleanly on shorter windows and increased the default window size.
- Added in-app source-page playback when supported and a two-handle clip timeline synchronized with timestamp fields.

## 1.0.0 - 2026-09-22

- Initial release
- Video download with quality selection (Best, 1080p, 720p, 480p, Audio only)
- Timestamp-based clipping (start/end)
- Real-time progress display with speed and ETA
- Cancel support mid-download
- Remembered save folder and last settings
- System tray icon with hotkey support
