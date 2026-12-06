# Third-party notices

AreaDown is licensed under the MIT License (see `LICENSE`). Its Windows package
includes these separately distributed tools:

| Component | Version | Purpose | License and source |
|---|---|---|---|
| yt-dlp | 2026.11.23 | Site extraction and downloads | The upstream project explains the license for its standalone Windows executable. See `third_party/yt-dlp-LICENSE` and `third_party/yt-dlp-THIRD_PARTY_LICENSES.txt`. Source: https://github.com/yt-dlp/yt-dlp/releases/tag/2026.11.23 |
| FFmpeg | N-129477-g0c92fd587b-20261203 | Merging, conversion, and section downloads | GPL build. See `third_party/FFmpeg-LICENSE.txt`. Source: https://github.com/yt-dlp/FFmpeg-Builds |

The app uses an installed Node.js or Deno runtime for YouTube extraction; it is
detected from the machine and is not included in this package.

The .NET runtime is published self-contained by the .NET SDK and remains
covered by its own runtime licensing terms.
