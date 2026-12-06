using System.Diagnostics;
using System.Drawing;

namespace AreaDown.App;

/// <summary>Reusable trend-led video research and clip selection workspace.</summary>
internal sealed class ClipRadarForm : Form
{
    private static readonly Color Canvas = Color.FromArgb(246, 247, 249);
    private static readonly Color Ink = Color.FromArgb(30, 36, 42);
    private static readonly Color Muted = Color.FromArgb(104, 114, 124);
    private static readonly Color Green = Color.FromArgb(31, 139, 84);

    private readonly Action<string, string, string, string> _prepareDownload;
    private readonly ClipHistoryStore _history = new();
    private readonly ComboBox _location = new();
    private readonly ListBox _trendList = new();
    private readonly TextBox _profileName = new();
    private readonly TextBox _query = new();
    private readonly CheckBox _excludeReactions = new();
    private readonly CheckBox _hideDuplicates = new();
    private readonly ListView _results = new();
    private readonly Label _selectionInfo = new();
    private readonly Label _status = new();
    private readonly TextBox _start = new();
    private readonly TextBox _end = new();
    private readonly Button _refreshTrends = new();
    private readonly Button _searchButton = new();
    private readonly Button _openVideoButton = new();
    private readonly Button _markPublishedButton = new();
    private readonly Button _prepareButton = new();
    private readonly Button _copyBriefButton = new();
    private readonly Button _importHistoryButton = new();
    private readonly System.Windows.Forms.Timer _trendTimer = new() { Interval = 30 * 60 * 1000 };
    private readonly List<ClipCandidate> _candidates = [];
    private IReadOnlyList<string> _trends = [];
    private ClipCandidate? _selected;
    private CancellationTokenSource? _searchCancellation;
    private bool _loadingTrends;
    private bool _searching;

    public ClipRadarForm(Action<string, string, string, string> prepareDownload)
    {
        _prepareDownload = prepareDownload;
        Text = "Voryda Down · Radar de clips";
        MinimumSize = new Size(850, 620);
        Size = new Size(1120, 770);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Canvas;
        Font = new Font("Segoe UI", 9f);
        Icon = LoadIcon();
        BuildInterface();
        FormClosing += (_, _) => SaveRadarPreferences();
        Shown += async (_, _) => await LoadTrendsAsync();
        _trendTimer.Tick += async (_, _) => await LoadTrendsAsync();
        Shown += (_, _) => _trendTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _searchCancellation?.Cancel();
            _searchCancellation?.Dispose();
            _trendTimer.Stop();
            _trendTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24, 18, 24, 18),
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Canvas
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill };
        var mark = new Label
        {
            Text = "V",
            Font = new Font("Segoe UI", 18, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Green,
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(42, 42),
            Location = new Point(0, 4)
        };
        var title = new Label { Text = "Radar de clips", Font = new Font("Segoe UI", 18, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Location = new Point(54, 0) };
        var subtitle = new Label { Text = "Busca vídeos para cualquier canal, perfil o tema y prepara recortes apaisados.", ForeColor = Muted, AutoSize = true, Location = new Point(56, 35) };
        var close = LinkButton("Cerrar", (_, _) => Close());
        close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        close.Location = new Point(ClientSize.Width - close.Width, 8);
        header.Resize += (_, _) => close.Left = header.ClientSize.Width - close.Width - 2;
        header.Controls.AddRange([mark, title, subtitle, close]);
        root.Controls.Add(header, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 8, 0, 0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(body, 0, 1);

        var trendsCard = Card();
        trendsCard.Dock = DockStyle.Fill;
        trendsCard.Padding = new Padding(14);
        trendsCard.Margin = new Padding(0, 0, 10, 0);
        var trendsLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        trendsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        trendsLayout.Controls.Add(Heading("TENDENCIAS DE X"), 0, 0);

        _location.DropDownStyle = ComboBoxStyle.DropDownList;
        _location.Items.AddRange(ClipResearchService.LocationNames.Cast<object>().ToArray());
        _location.SelectedItem = "España";
        _location.Dock = DockStyle.Fill;
        _location.SelectedIndexChanged += async (_, _) => await LoadTrendsAsync();
        trendsLayout.Controls.Add(_location, 0, 1);

        _refreshTrends.Text = "Actualizar tendencias";
        _refreshTrends.Dock = DockStyle.Fill;
        _refreshTrends.Click += async (_, _) => await LoadTrendsAsync();
        trendsLayout.Controls.Add(_refreshTrends, 0, 2);

        _trendList.Dock = DockStyle.Fill;
        _trendList.BorderStyle = BorderStyle.None;
        _trendList.IntegralHeight = false;
        _trendList.Font = new Font("Segoe UI", 9f);
        _trendList.SelectedIndexChanged += (_, _) => SelectTrend();
        trendsLayout.Controls.Add(_trendList, 0, 3);

        var trendsSource = new Label { Text = "Fuente · Trends24.in · actualiza cada 30 min", ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        trendsLayout.Controls.Add(trendsSource, 0, 4);
        _importHistoryButton.Text = "Importar historial";
        _importHistoryButton.Dock = DockStyle.Fill;
        _importHistoryButton.Click += (_, _) => ImportHistory();
        trendsLayout.Controls.Add(_importHistoryButton, 0, 5);
        trendsCard.Controls.Add(trendsLayout);
        body.Controls.Add(trendsCard, 0, 0);

        var searchCard = Card();
        searchCard.Dock = DockStyle.Fill;
        searchCard.Padding = new Padding(14);
        searchCard.Margin = new Padding(10, 0, 0, 0);
        var searchLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        searchLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));

        var profileRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        profileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        profileRow.Controls.Add(new Label { Text = "Canal/perfil (opcional)", AutoSize = true, ForeColor = Muted, Anchor = AnchorStyles.Left }, 0, 0);
        _profileName.Dock = DockStyle.Fill;
        _profileName.BorderStyle = BorderStyle.FixedSingle;
        _profileName.PlaceholderText = "@usuario o nombre del proyecto";
        _profileName.Text = AppSettings.Load().RadarProfileName;
        profileRow.Controls.Add(_profileName, 1, 0);
        searchLayout.Controls.Add(profileRow, 0, 0);

        var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 0, 0, 6) };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        _query.Dock = DockStyle.Fill;
        _query.Font = new Font("Segoe UI", 10f);
        _query.BorderStyle = BorderStyle.FixedSingle;
        _query.PlaceholderText = "Escribe un tema, una persona o una búsqueda…";
        _query.Text = AppSettings.Load().RadarQuery;
        _query.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SearchAsync();
            }
        };
        _searchButton.Text = "Buscar vídeo";
        StyleButton(_searchButton, Green, Color.White);
        _searchButton.AutoSize = false;
        _searchButton.TextAlign = ContentAlignment.MiddleCenter;
        _searchButton.UseVisualStyleBackColor = false;
        _searchButton.Dock = DockStyle.Fill;
        _searchButton.Margin = new Padding(8, 0, 0, 0);
        _searchButton.Click += async (_, _) => await SearchAsync();
        var xSearch = LinkButton("Buscar en X", (_, _) => OpenXSearch());
        xSearch.AutoSize = false;
        xSearch.TextAlign = ContentAlignment.MiddleCenter;
        xSearch.UseVisualStyleBackColor = false;
        xSearch.Dock = DockStyle.Fill;
        xSearch.Margin = new Padding(8, 0, 0, 0);
        searchRow.Controls.Add(_query, 0, 0);
        searchRow.Controls.Add(_searchButton, 1, 0);
        searchRow.Controls.Add(xSearch, 2, 0);
        searchLayout.Controls.Add(searchRow, 0, 1);

        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        _excludeReactions.Text = "Excluir reacciones y comentarios";
        _excludeReactions.Checked = true;
        _excludeReactions.AutoSize = true;
        _excludeReactions.Margin = new Padding(0, 0, 20, 0);
        _hideDuplicates.Text = "Ocultar posibles repetidos";
        _hideDuplicates.Checked = true;
        _hideDuplicates.AutoSize = true;
        _hideDuplicates.CheckedChanged += (_, _) => RefreshResultList();
        filters.Controls.AddRange([_excludeReactions, _hideDuplicates]);
        searchLayout.Controls.Add(filters, 0, 2);

        _results.Dock = DockStyle.Fill;
        _results.View = View.Details;
        _results.FullRowSelect = true;
        _results.MultiSelect = false;
        _results.HideSelection = false;
        _results.GridLines = true;
        _results.Columns.Add("Vídeo", 420);
        _results.Columns.Add("Canal", 185);
        _results.Columns.Add("Duración", 72);
        _results.Columns.Add("Estado", 135);
        _results.SelectedIndexChanged += (_, _) => SelectResult();
        _results.DoubleClick += (_, _) => OpenSelectedVideo();
        _results.Resize += (_, _) => ResizeResultColumns();
        searchLayout.Controls.Add(_results, 0, 3);

        var detailPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 2) };
        _selectionInfo.Text = "Selecciona un resultado para revisar su canal y la comprobación de repetidos.";
        _selectionInfo.ForeColor = Muted;
        _selectionInfo.Dock = DockStyle.Fill;
        _selectionInfo.AutoEllipsis = true;
        _selectionInfo.TextAlign = ContentAlignment.MiddleLeft;
        detailPanel.Controls.Add(_selectionInfo);
        searchLayout.Controls.Add(detailPanel, 0, 4);

        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = new Padding(0, 4, 0, 4) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 24));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 98));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.Controls.Add(FieldLabel("De"), 0, 0);
        _start.PlaceholderText = "00:00";
        _end.PlaceholderText = "00:00";
        _start.Dock = _end.Dock = DockStyle.Fill;
        actions.Controls.Add(_start, 1, 0);
        actions.Controls.Add(new Label { Text = "a", ForeColor = Muted, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 7, 0, 0) }, 2, 0);
        actions.Controls.Add(_end, 3, 0);
        _openVideoButton.Text = "Abrir fuente";
        _openVideoButton.Dock = DockStyle.Fill;
        _openVideoButton.Margin = new Padding(7, 0, 0, 0);
        _openVideoButton.Click += (_, _) => OpenSelectedVideo();
        actions.Controls.Add(_openVideoButton, 4, 0);
        _markPublishedButton.Text = "Marcar publicado";
        _markPublishedButton.Dock = DockStyle.Fill;
        _markPublishedButton.Margin = new Padding(7, 0, 0, 0);
        _markPublishedButton.Click += (_, _) => MarkSelectedPublished();
        actions.Controls.Add(_markPublishedButton, 5, 0);
        searchLayout.Controls.Add(actions, 0, 5);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
        _status.Text = $"Historial: {_history.ImportedPostCount} importadas · {_history.PublishedCount} marcadas";
        _status.ForeColor = Muted;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _copyBriefButton.Text = "Copiar brief IA";
        _copyBriefButton.Dock = DockStyle.Fill;
        _copyBriefButton.Margin = new Padding(7, 0, 0, 0);
        _copyBriefButton.Click += (_, _) => CopyAssistantBrief();
        _prepareButton.Text = "Recortar en Voryda";
        StyleButton(_prepareButton, Green, Color.White);
        _prepareButton.Dock = DockStyle.Fill;
        _prepareButton.Margin = new Padding(7, 0, 0, 0);
        _prepareButton.Click += (_, _) => PrepareSelected();
        bottom.Controls.Add(_status, 0, 0);
        bottom.Controls.Add(_copyBriefButton, 1, 0);
        bottom.Controls.Add(_prepareButton, 2, 0);
        searchLayout.Controls.Add(bottom, 0, 6);

        searchCard.Controls.Add(searchLayout);
        body.Controls.Add(searchCard, 1, 0);

        _openVideoButton.Enabled = false;
        _markPublishedButton.Enabled = false;
        _prepareButton.Enabled = false;
        _copyBriefButton.Enabled = false;
    }

    private async Task LoadTrendsAsync()
    {
        if (_loadingTrends || IsDisposed) return;
        _loadingTrends = true;
        _refreshTrends.Enabled = false;
        _location.Enabled = false;
        _status.Text = "Leyendo las tendencias de X…";
        try
        {
            var location = _location.SelectedItem?.ToString() ?? "España";
            _trends = await ClipResearchService.GetTrendsAsync(location, CancellationToken.None);
            if (IsDisposed || Disposing) return;
            _trendList.BeginUpdate();
            _trendList.Items.Clear();
            foreach (var trend in _trends) _trendList.Items.Add(trend);
            _trendList.EndUpdate();
            _status.Text = $"{_trends.Count} tendencias de {location} · actualizado {DateTime.Now:HH:mm}";
            _copyBriefButton.Enabled = _trends.Count > 0;
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing) return;
            _status.Text = "No se pudieron cargar las tendencias.";
            MessageBox.Show(this, ex.Message, "Voryda Down · Trends24", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                _loadingTrends = false;
                _refreshTrends.Enabled = true;
                _location.Enabled = true;
            }
        }
    }

    private void SelectTrend()
    {
        if (_trendList.SelectedItem is not string trend) return;
        _query.Text = trend;
        _copyBriefButton.Enabled = true;
    }

    private async Task SearchAsync()
    {
        var query = _query.Text.Trim();
        if (query.Length < 2)
        {
            MessageBox.Show(this, "Escribe un término para buscar.", "Radar de clips", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _query.Focus();
            return;
        }

        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = new CancellationTokenSource();
        _searching = true;
        _searchButton.Enabled = false;
        _results.Items.Clear();
        _candidates.Clear();
        _selected = null;
        UpdateSelection();
        _status.Text = "Buscando vídeos originales en YouTube…";
        try
        {
            var results = await ClipResearchService.SearchYouTubeAsync(query, _excludeReactions.Checked, _searchCancellation.Token);
            if (IsDisposed || Disposing) return;
            _candidates.AddRange(results);
            RefreshResultList();
            var visible = _results.Items.Count;
            var duplicates = results.Count(result => _history.FindPossibleDuplicate(result) is not null);
            _status.Text = $"{visible} resultados · {duplicates} posibles repetidos ocultos · YouTube";
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && !Disposing) _status.Text = "Búsqueda cancelada.";
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing) return;
            _status.Text = "No se pudo completar la búsqueda.";
            MessageBox.Show(this, ex.Message, "Voryda Down · YouTube", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                _searching = false;
                _searchButton.Enabled = true;
            }
        }
    }

    private void RefreshResultList()
    {
        _results.BeginUpdate();
        _results.Items.Clear();
        foreach (var candidate in _candidates)
        {
            var duplicate = _history.FindPossibleDuplicate(candidate);
            if (_hideDuplicates.Checked && duplicate is not null) continue;

            var item = new ListViewItem(candidate.Title) { Tag = candidate };
            item.SubItems.Add(candidate.Channel);
            item.SubItems.Add(candidate.DurationLabel);
            item.SubItems.Add(duplicate is null ? "Nuevo" : "Posible repetido");
            item.ForeColor = duplicate is null ? Ink : Color.FromArgb(168, 100, 35);
            _results.Items.Add(item);
        }
        _results.EndUpdate();
    }

    private void SelectResult()
    {
        _selected = _results.SelectedItems.Count == 0 ? null : _results.SelectedItems[0].Tag as ClipCandidate;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        _openVideoButton.Enabled = _selected is not null;
        _markPublishedButton.Enabled = _selected is not null;
        _prepareButton.Enabled = _selected is not null && !_searching;
        _copyBriefButton.Enabled = _selected is not null || _trends.Count > 0;
        if (_selected is null)
        {
            _selectionInfo.Text = "Selecciona un resultado para revisar su canal y la comprobación de repetidos.";
            _selectionInfo.ForeColor = Muted;
            return;
        }

        var duplicate = _history.FindPossibleDuplicate(_selected);
        _selectionInfo.Text = duplicate is null
            ? $"{_selected.Title}  ·  {_selected.Channel}  ·  Sin coincidencias claras en el historial cargado."
            : $"{_selected.Title}  ·  {duplicate}";
        _selectionInfo.ForeColor = duplicate is null ? Muted : Color.FromArgb(168, 100, 35);
    }

    private void OpenSelectedVideo()
    {
        if (_selected is not null) OpenLink(_selected.Url);
    }

    private void OpenXSearch()
    {
        var query = _query.Text.Trim();
        if (query.Length == 0 && _trendList.SelectedItem is string trend) query = trend;
        if (query.Length == 0) return;
        OpenLink("https://x.com/search?q=" + Uri.EscapeDataString(query));
    }

    private void CopyAssistantBrief()
    {
        var location = _location.SelectedItem?.ToString() ?? "España";
        try
        {
            var brief = ClipResearchService.BuildAssistantBrief(
                location,
                _trends,
                _query.Text.Trim(),
                _profileName.Text.Trim(),
                _excludeReactions.Checked,
                _selected,
                _history.RecentPostTexts);
            Clipboard.SetText(brief);
            _status.Text = "Brief copiado. Pégalo en el chat para pedirme una búsqueda con estas condiciones.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudo copiar el brief: " + ex.Message, "Radar de clips", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ImportHistory()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Importar historial de publicaciones",
            Filter = "Historial de publicaciones (*.json;*.csv;*.txt)|*.json;*.csv;*.txt|Todos los archivos (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var added = _history.ImportFromFile(dialog.FileName);
            RefreshResultList();
            UpdateSelection();
            _status.Text = added == 0
                ? "Ese historial no contenía publicaciones nuevas."
                : $"Importadas {added} publicaciones para la comprobación de repetidos.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "No se pudo importar el historial: " + ex.Message, "Radar de clips", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveRadarPreferences()
    {
        var settings = AppSettings.Load();
        AppSettings.Save(settings with
        {
            RadarProfileName = _profileName.Text.Trim(),
            RadarQuery = _query.Text.Trim()
        });
    }

    private void MarkSelectedPublished()
    {
        if (_selected is null) return;
        try
        {
            _history.MarkPublished(_selected);
            RefreshResultList();
            UpdateSelection();
            _status.Text = "Guardado en tu historial local de clips publicados.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Radar de clips", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void PrepareSelected()
    {
        if (_selected is null) return;
        var start = _start.Text.Trim();
        var end = _end.Text.Trim();
        if ((start.Length == 0) != (end.Length == 0))
        {
            MessageBox.Show(this, "Indica el inicio y el final del recorte, o deja ambos vacíos para usar el vídeo completo.", "Recortar clip", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (start.Length > 0)
        {
            if (!TryParseTimestamp(start, out var from) || !TryParseTimestamp(end, out var to) || to <= from)
            {
                MessageBox.Show(this, "Usa segundos, MM:SS o HH:MM:SS y asegúrate de que el final sea posterior al inicio.", "Recortar clip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (_selected.DurationSeconds is > 0 && to > _selected.DurationSeconds.Value + 0.51)
            {
                MessageBox.Show(this, $"El tramo supera la duración del vídeo ({_selected.DurationLabel}).", "Recortar clip", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        _prepareDownload(_selected.Url, _selected.Title, start, end);
        DialogResult = DialogResult.OK;
        Close();
    }

    private static bool TryParseTimestamp(string value, out double seconds)
    {
        seconds = 0;
        var parts = value.Split(':');
        if (parts.Length is < 1 or > 3 || parts.Any(part => !int.TryParse(part, out _))) return false;
        var numbers = parts.Select(int.Parse).ToArray();
        if (numbers.Any(number => number < 0)) return false;
        if (parts.Length == 1) seconds = numbers[0];
        else if (parts.Length == 2)
        {
            if (numbers[1] >= 60) return false;
            seconds = numbers[0] * 60d + numbers[1];
        }
        else
        {
            if (numbers[1] >= 60 || numbers[2] >= 60) return false;
            seconds = numbers[0] * 3600d + numbers[1] * 60d + numbers[2];
        }
        return true;
    }

    private void ResizeResultColumns()
    {
        if (_results.Columns.Count != 4) return;
        var width = Math.Max(440, _results.ClientSize.Width);
        var status = Math.Min(135, Math.Max(100, (int)(width * .22)));
        var channel = Math.Min(175, Math.Max(115, (int)(width * .28)));
        const int duration = 68;
        _results.Columns[0].Width = Math.Max(160, width - status - channel - duration - 8);
        _results.Columns[1].Width = channel;
        _results.Columns[2].Width = duration;
        _results.Columns[3].Width = status;
    }

    private static void OpenLink(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("No se pudo abrir el enlace: " + ex.Message, "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private static Icon? LoadIcon()
    {
        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AreaDown.ico");
            if (File.Exists(path)) return new Icon(path);
            path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "assets", "AreaDown.ico");
            return File.Exists(path) ? new Icon(path) : null;
        }
        catch { return null; }
    }

    private static Panel Card() => new() { BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
    private static Label Heading(string text) => new() { Text = text, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Green, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private static Label FieldLabel(string text) => new() { Text = text, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Anchor = AnchorStyles.Left };
    private static Button LinkButton(string text, EventHandler click) { var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Green, Cursor = Cursors.Hand, AutoSize = true }; button.FlatAppearance.BorderColor = Color.FromArgb(220, 226, 230); button.Click += click; return button; }
    private static void StyleButton(Button button, Color background, Color foreground) { button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0; button.BackColor = background; button.ForeColor = foreground; button.Font = new Font("Segoe UI", 9, FontStyle.Bold); button.Cursor = Cursors.Hand; }
}
