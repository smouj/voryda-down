using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AreaDown.Downloader;

namespace AreaDown.App;

internal sealed record ClipCandidate(string Id, string Title, string Channel, string Url, double? DurationSeconds)
{
    public string DurationLabel => DurationSeconds is null
        ? "—"
        : TimeSpan.FromSeconds(DurationSeconds.Value).ToString(DurationSeconds.Value >= 3600 ? "h\\:mm\\:ss" : "m\\:ss");
}

internal static class ClipResearchService
{
    private static readonly HttpClient Client = CreateHttpClient();

    private static readonly (string Name, string Slug)[] Locations =
    [
        ("España", "spain"),
        ("México", "mexico"),
        ("Argentina", "argentina"),
        ("Estados Unidos", "united-states"),
        ("Global", "")
    ];

    private static readonly Regex TrendLink = new(
        """<a\b[^>]*\bclass=(?:"[^"]*\btrend-link\b[^"]*"|'[^']*\btrend-link\b[^']*'|[^\s>]*\btrend-link\b[^\s>]*)[^>]*>(?<text>.*?)</a>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex Tag = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex ReactionWords = new(
        @"\b(reacci[oó]n(?:es|ando)?|react(?:ion|ing|s)?|coment(?:a|ario|arios|ando)|opini[oó]n|analiz(?:a|ando|is)|resumen|review|watchalong)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<string> LocationNames => Locations.Select(item => item.Name).ToArray();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VorydaDown/1.1 (+https://github.com/smouj/voryda-down)");
        return client;
    }

    public static async Task<IReadOnlyList<string>> GetTrendsAsync(string location, CancellationToken cancellationToken)
    {
        var slug = Locations.FirstOrDefault(item => item.Name == location).Slug;
        var url = slug.Length == 0 ? "https://trends24.in/" : $"https://trends24.in/{slug}/";
        using var response = await Client.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        var trends = TrendLink.Matches(html)
            .Select(match => WebUtility.HtmlDecode(Tag.Replace(match.Groups["text"].Value, "")).Trim())
            .Where(value => value.Length is > 0 and < 100)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Take(60)
            .ToArray();

        if (trends.Length == 0)
            throw new InvalidOperationException("Trends24 ha cambiado el formato de la página y no se pudieron leer las tendencias.");

        return trends;
    }

    public static async Task<IReadOnlyList<ClipCandidate>> SearchYouTubeAsync(
        string query,
        bool excludeReactions,
        CancellationToken cancellationToken)
    {
        var executable = await Task.Run(YtDlpProcess.FindYtDlp, cancellationToken);
        var runtime = await Task.Run(YtDlpProcess.FindYouTubeJavaScriptRuntime, cancellationToken);
        if (runtime is null)
            throw new InvalidOperationException("La búsqueda de YouTube necesita Deno 2.3 o Node.js 22 o posterior. Instala una de esas versiones y reinicia Voryda Down.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            }
        };
        var args = process.StartInfo.ArgumentList;
        args.Add("--flat-playlist");
        args.Add("--dump-single-json");
        args.Add("--no-warnings");
        args.Add("--no-check-formats");
        args.Add("--playlist-end");
        args.Add("20");
        if (runtime is not null)
        {
            args.Add("--js-runtimes");
            args.Add(runtime.YtDlpArgument);
        }
        var searchQuery = excludeReactions
            ? query + " -reacción -reacciones -reaction -react -comentario -comentarios -opinión"
            : query;
        args.Add("ytsearch20:" + searchQuery);

        if (!process.Start())
            throw new InvalidOperationException("No se pudo iniciar yt-dlp para buscar en YouTube.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw;
        }

        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(output))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error)
                ? "yt-dlp no pudo buscar en YouTube. Actualiza yt-dlp e inténtalo de nuevo."
                : error.Trim());

        using var document = JsonDocument.Parse(output);
        if (!document.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<ClipCandidate>();
        foreach (var item in entries.EnumerateArray())
        {
            string? Get(string name) =>
                item.TryGetProperty(name, out var value) && value.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined
                    ? value.ToString()
                    : null;

            var id = Get("id");
            var title = Get("title");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title)) continue;
            var channel = Get("channel") ?? Get("uploader") ?? "Canal de YouTube";
            if (excludeReactions && (ReactionWords.IsMatch(title) || ReactionWords.IsMatch(channel))) continue;

            var url = Get("webpage_url");
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
                url = "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(id);

            double? duration = null;
            if (item.TryGetProperty("duration", out var durationValue) &&
                durationValue.ValueKind == JsonValueKind.Number &&
                durationValue.TryGetDouble(out var seconds))
                duration = seconds;

            results.Add(new ClipCandidate(
                id,
                title.Trim(),
                channel,
                url,
                duration));
        }
        return results;
    }

    public static string BuildAssistantBrief(
        string location,
        IEnumerable<string> trends,
        string query,
        string profileName,
        bool excludeReactions,
        ClipCandidate? selected,
        IEnumerable<string> history)
    {
        var trendList = string.Join(", ", trends.Take(12));
        var clip = selected is null ? "Todavía no hay un candidato seleccionado." : $"- {selected.Title} ({selected.Channel})\n  {selected.Url}";
        var knownPosts = string.Join("\n", history.Where(text => !string.IsNullOrWhiteSpace(text)).Take(35).Select(text => "- " + text));
        var target = string.IsNullOrWhiteSpace(profileName) ? "No se ha indicado un canal concreto; adapta las propuestas al tema de búsqueda." : profileName.Trim();
        var duplicateRule = string.IsNullOrWhiteSpace(knownPosts)
            ? "No hay historial importado; no afirmes que una propuesta es nueva sin comprobar el canal."
            : $"Compara los candidatos con este historial y evita repeticiones evidentes:\n{knownPosts}";
        var reactionRule = excludeReactions
            ? "Prioriza la grabación original y excluye reacciones, resúmenes o gente comentando el vídeo de otro."
            : "Indica claramente si la propuesta es una grabación original, una reacción o un comentario.";

        return $"""
            Encuentra hasta 3 clips de vídeo que encajen con el canal o proyecto indicado.

            Canal o perfil: {target}
            Tema o búsqueda solicitada: {query}
            {reactionRule}

            Tendencias de X ({location}): {trendList}

            Candidato seleccionado:
            {clip}

            {duplicateRule}

            Para cada propuesta, incluye enlace al vídeo, quién aparece, motivo por el que encaja con el tema, timestamps exactos de entrada y salida, duración propuesta, formato horizontal 16:9 y una nota sobre el origen del clip. No inventes timestamps ni afirmes que el vídeo es original si no puedes verificarlo.
            """;
    }
}

internal sealed record PublishedClip(string Title, string Url, DateTime PublishedAt);
internal sealed record RadarHistoryData(List<string> ImportedPosts, List<PublishedClip> PublishedClips);

internal sealed class ClipHistoryStore
{
    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AreaDown", "radar-history.json");
    private static readonly HashSet<string> StopWords = new(
        ("para con por una uno unos unas las los del al que como esto esta este estos esas ese " +
         "desde hasta sobre entre donde cuando quien quienes soy son fue era hay muy mas menos " +
         "the and for with from that this those what when where which video videos youtube twitter " +
         "official full completo completa directo directa").Split(' '),
        StringComparer.Ordinal);

    private readonly List<string> _importedPosts;
    private readonly List<PublishedClip> _published;

    public ClipHistoryStore()
    {
        var data = Load();
        _importedPosts = data.ImportedPosts;
        _published = data.PublishedClips;
    }

    public IEnumerable<string> RecentPostTexts => _importedPosts.Take(35).Concat(_published.Take(20).Select(item => item.Title));
    public int ImportedPostCount => _importedPosts.Count;
    public int PublishedCount => _published.Count;

    public string? FindPossibleDuplicate(ClipCandidate candidate)
    {
        var exact = _published.FirstOrDefault(item =>
            string.Equals(item.Url, candidate.Url, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(VideoId(item.Url), candidate.Id, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return $"Este ID de vídeo ya figura en tu historial: {exact.Title}";

        var titleWords = Words(candidate.Title);
        if (titleWords.Count == 0) return null;

        var comparisons = _published.Select(item => item.Title)
            .Concat(_importedPosts)
            .Select(text => (Text: text, Words: Words(text)))
            .Where(item => item.Words.Count > 0);

        foreach (var match in comparisons)
        {
            var overlap = titleWords.Intersect(match.Words, StringComparer.Ordinal).Count();
            var coverage = overlap / (double)titleWords.Count;
            var likelyDuplicate = (titleWords.Count <= 3 && overlap >= 2 && coverage >= .8) ||
                                 (titleWords.Count > 3 && overlap >= 3 && coverage >= .65);
            if (likelyDuplicate) return $"Posible repetido: «{match.Text}»";
        }
        return null;
    }

    public void MarkPublished(ClipCandidate candidate)
    {
        if (_published.Any(item =>
                string.Equals(item.Url, candidate.Url, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(VideoId(item.Url), candidate.Id, StringComparison.OrdinalIgnoreCase)))
            return;

        _published.Insert(0, new PublishedClip(candidate.Title, candidate.Url, DateTime.Now));
        Save();
    }

    public int ImportFromFile(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var incoming = extension switch
        {
            ".json" => ReadJsonPosts(path),
            ".csv" => ReadCsvPosts(path),
            _ => File.ReadLines(path).Select(line => line.Trim()).Where(line => line.Length > 0).ToList()
        };
        var known = new HashSet<string>(_importedPosts, StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var post in incoming.Select(item => item.Trim()).Where(item => item.Length > 0))
        {
            if (known.Add(post))
            {
                _importedPosts.Add(post);
                added++;
            }
        }
        if (added > 0) Save();
        return added;
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(HistoryPath)!;
            Directory.CreateDirectory(directory);
            var data = new RadarHistoryData(_importedPosts, _published);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            throw new IOException("No se pudo guardar el historial local.", ex);
        }
    }

    private static RadarHistoryData Load()
    {
        try
        {
            if (!File.Exists(HistoryPath)) return new RadarHistoryData([], []);
            var data = JsonSerializer.Deserialize<RadarHistoryData>(File.ReadAllText(HistoryPath));
            return new RadarHistoryData(data?.ImportedPosts ?? [], data?.PublishedClips ?? []);
        }
        catch
        {
            return new RadarHistoryData([], []);
        }
    }

    private static List<string> ReadJsonPosts(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var posts = new List<string>();
        CollectJsonPosts(document.RootElement, posts);
        return posts;
    }

    private static void CollectJsonPosts(JsonElement element, List<string> posts)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray()) CollectJsonPosts(child, posts);
            return;
        }
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString();
            if (!string.IsNullOrWhiteSpace(value)) posts.Add(value);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        var names = new[] { "text", "full_text", "content", "caption", "post", "tweet", "title" };
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(value.GetString()))
            {
                posts.Add(value.GetString()!);
                return;
            }
        }
        foreach (var property in element.EnumerateObject()) CollectJsonPosts(property.Value, posts);
    }

    private static List<string> ReadCsvPosts(string path)
    {
        var rows = ParseCsvRows(File.ReadAllText(path)).ToList();
        if (rows.Count == 0) return [];
        var header = rows[0];
        var textColumn = header.FindIndex(value =>
            new[] { "text", "full_text", "full text", "content", "caption", "post", "tweet", "title" }
                .Contains(value.Trim(), StringComparer.OrdinalIgnoreCase));
        var hasHeader = textColumn >= 0;
        if (!hasHeader) textColumn = 0;

        return rows.Skip(hasHeader ? 1 : 0)
            .Where(columns => textColumn < columns.Count && !string.IsNullOrWhiteSpace(columns[textColumn]))
            .Select(columns => columns[textColumn].Trim())
            .ToList();
    }

    private static IEnumerable<List<string>> ParseCsvRows(string content)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        for (var index = 0; index < content.Length; index++)
        {
            var character = content[index];
            if (character == '"')
            {
                if (quoted && index + 1 < content.Length && content[index + 1] == '"')
                {
                    current.Append('"');
                    index++;
                }
                else quoted = !quoted;
            }
            else if (character == ',' && !quoted)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else if ((character is '\r' or '\n') && !quoted)
            {
                fields.Add(current.ToString());
                current.Clear();
                if (fields.Any(value => value.Length > 0)) yield return fields;
                fields = [];
                if (character == '\r' && index + 1 < content.Length && content[index + 1] == '\n') index++;
            }
            else current.Append(character);
        }
        fields.Add(current.ToString());
        if (fields.Any(value => value.Length > 0)) yield return fields;
    }

    private static HashSet<string> Words(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var plain = new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) !=
                                                      System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant();
        return Regex.Split(plain, @"[^\p{L}\p{N}]+")
            .Where(word => word.Length >= 4 && !StopWords.Contains(word))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string? VideoId(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();
        var marker = "v=";
        var index = uri.Query.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return null;
        var value = uri.Query[(index + marker.Length)..].Split('&')[0];
        return Uri.UnescapeDataString(value);
    }
}
