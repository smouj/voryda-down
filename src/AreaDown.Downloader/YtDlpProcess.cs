using System.Diagnostics;
using System.Text.RegularExpressions;
using AreaDown.Core;

namespace AreaDown.Downloader;

/// <summary>
/// Wraps yt-dlp.exe as an external process. Supports progress reporting and cancellation.
/// </summary>
public sealed class YtDlpProcess : IDisposable
{
    private const string OutputPathMarker = "__VORYDA_OUTPUT__";
    private Process? _process;
    private Process? _postProcess;
    private DownloadSettings? _settings;
    private string? _ffmpegPath;
    private readonly TaskCompletionSource<string> _outputPathAvailable = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _disposed;

    /// <summary>
    /// Fired when a parsed progress line is received from yt-dlp.
    /// </summary>
    public event EventHandler<DownloadEvent>? ProgressReceived;

    /// <summary>
    /// Fired when yt-dlp exits. The exit code is provided.
    /// </summary>
    public event EventHandler<int>? Exited;

    /// <summary>
    /// Whether a download is currently in progress.
    /// </summary>
    public bool IsRunning =>
        (_process is not null && !_process.HasExited) ||
        (_postProcess is not null && !_postProcess.HasExited);

    /// <summary>
    /// Finds the yt-dlp executable. Checks next to the app exe first, then PATH.
    /// </summary>
    public static string FindYtDlp()
    {
        // Check next to the running executable (extraResources / publish folder)
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var bundled = Path.Combine(appDir, "yt-dlp.exe");
        if (File.Exists(bundled))
            return bundled;

        // Check extraResources subfolder (single-file publish layout)
        var extra = Path.Combine(appDir, "extraResources", "yt-dlp.exe");
        if (File.Exists(extra))
            return extra;

        // Fall back to PATH
        var pathExe = FindInPath("yt-dlp.exe");
        if (pathExe is not null)
            return pathExe;

        throw new FileNotFoundException(
            "yt-dlp.exe not found. Place it next to AreaDown.exe or install it on your PATH.");
    }

    /// <summary>
    /// Finds the ffmpeg executable. Checks next to the app exe first, then PATH.
    /// </summary>
    public static string FindFfmpeg()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var bundled = Path.Combine(appDir, "ffmpeg.exe");
        if (File.Exists(bundled))
            return bundled;

        var extra = Path.Combine(appDir, "extraResources", "ffmpeg.exe");
        if (File.Exists(extra))
            return extra;

        var pathExe = FindInPath("ffmpeg.exe");
        if (pathExe is not null)
            return pathExe;

        throw new FileNotFoundException(
            "ffmpeg.exe not found. Place it next to AreaDown.exe or install it on your PATH.");
    }

    /// <summary>Finds a supported JavaScript runtime needed for full YouTube extraction.</summary>
    public static YouTubeJavaScriptRuntime? FindYouTubeJavaScriptRuntime()
    {
        var candidates = new[]
        {
            (Name: "deno", FileName: "deno.exe", MinimumMajor: 2, MinimumMinor: 3),
            (Name: "node", FileName: "node.exe", MinimumMajor: 22, MinimumMinor: 0)
        };

        foreach (var candidate in candidates)
        {
            var path = FindTool(candidate.FileName);
            if (path is null) continue;

            var version = TryGetVersion(path);
            var match = version is null ? Match.Empty : Regex.Match(version, @"\d+(?:\.\d+)+");
            if (!match.Success) continue;

            var parts = match.Value.Split('.');
            if (!int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor)) continue;
            if (major < candidate.MinimumMajor || (major == candidate.MinimumMajor && minor < candidate.MinimumMinor)) continue;

            return new YouTubeJavaScriptRuntime(candidate.Name, path, version!);
        }

        return null;
    }

    public static bool IsYouTubeUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Fetches a single item's metadata as JSON for the pre-download preview.</summary>
    public static async Task<string> GetVideoInfoAsync(string url, CancellationToken cancellationToken = default)
    {
        // Resolving PATH can touch slow or unavailable locations. Keep it off the UI thread.
        var tools = await Task.Run(() =>
        {
            var executable = FindYtDlp();
            var runtime = IsYouTubeUrl(url) ? FindYouTubeJavaScriptRuntime() : null;
            return (Executable: executable, Runtime: runtime);
        }, cancellationToken).ConfigureAwait(false);

        if (IsYouTubeUrl(url) && tools.Runtime is null)
            throw new InvalidOperationException("YouTube necesita Deno 2.3 o Node.js 22 para analizar el video. Instala uno de esos motores y vuelve a intentarlo.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = tools.Executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            }
        };
        process.StartInfo.ArgumentList.Add("--dump-single-json");
        process.StartInfo.ArgumentList.Add("--no-warnings");
        process.StartInfo.ArgumentList.Add("--no-playlist");
        process.StartInfo.ArgumentList.Add("--no-check-formats");
        if (tools.Runtime is not null)
        {
            process.StartInfo.ArgumentList.Add("--js-runtimes");
            process.StartInfo.ArgumentList.Add(tools.Runtime.YtDlpArgument);
        }
        process.StartInfo.ArgumentList.Add(url);
        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var output = await outputTask;
        if (process.ExitCode != 0)
        {
            var error = await errorTask;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "yt-dlp no pudo leer los datos de este enlace." : error.Trim());
        }
        _ = await errorTask;
        return output;
    }

    /// <summary>
    /// Starts a yt-dlp download with the given settings.
    /// </summary>
    /// <param name="settings">Download settings.</param>
    /// <param name="ffmpegPath">Path to ffmpeg for merging. Null to skip --ffmpeg-location.</param>
    public void Start(DownloadSettings settings, string? ffmpegPath = null)
    {
        if (ffmpegPath is null)
        {
            try { ffmpegPath = FindFfmpeg(); }
            catch (FileNotFoundException) { }
        }

        var runtime = IsYouTubeUrl(settings.Url) ? FindYouTubeJavaScriptRuntime() : null;
        ValidateRequirements(settings, ffmpegPath, runtime);
        StartCore(FindYtDlp(), settings, ffmpegPath, runtime);
    }

    /// <summary>Resolves external tools away from the UI thread, then starts the download.</summary>
    public async Task StartAsync(DownloadSettings settings, CancellationToken cancellationToken = default)
    {
        var tools = await Task.Run(() =>
        {
            var ytDlp = FindYtDlp();
            string? ffmpeg = null;
            try { ffmpeg = FindFfmpeg(); }
            catch (FileNotFoundException) { }
            var runtime = IsYouTubeUrl(settings.Url) ? FindYouTubeJavaScriptRuntime() : null;
            return (YtDlp: ytDlp, Ffmpeg: ffmpeg, Runtime: runtime);
        }, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        ValidateRequirements(settings, tools.Ffmpeg, tools.Runtime);
        StartCore(tools.YtDlp, settings, tools.Ffmpeg, tools.Runtime);
    }

    private static void ValidateRequirements(DownloadSettings settings, string? ffmpegPath, YouTubeJavaScriptRuntime? runtime)
    {
        if (IsYouTubeUrl(settings.Url) && runtime is null)
            throw new InvalidOperationException("YouTube necesita Deno 2.3 o Node.js 22 para descargar. Instala uno de esos motores y vuelve a intentarlo.");

        if (ffmpegPath is null && settings.Clip is not null)
            throw new FileNotFoundException("Para recortar un tramo se necesita FFmpeg. Coloca ffmpeg.exe junto a AreaDown.exe o instálalo en PATH.");

        if (ffmpegPath is null && settings.Quality == "audio")
            throw new FileNotFoundException("Guardar audio como M4A requiere FFmpeg. Coloca ffmpeg.exe junto a AreaDown.exe o instálalo en PATH.");

        if (ffmpegPath is null && settings.EmbedMetadata)
            throw new FileNotFoundException("Incrustar metadatos requiere FFmpeg. Coloca ffmpeg.exe junto a AreaDown.exe o instálalo en PATH.");

        if (settings.ExportLandscape16x9 && ffmpegPath is null)
            throw new FileNotFoundException("Exportar en 16:9 requiere FFmpeg. Coloca ffmpeg.exe junto a AreaDown.exe o instálalo en PATH.");

        if (settings.ExportLandscape16x9 && settings.Quality == "audio")
            throw new InvalidOperationException("El recorte apaisado 16:9 solo se aplica a vídeos.");
    }

    private void StartCore(string ytDlpPath, DownloadSettings settings, string? ffmpegPath, YouTubeJavaScriptRuntime? runtime)
    {
        if (IsRunning)
            throw new InvalidOperationException("A download is already in progress.");

        _settings = settings;
        _ffmpegPath = ffmpegPath;
        var args = BuildArguments(settings, ffmpegPath, runtime);

        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ytDlpPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            },
            EnableRaisingEvents = true
        };

        foreach (var arg in args)
            _process.StartInfo.ArgumentList.Add(arg);

        _process.OutputDataReceived += OnOutputDataReceived;
        _process.ErrorDataReceived += OnErrorDataReceived;
        _process.Exited += OnProcessExited;

        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>
    /// Cancels the running download by killing the yt-dlp process.
    /// </summary>
    public void Cancel()
    {
        try
        {
            if (_process is not null && !_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
            if (_postProcess is not null && !_postProcess.HasExited)
            {
                _postProcess.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process has not started yet or has already exited.
        }
    }

    /// <summary>
    /// Builds the yt-dlp command-line arguments from the download settings.
    /// </summary>
    private static List<string> BuildArguments(DownloadSettings settings, string? ffmpegPath, YouTubeJavaScriptRuntime? runtime)
    {
        var args = new List<string>();

        if (runtime is not null && IsYouTubeUrl(settings.Url))
        {
            args.Add("--js-runtimes");
            args.Add(runtime.YtDlpArgument);
        }

        // Format selection
        args.Add("-f");
        args.Add(settings.GetFormatArg(ffmpegPath is not null));

        // Merge output format
        args.Add("--merge-output-format");
        args.Add(settings.GetMergeFormatArg());

        // Output template
        args.Add("-o");
        args.Add(settings.GetOutputTemplate());

        // FFmpeg location
        if (ffmpegPath is not null)
        {
            args.Add("--ffmpeg-location");
            args.Add(ffmpegPath);
        }

        // Timestamp clipping
        if (settings.Clip is not null)
        {
            args.Add("--download-sections");
            args.Add(settings.Clip.ToDownloadSectionsArg());
            args.Add("--force-keyframes-at-cuts");
        }

        // Progress template for machine-readable output
        args.Add("--progress-template");
        args.Add("download:%(progress.downloaded_bytes)s/%(progress.total_bytes)s %(progress.speed)s %(progress.eta)s");

        // No playlist
        args.Add("--no-playlist");

        // Verbose enough to get progress
        args.Add("--newline");

        if (settings.EmbedMetadata && settings.Quality != "audio") args.Add("--embed-metadata");
        if (settings.EmbedThumbnail && settings.Quality == "audio") args.Add("--embed-thumbnail");
        if (settings.WriteSubtitles && settings.Quality != "audio") { args.Add("--write-subs"); args.Add("--write-auto-subs"); args.Add("--sub-langs"); args.Add("all,-live_chat"); }

        if (settings.ExportLandscape16x9)
        {
            args.Add("--print");
            args.Add($"after_move:{OutputPathMarker}%(filepath)s");
        }

        // The URL
        args.Add(settings.Url);

        return args;
    }

    private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        if (e.Data.StartsWith(OutputPathMarker, StringComparison.Ordinal))
        {
            _outputPathAvailable.TrySetResult(e.Data[OutputPathMarker.Length..].Trim());
            return;
        }
        var evt = YtDlpOutputParser.ParseLine(e.Data);
        if (evt is not null)
            ProgressReceived?.Invoke(this, evt);
    }

    private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        var evt = YtDlpOutputParser.ParseLine(e.Data);
        if (evt is not null)
            ProgressReceived?.Invoke(this, evt);
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (_process is null) return;

        int exitCode;
        try
        {
            exitCode = _process.ExitCode;
        }
        catch (InvalidOperationException)
        {
            exitCode = -1;
        }

        _ = CompleteExitAsync(exitCode);
    }

    private async Task CompleteExitAsync(int exitCode)
    {
        if (exitCode == 0 && _settings?.ExportLandscape16x9 == true)
        {
            try
            {
                ProgressReceived?.Invoke(this, new DownloadEvent(DownloadEventType.Converting, null, null, null, null, null));
                var outputPath = await _outputPathAvailable.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var finalPath = await ConvertToLandscape16x9Async(outputPath);
                ProgressReceived?.Invoke(this, new DownloadEvent(DownloadEventType.Destination, null, null, null, null, finalPath));
            }
            catch (Exception ex)
            {
                ProgressReceived?.Invoke(this, new DownloadEvent(DownloadEventType.Error, null, null, null, null,
                    "No se pudo crear el MP4 apaisado 16:9: " + ex.Message));
                exitCode = -1;
            }
        }

        if (!_disposed) Exited?.Invoke(this, exitCode);
        Cleanup();
        _postProcess?.Dispose();
        _postProcess = null;
    }

    private async Task<string> ConvertToLandscape16x9Async(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(_ffmpegPath) || !File.Exists(_ffmpegPath))
            throw new FileNotFoundException("No se encontró ffmpeg.exe.");
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("yt-dlp no dejó el archivo descargado en la ruta indicada.", sourcePath);

        var sourceExtension = Path.GetExtension(sourcePath);
        var targetPath = sourceExtension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            ? sourcePath
            : Path.ChangeExtension(sourcePath, ".mp4");
        var temporaryPath = Path.Combine(
            Path.GetDirectoryName(sourcePath)!,
            Path.GetFileNameWithoutExtension(sourcePath) + $".voryda-{Guid.NewGuid():N}.mp4");

        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            },
            EnableRaisingEvents = true
        };
        var args = process.StartInfo.ArgumentList;
        args.Add("-hide_banner");
        args.Add("-i");
        args.Add(sourcePath);
        args.Add("-map");
        args.Add("0:v:0");
        args.Add("-map");
        args.Add("0:a?");
        args.Add("-vf");
        args.Add("scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720,setsar=1");
        args.Add("-c:v");
        args.Add("libx264");
        args.Add("-preset");
        args.Add("medium");
        args.Add("-crf");
        args.Add("20");
        args.Add("-pix_fmt");
        args.Add("yuv420p");
        args.Add("-c:a");
        args.Add("aac");
        args.Add("-b:a");
        args.Add("192k");
        args.Add("-map_metadata");
        args.Add("0");
        args.Add("-movflags");
        args.Add("+faststart");
        args.Add("-y");
        args.Add(temporaryPath);

        _postProcess = process;
        try
        {
            if (!process.Start()) throw new InvalidOperationException("No se pudo iniciar FFmpeg.");
            var errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var error = await errorTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"FFmpeg terminó con el código {process.ExitCode}." : error.Trim());

            if (!File.Exists(temporaryPath))
                throw new IOException("FFmpeg no creó el archivo de salida.");
            File.Move(temporaryPath, targetPath, overwrite: true);
            return targetPath;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try { File.Delete(temporaryPath); }
                catch { }
            }
        }
    }

    private void Cleanup()
    {
        if (_process is null) return;

        try
        {
            _process.OutputDataReceived -= OnOutputDataReceived;
            _process.ErrorDataReceived -= OnErrorDataReceived;
            _process.Exited -= OnProcessExited;
            _process.Close();
        }
        catch
        {
            // Swallow cleanup error
        }

        _process = null;
    }

    private static string? FindInPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var cleanDir = dir.Trim().Trim('"');
            try
            {
                var candidate = Path.Combine(cleanDir, exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries and continue checking the rest.
            }
        }

        return null;
    }

    private static string? FindTool(string exeName)
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        foreach (var candidate in new[]
        {
            Path.Combine(appDir, exeName),
            Path.Combine(appDir, "extraResources", exeName),
            FindInPath(exeName)
        })
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static string? TryGetVersion(string executable)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    ArgumentList = { "--version" },
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            if (!process.Start() || !process.WaitForExit(3000))
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                return null;
            }

            var version = process.StandardOutput.ReadToEnd().Trim();
            if (version.Length == 0) version = process.StandardError.ReadToEnd().Trim();
            return version.Length == 0 ? null : version;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Cancel();
        Cleanup();
        _postProcess?.Dispose();
        _postProcess = null;
        _outputPathAvailable.TrySetCanceled();
        _disposed = true;
    }
}

public sealed record YouTubeJavaScriptRuntime(string Name, string Path, string Version)
{
    public string YtDlpArgument => $"{Name}:{Path}";
    public override string ToString() => $"{Name} {Version}";
}
