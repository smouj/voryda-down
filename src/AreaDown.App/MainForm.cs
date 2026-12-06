using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Text.Json;
using AreaDown.Core;
using AreaDown.Downloader;
using Microsoft.Web.WebView2.WinForms;

namespace AreaDown.App;

/// <summary>Voryda Down's video-first download workspace.</summary>
public sealed class MainForm : Form
{
    private static readonly Color Canvas = Color.FromArgb(246, 247, 249);
    private static readonly Color Ink = Color.FromArgb(30, 36, 42);
    private static readonly Color Muted = Color.FromArgb(104, 114, 124);
    private static readonly Color Green = Color.FromArgb(31, 139, 84);
    private static readonly HttpClient ThumbnailClient = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly TextBox _url = new();
    private readonly ComboBox _quality = new();
    private readonly TextBox _start = new();
    private readonly TextBox _end = new();
    private readonly TextBox _folder = new();
    private readonly TextBox _fileName = new();
    private readonly CheckBox _embedMetadata = new();
    private readonly CheckBox _embedThumbnail = new();
    private readonly CheckBox _subtitles = new();
    private readonly CheckBox _landscape16x9 = new();
    private readonly PictureBox _thumbnail = new();
    private readonly WebView2 _videoPlayer = new();
    private readonly Button _openSourceButton = new();
    private readonly ClipTimelineControl _timeline = new();
    private readonly ToolTip _timelineToolTip = new();
    private readonly Label _clipTimes = new();
    private readonly Label _videoTitle = new();
    private readonly Label _videoInfo = new();
    private readonly Label _status = new();
    private readonly Label _toolStatus = new();
    private readonly ProgressBar _progress = new();
    private readonly Button _previewButton = new();
    private readonly Button _downloadButton = new();
    private readonly Button _cancelButton = new();
    private readonly Button _browseButton = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _trayMenu;
    private AppSettings _settings;
    private CancellationTokenSource? _downloadStartupCancellation;
    private YtDlpProcess? _downloader;
    private bool _isDownloading;
    private bool _isLoadingPreview;
    private bool _updatingTimelineFields;
    private bool _playerNavigationHandlerAttached;
    private bool _playerMessageHandlerAttached;
    private bool _playerRequestHandlerAttached;
    private bool _downloadCancellationRequested;
    private int _toolStatusRefreshVersion;
    private string? _lastDownloadError;
    private VideoPreview? _preview;
    private string? _previewUrl;

    public MainForm()
    {
        _settings = AppSettings.Load();
        Text = "Voryda Down";
        MinimumSize = new Size(780, 620);
        Size = new Size(1180, 860);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Canvas;
        Font = new Font("Segoe UI", 9f);
        Icon = LoadIcon();
        BuildInterface();
        _trayMenu = new ContextMenuStrip();
        _trayMenu.Items.Add("Mostrar Voryda Down", null, (_, _) => ShowFromTray());
        _trayMenu.Items.Add("Salir", null, (_, _) => CloseApp());
        _notifyIcon = new NotifyIcon { Icon = LoadIcon() ?? SystemIcons.Application, Text = "Voryda Down", Visible = false, ContextMenuStrip = _trayMenu };
        _notifyIcon.DoubleClick += (_, _) => ShowFromTray();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
        FormClosing += MainForm_FormClosing;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _downloader?.Dispose(); _notifyIcon?.Dispose(); _trayMenu?.Dispose(); _thumbnail.Image?.Dispose(); _timelineToolTip?.Dispose(); }
        base.Dispose(disposing);
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 14, 28, 14), ColumnCount = 1, RowCount = 4, BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill };
        var logo = new Label { Text = "V", Font = new Font("Segoe UI", 19, FontStyle.Bold), ForeColor = Color.White, BackColor = Green, TextAlign = ContentAlignment.MiddleCenter, Size = new Size(44, 44), Location = new Point(0, 5) };
        var title = new Label { Text = "Voryda Down", Font = new Font("Segoe UI", 19, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Location = new Point(56, 0) };
        var subtitle = new Label { Text = "Descarga medios con toda la información antes de empezar.", ForeColor = Muted, AutoSize = true, Location = new Point(58, 36) };
        var radar = LinkButton("Radar de clips", (_, _) => OpenClipRadar()); radar.Anchor = AnchorStyles.Top | AnchorStyles.Right; radar.Location = new Point(Width - 380, 12);
        var settings = LinkButton("Ajustes", (_, _) => OpenSettings()); settings.Anchor = AnchorStyles.Top | AnchorStyles.Right; settings.Location = new Point(Width - 250, 12);
        var help = LinkButton("Ayuda", (_, _) => OpenLink("https://github.com/smouj/voryda-down")); help.Anchor = AnchorStyles.Top | AnchorStyles.Right; help.Location = new Point(Width - 145, 12);
        header.Controls.AddRange([logo, title, subtitle, radar, settings, help]);
        header.Resize += (_, _) => { help.Left = header.ClientSize.Width - help.Width - 4; settings.Left = help.Left - settings.Width - 8; radar.Left = settings.Left - radar.Width - 8; };
        root.Controls.Add(header, 0, 0);

        var urlPanel = Card(); urlPanel.Dock = DockStyle.Fill; urlPanel.Padding = new Padding(12, 8, 12, 8);
        var urlLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        urlLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); urlLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        _url.Dock = DockStyle.Fill; _url.Font = new Font("Segoe UI", 10); _url.BorderStyle = BorderStyle.FixedSingle; _url.PlaceholderText = "Pega aquí el enlace del video…"; _url.Text = _settings.LastUrl ?? "";
        _url.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _ = LoadPreviewAsync(); } };
        _url.TextChanged += Url_TextChanged;
        _previewButton.Text = "Ver video"; StyleButton(_previewButton, Green, Color.White); _previewButton.Dock = DockStyle.Fill; _previewButton.Margin = new Padding(10, 0, 0, 0); _previewButton.Click += async (_, _) => await LoadPreviewAsync();
        urlLayout.Controls.Add(_url, 0, 0); urlLayout.Controls.Add(_previewButton, 1, 0); urlPanel.Controls.Add(urlLayout); root.Controls.Add(urlPanel, 0, 1);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 10, 0, 0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        var previewCard = Card(); previewCard.Dock = DockStyle.Fill; previewCard.Margin = new Padding(0, 0, 10, 0); previewCard.Padding = new Padding(16);
        var previewLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 65)); previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 11)); previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 24));
        var previewHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        previewHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
        previewHeader.Controls.Add(Heading("VISTA PREVIA"), 0, 0);
        _openSourceButton.Text = "Abrir fuente original"; _openSourceButton.Size = new Size(140, 28); _openSourceButton.Dock = DockStyle.Fill; _openSourceButton.Margin = new Padding(6, 0, 0, 2); _openSourceButton.Visible = false; _openSourceButton.BackColor = Color.White; _openSourceButton.ForeColor = Green; _openSourceButton.FlatStyle = FlatStyle.Flat; _openSourceButton.FlatAppearance.BorderColor = Color.FromArgb(220, 226, 230); _openSourceButton.Click += (_, _) => OpenLink(_preview?.WebpageUrl ?? _previewUrl ?? _url.Text.Trim());
        previewHeader.Controls.Add(_openSourceButton, 1, 0);
        previewLayout.Controls.Add(previewHeader, 0, 0);
        var imageHost = new Panel { Dock = DockStyle.Fill, MinimumSize = new Size(356, 200), BackColor = Color.FromArgb(20, 24, 28), Margin = new Padding(0, 8, 0, 10) };
        var videoViewport = new Panel { BackColor = Color.FromArgb(20, 24, 28) };
        _thumbnail.Dock = DockStyle.Fill; _thumbnail.SizeMode = PictureBoxSizeMode.Zoom;
        var imagePlaceholder = new Label { Text = "Pega un enlace y pulsa «Ver video»", ForeColor = Color.White, BackColor = Color.FromArgb(20, 24, 28), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11) };
        _videoPlayer.Dock = DockStyle.Fill; _videoPlayer.Visible = false;
        videoViewport.Controls.Add(_thumbnail); videoViewport.Controls.Add(_videoPlayer); videoViewport.Controls.Add(imagePlaceholder);
        imageHost.Controls.Add(videoViewport);
        imageHost.Resize += (_, _) => LayoutVideoViewport(imageHost, videoViewport);
        LayoutVideoViewport(imageHost, videoViewport);
        imagePlaceholder.BringToFront();
        _thumbnail.Tag = imagePlaceholder;
        previewLayout.Controls.Add(imageHost, 0, 1);
        var details = new Panel { Dock = DockStyle.Fill };
        _videoTitle.Text = "Aún no hay ningún video"; _videoTitle.Font = new Font("Segoe UI", 12, FontStyle.Bold); _videoTitle.ForeColor = Ink; _videoTitle.Dock = DockStyle.Top; _videoTitle.Height = 28; _videoTitle.AutoEllipsis = true;
        _videoInfo.Text = "La vista previa mostrará título, canal, duración, fecha y formatos disponibles."; _videoInfo.Font = new Font("Segoe UI", 8.5f); _videoInfo.ForeColor = Muted; _videoInfo.Dock = DockStyle.Fill; _videoInfo.AutoEllipsis = true;
        details.Controls.Add(_videoInfo); details.Controls.Add(_videoTitle);
        previewLayout.Controls.Add(details, 0, 2);
        var timelinePanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 2, 0, 0) };
        timelinePanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56)); timelinePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _timeline.Dock = DockStyle.Fill; _timeline.Enabled = false; _timeline.RangeChanged += Timeline_RangeChanged;
        _timelineToolTip.SetToolTip(_timeline, "Arrastra los marcadores I (inicio) y F (fin). Si cruzas uno, se intercambian. Con el teclado: ←/→ mueve un segundo, Mayús + flecha cinco segundos y ↑/↓ cambia de marcador.");
        _clipTimes.Text = "Arrastra los marcadores o escribe Inicio y Fin"; _clipTimes.ForeColor = Muted; _clipTimes.Dock = DockStyle.Fill; _clipTimes.TextAlign = ContentAlignment.MiddleLeft; _clipTimes.AutoEllipsis = true;
        var clipControls = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = new Padding(0, 0, 0, 2), MinimumSize = new Size(0, 42) };
        clipControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        clipControls.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        clipControls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        clipControls.RowStyles.Add(new RowStyle(SizeType.Absolute, 17));
        clipControls.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _start.PlaceholderText = "00:00"; _end.PlaceholderText = "00:00"; _start.Dock = _end.Dock = DockStyle.Fill;
        _start.MaxLength = _end.MaxLength = 8;
        _start.Font = _end.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        _start.BorderStyle = _end.BorderStyle = BorderStyle.FixedSingle;
        _timelineToolTip.SetToolTip(_start, "Inicio del recorte. Admite segundos, MM:SS o HH:MM:SS.");
        _timelineToolTip.SetToolTip(_end, "Fin del recorte. Admite segundos, MM:SS o HH:MM:SS.");
        var startLabel = new Label { Text = "INICIO (I)", Font = new Font("Segoe UI", 8, FontStyle.Bold), ForeColor = Green, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
        var endLabel = new Label { Text = "FIN (F)", Font = new Font("Segoe UI", 8, FontStyle.Bold), ForeColor = Green, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };
        _start.Margin = new Padding(0, 0, 8, 0); _end.Margin = new Padding(0, 0, 8, 0);
        clipControls.Controls.Add(startLabel, 0, 0);
        clipControls.Controls.Add(_start, 0, 1);
        clipControls.Controls.Add(endLabel, 1, 0);
        clipControls.Controls.Add(_end, 1, 1);
        clipControls.Controls.Add(_clipTimes, 2, 0);
        clipControls.SetRowSpan(_clipTimes, 2);
        _clipTimes.TextAlign = ContentAlignment.MiddleLeft;
        timelinePanel.Controls.Add(_timeline, 0, 0); timelinePanel.Controls.Add(clipControls, 0, 1);
        previewLayout.Controls.Add(timelinePanel, 0, 3); previewCard.Controls.Add(previewLayout); body.Controls.Add(previewCard, 0, 0);

        var optionsCard = Card(); optionsCard.Dock = DockStyle.Fill; optionsCard.Margin = new Padding(10, 0, 0, 0); optionsCard.Padding = new Padding(18, 16, 18, 14); optionsCard.AutoScroll = true;
        var options = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 14, GrowStyle = TableLayoutPanelGrowStyle.FixedSize, Padding = new Padding(0, 0, 4, 4) };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var optionRowHeights = new[] { 26, 23, 34, 27, 36, 27, 34, 27, 27, 27, 27, 34, 30, 38 };
        foreach (var height in optionRowHeights) options.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        options.Controls.Add(Heading("OPCIONES DE DESCARGA"), 0, 0);
        options.Controls.Add(FieldLabel("Calidad"), 0, 1);
        _quality.DropDownStyle = ComboBoxStyle.DropDownList; _quality.Items.AddRange(["Mejor disponible (hasta 1080p)", "1080p", "720p", "480p", "Solo audio (M4A)"]); _quality.SelectedIndex = QualityToIndex(_settings.LastQuality); _quality.Dock = DockStyle.Fill;
        options.Controls.Add(_quality, 0, 2);
        var folderLabel = FieldLabel("Guardar en"); folderLabel.Margin = new Padding(0, 4, 0, 0); options.Controls.Add(folderLabel, 0, 3);
        var folderPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 }; folderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); folderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        _folder.Text = _settings.SaveFolder; _folder.Dock = DockStyle.Fill; _folder.ReadOnly = true;
        _browseButton.Text = "Elegir…"; _browseButton.Dock = DockStyle.Fill; _browseButton.Click += BrowseButton_Click; folderPanel.Controls.Add(_folder); folderPanel.Controls.Add(_browseButton, 1, 0); options.Controls.Add(folderPanel, 0, 4);
        var nameLabel = FieldLabel("Nombre de archivo"); nameLabel.Margin = new Padding(0, 4, 0, 0); options.Controls.Add(nameLabel, 0, 5);
        _fileName.Text = _settings.FileName; _fileName.Dock = DockStyle.Fill; _fileName.PlaceholderText = "%(title)s.%(ext)s"; options.Controls.Add(_fileName, 0, 6);
        var extrasLabel = FieldLabel("Incluir en el archivo"); extrasLabel.Margin = new Padding(0, 4, 0, 0); options.Controls.Add(extrasLabel, 0, 7);
        _embedMetadata.Text = "Metadatos del video"; _embedMetadata.Checked = _settings.EmbedMetadata; _embedMetadata.AutoSize = true; options.Controls.Add(_embedMetadata, 0, 8);
        _embedThumbnail.Text = "Miniatura como portada (audio)"; _embedThumbnail.Checked = _settings.EmbedThumbnail; _embedThumbnail.AutoSize = true; options.Controls.Add(_embedThumbnail, 0, 9);
        _subtitles.Text = "Subtítulos disponibles"; _subtitles.Checked = _settings.WriteSubtitles; _subtitles.AutoSize = true; options.Controls.Add(_subtitles, 0, 10);
        _landscape16x9.Text = "Exportar en 16:9 apaisado (recorte central)"; _landscape16x9.Checked = _settings.ExportLandscape16x9; _landscape16x9.AutoSize = true; options.Controls.Add(_landscape16x9, 0, 11);
        var legal = new Label { Text = "Descarga solo contenido que tengas permiso para guardar.", ForeColor = Muted, AutoSize = true, Margin = new Padding(0, 2, 0, 0), Dock = DockStyle.Fill }; options.Controls.Add(legal, 0, 12);
        var projectLinks = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
        foreach (var (caption, target) in new[] { ("Voryda Snap", "https://github.com/smouj/voryda-snap"), ("Voryda Rec", "https://github.com/smouj/voryda-rec"), ("Voryda Cut", "https://github.com/smouj/voryda-cut") })
        { var link = new LinkLabel { Text = caption, AutoSize = true, LinkColor = Green, Margin = new Padding(0, 0, 12, 0) }; link.LinkClicked += (_, _) => OpenLink(target); projectLinks.Controls.Add(link); }
        options.Controls.Add(projectLinks, 0, 13);
        void FitOptions() => options.Width = Math.Max(180, optionsCard.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
        optionsCard.Resize += (_, _) => FitOptions();
        FitOptions();
        optionsCard.Controls.Add(options); body.Controls.Add(optionsCard, 1, 0); root.Controls.Add(body, 0, 2);
        _start.TextChanged += StartTextChanged;
        _end.TextChanged += StartTextChanged;

        var footer = Card(); footer.Dock = DockStyle.Fill; footer.Padding = new Padding(14, 8, 14, 8); footer.Margin = new Padding(0, 12, 0, 0);
        var footerLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110)); footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110)); footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110)); footerLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); footerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _status.Text = "Listo para empezar"; _status.ForeColor = Ink; _status.Dock = DockStyle.Fill; _status.TextAlign = ContentAlignment.MiddleLeft;
        _downloadButton.Text = "Descargar"; StyleButton(_downloadButton, Green, Color.White); _downloadButton.Dock = DockStyle.Fill; _downloadButton.Click += async (_, _) => await DownloadButton_Click();
        _cancelButton.Text = "Cancelar"; StyleButton(_cancelButton, Color.FromArgb(245, 246, 247), Ink); _cancelButton.Dock = DockStyle.Fill; _cancelButton.Enabled = false; _cancelButton.Click += CancelButton_Click;
        var openFolder = LinkButton("Abrir carpeta", (_, _) => OpenFolder()); openFolder.Dock = DockStyle.Fill;
        _progress.Dock = DockStyle.Fill; _progress.Margin = new Padding(0, 4, 14, 3); _progress.Style = ProgressBarStyle.Continuous;
        _toolStatus.Text = "Comprobando herramientas…"; _toolStatus.ForeColor = Muted; _toolStatus.Dock = DockStyle.Fill; _toolStatus.TextAlign = ContentAlignment.MiddleLeft;
        footerLayout.Controls.Add(_status, 0, 0); footerLayout.Controls.Add(_downloadButton, 1, 0); footerLayout.Controls.Add(_cancelButton, 2, 0); footerLayout.Controls.Add(openFolder, 3, 0);
        footerLayout.Controls.Add(_progress, 0, 1); footerLayout.SetColumnSpan(_progress, 2); footerLayout.Controls.Add(_toolStatus, 2, 1); footerLayout.SetColumnSpan(_toolStatus, 2);
        footer.Controls.Add(footerLayout); root.Controls.Add(footer, 0, 3);
        Shown += (_, _) => { FitWindowToWorkArea(); _ = RefreshToolStatusAsync(); };
    }

    private void FitWindowToWorkArea()
    {
        var area = Screen.FromControl(this).WorkingArea;
        var scale = Math.Max(1d, DeviceDpi / 96d);
        var maxWidth = Math.Max(760, (int)Math.Floor(area.Width / scale));
        var maxHeight = Math.Max(620, (int)Math.Floor(area.Height / scale));
        MinimumSize = new Size(Math.Min(780, maxWidth), Math.Min(620, maxHeight));
        Size = new Size(Math.Min(1180, maxWidth), Math.Min(860, maxHeight));
        CenterToScreen();
    }

    private static void LayoutVideoViewport(Control host, Control viewport)
    {
        const double aspectRatio = 16d / 9d;
        var availableWidth = host.ClientSize.Width;
        var availableHeight = host.ClientSize.Height;
        if (availableWidth <= 0 || availableHeight <= 0) return;

        var width = availableWidth;
        var height = (int)Math.Round(width / aspectRatio);
        if (height > availableHeight)
        {
            height = availableHeight;
            width = (int)Math.Round(height * aspectRatio);
        }
        viewport.Bounds = new Rectangle((availableWidth - width) / 2, (availableHeight - height) / 2, width, height);
    }

    private async Task LoadPreviewAsync()
    {
        var url = _url.Text.Trim();
        if (!ValidateUrl(url)) return;
        if (_isLoadingPreview) return;
        SetPreviewLoading(true); SetStatus("Consultando información del video…");
        try
        {
            var json = await YtDlpProcess.GetVideoInfoAsync(url);
            _preview = VideoPreview.Parse(json);
            _previewUrl = url;
            _videoTitle.Text = _preview.Title;
            _videoInfo.Text = string.Join(" · ", new[] { _preview.Uploader, _preview.Duration, _preview.UploadDate, _preview.Resolution, _preview.FileSize, _preview.FormatSummary }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (_preview.DurationSeconds is > 0)
            {
                var previousStartText = _start.Text;
                var previousEndText = _end.Text;
                _timeline.SetDuration(TimeSpan.FromSeconds(_preview.DurationSeconds.Value));
                _timeline.Enabled = true;
                if (TimestampParser.TryParse(previousStartText, out var previousStart) &&
                    TimestampParser.TryParse(previousEndText, out var previousEnd))
                {
                    var startTime = previousStart ?? TimeSpan.Zero;
                    var endTime = previousEnd ?? _timeline.Duration;
                    if (startTime >= TimeSpan.Zero && startTime < endTime && endTime <= _timeline.Duration)
                        _timeline.SetRange(startTime, endTime);
                }
                UpdateTimelineFields();
            }
            if (!string.IsNullOrWhiteSpace(_preview.ThumbnailUrl))
            {
                try
                {
                    var bytes = await ThumbnailClient.GetByteArrayAsync(_preview.ThumbnailUrl);
                    using var stream = new MemoryStream(bytes);
                    using var image = Image.FromStream(stream);
                    var previous = _thumbnail.Image;
                    _thumbnail.Image = new Bitmap(image);
                    previous?.Dispose();
                    if (_thumbnail.Tag is Control placeholder) placeholder.Visible = false;
                }
                catch
                {
                    // A missing or slow thumbnail must not invalidate the video metadata.
                }
            }
            await ShowPreviewPlayerAsync(_preview.WebpageUrl ?? url);
            _settings = _settings with { LastUrl = url }; AppSettings.Save(_settings);
            SetStatus("Vista previa lista · revisa los detalles antes de descargar");
        }
        catch (Exception ex)
        {
            _preview = null;
            _previewUrl = url;
            _videoTitle.Text = "No se pudieron leer los detalles";
            _videoInfo.Text = ex.Message;
            if (TryGetYouTubeEmbedUrl(url, out _))
            {
                _videoTitle.Text = "Vista previa de YouTube";
                await ShowPreviewPlayerAsync(url);
                SetStatus("No se pudieron leer los detalles · puedes abrir el video o continuar con la descarga");
            }
            else SetStatus("No se pudo consultar este enlace");
        }
        finally { SetPreviewLoading(false); }
    }

    private async Task ShowPreviewPlayerAsync(string webpageUrl)
    {
        var youtube = TryGetYouTubeEmbedUrl(webpageUrl, out var embedUrl);
        var directVideoUrl = _preview?.DirectMediaUrl;
        var canPlayInline = youtube || !string.IsNullOrWhiteSpace(directVideoUrl);
        _openSourceButton.Text = youtube ? "Abrir en YouTube" : "Abrir fuente original";
        _openSourceButton.Visible = youtube || !canPlayInline;
        if (!canPlayInline)
        {
            _videoPlayer.Visible = false;
            _thumbnail.Visible = true;
            if (_thumbnail.Tag is Control fallback) fallback.Visible = _thumbnail.Image is null;
            return;
        }

        try
        {
            await _videoPlayer.EnsureCoreWebView2Async().WaitAsync(TimeSpan.FromSeconds(8));
            ConfigureYouTubePlayerIdentity();
            if (!_playerNavigationHandlerAttached)
            {
                _videoPlayer.CoreWebView2.NavigationCompleted += (_, navigation) =>
                {
                    if (!navigation.IsSuccess)
                    {
                        _videoPlayer.Visible = false;
                        _thumbnail.Visible = true;
                        if (_thumbnail.Tag is Control placeholder) placeholder.Visible = _thumbnail.Image is null;
                        _openSourceButton.Visible = true;
                    }
                };
                _playerNavigationHandlerAttached = true;
            }

            if (!_playerMessageHandlerAttached)
            {
                _videoPlayer.CoreWebView2.WebMessageReceived += (_, message) =>
                {
                    if (!string.Equals(message.TryGetWebMessageAsString(), "video-error", StringComparison.Ordinal)) return;
                    _videoPlayer.Visible = false;
                    _thumbnail.Visible = true;
                    if (_thumbnail.Tag is Control placeholder) placeholder.Visible = _thumbnail.Image is null;
                    _openSourceButton.Visible = true;
                };
                _playerMessageHandlerAttached = true;
            }

            if (youtube)
            {
                _videoPlayer.CoreWebView2.Navigate(embedUrl);
            }
            else _videoPlayer.NavigateToString(BuildEmbeddedVideoHtml(directVideoUrl!));
            _videoPlayer.Visible = true;
            _thumbnail.Visible = false;
            if (_thumbnail.Tag is Control placeholder) placeholder.Visible = false;
            _videoPlayer.BringToFront();
        }
        catch
        {
            _videoPlayer.Visible = false;
            _thumbnail.Visible = true;
            if (_thumbnail.Tag is Control placeholder) placeholder.Visible = _thumbnail.Image is null;
            _openSourceButton.Visible = true;
        }
    }

    private void ConfigureYouTubePlayerIdentity()
    {
        if (_playerRequestHandlerAttached) return;
        var core = _videoPlayer.CoreWebView2;
        core.AddWebResourceRequestedFilter("https://youtube.com/*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter("https://*.youtube.com/*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) =>
        {
            if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var requestUri) || !IsYouTubeHost(requestUri.Host)) return;
            try
            {
                args.Request.Headers.SetHeader("Referer", YouTubeAppIdentity.HttpReferer);
                Debug.WriteLine($"Voryda YouTube request identity set: {requestUri.Host}{requestUri.AbsolutePath}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Voryda could not set YouTube Referer: {ex.Message}");
            }
        };
        _playerRequestHandlerAttached = true;
    }

    private static bool IsYouTubeHost(string host) =>
        host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase);

    private static string BuildEmbeddedVideoHtml(string mediaUrl)
    {
        var safeUrl = WebUtility.HtmlEncode(mediaUrl);
        return $$"""
            <!doctype html>
            <html><head><meta name="viewport" content="width=device-width, initial-scale=1">
            <style>
              html,body{margin:0;width:100%;height:100%;overflow:hidden;background:#14181c}
              video{width:100%;height:100%;object-fit:contain;background:#14181c}
              #failure{display:none;position:absolute;inset:0;color:#fff;font:16px Segoe UI, sans-serif;
                align-items:center;justify-content:center;text-align:center;padding:24px;box-sizing:border-box}
            </style></head>
            <body><video id="media" controls autoplay playsinline preload="metadata" src="{{safeUrl}}"></video>
            <div id="failure">No se pudo reproducir aquí. Usa «Abrir fuente original» para abrir el vídeo en su sitio.</div>
            <script>
              document.getElementById('media').addEventListener('error', () => {
                document.getElementById('media').style.display = 'none';
                document.getElementById('failure').style.display = 'flex';
                if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage('video-error');
              });
            </script></body></html>
            """;
    }

    private void Timeline_RangeChanged(object? sender, EventArgs e) => UpdateTimelineFields();

    private void Url_TextChanged(object? sender, EventArgs e)
    {
        if (_previewUrl is null || string.Equals(_url.Text.Trim(), _previewUrl, StringComparison.Ordinal)) return;
        _preview = null;
        _previewUrl = null;
        _timeline.Enabled = false;
        _videoPlayer.Visible = false;
        _openSourceButton.Visible = false;
        _thumbnail.Visible = true;
        var old = _thumbnail.Image;
        _thumbnail.Image = null;
        old?.Dispose();
        if (_thumbnail.Tag is Control placeholder) placeholder.Visible = true;
        _videoTitle.Text = "Aún no hay ningún video";
        _videoInfo.Text = "Carga la vista previa para ver sus detalles y seleccionar un fragmento.";
        _start.Clear();
        _end.Clear();
    }

    private void UpdateTimelineFields()
    {
        var start = _timeline.StartTime;
        var end = _timeline.EndTime;
        _updatingTimelineFields = true;
        try
        {
            _start.Text = FormatTimestamp(start);
            _end.Text = FormatTimestamp(end);
        }
        finally
        {
            _updatingTimelineFields = false;
        }
        UpdateClipSummary(start, end);
    }

    private void StartTextChanged(object? sender, EventArgs e) => UpdateTimelineFromFields();

    private void UpdateTimelineFromFields()
    {
        if (!_timeline.Enabled || _updatingTimelineFields) return;
        if (!TimestampParser.TryParse(_start.Text, out var start) || !TimestampParser.TryParse(_end.Text, out var end))
        {
            SetClipRangeMessage("Formato no válido. Usa segundos, MM:SS o HH:MM:SS.", true);
            return;
        }
        var startTime = start ?? TimeSpan.Zero;
        var endTime = end ?? _timeline.Duration;
        if (startTime >= endTime)
        {
            SetClipRangeMessage("El final debe ser posterior al inicio.", true);
            return;
        }
        if (startTime > _timeline.Duration || endTime > _timeline.Duration)
        {
            SetClipRangeMessage($"Los tiempos deben quedar dentro de la duración ({FormatTimestamp(_timeline.Duration)}).", true);
            return;
        }
        _timeline.SetRange(startTime, endTime);
        UpdateClipSummary(_timeline.StartTime, _timeline.EndTime);
    }

    private void UpdateClipSummary(TimeSpan start, TimeSpan end)
    {
        SetClipRangeMessage(start <= TimeSpan.Zero && end >= _timeline.Duration
            ? $"Vídeo completo · {FormatTimestamp(_timeline.Duration)}"
            : $"Tramo · {FormatTimestamp(start)}–{FormatTimestamp(end)} · {FormatTimestamp(end - start)}", false);
    }

    private void SetClipRangeMessage(string message, bool invalid)
    {
        _clipTimes.Text = message;
        _clipTimes.ForeColor = invalid ? Color.Firebrick : Muted;
    }

    private static string FormatTimestamp(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");

    private async Task DownloadButton_Click()
    {
        var url = _url.Text.Trim(); if (!ValidateUrl(url)) return;
        var folder = _folder.Text.Trim();
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { MessageBox.Show($"No se puede usar la carpeta: {ex.Message}", "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        if (!TimestampParser.TryParse(_start.Text, out var start) || !TimestampParser.TryParse(_end.Text, out var end))
        { MessageBox.Show("Usa segundos, MM:SS o HH:MM:SS para el recorte.", "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var startTime = start ?? TimeSpan.Zero;
        if (end.HasValue && end.Value <= startTime) { MessageBox.Show("El final del recorte debe ir después del inicio.", "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        var sourceDuration = _preview?.DurationSeconds;
        var isWholeVideo = startTime <= TimeSpan.Zero &&
                           (!end.HasValue || sourceDuration is > 0 && end.Value.TotalSeconds >= sourceDuration.Value - 0.51);
        if (sourceDuration is > 0 &&
            (startTime.TotalSeconds >= sourceDuration.Value ||
             end is { } requestedEnd && requestedEnd.TotalSeconds > sourceDuration.Value + (isWholeVideo ? 0.51 : 0)))
        {
            MessageBox.Show($"El tramo debe quedar dentro de la duración del vídeo ({FormatTimestamp(TimeSpan.FromSeconds(sourceDuration.Value))}).", "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var clip = start.HasValue || end.HasValue
            ? isWholeVideo ? null : new TimestampClip(startTime, end)
            : null;
        var quality = IndexToQuality(_quality.SelectedIndex);
        _settings = _settings with { LastUrl = url, LastQuality = quality, SaveFolder = folder, FileName = string.IsNullOrWhiteSpace(_fileName.Text) ? "%(title)s.%(ext)s" : _fileName.Text.Trim(), EmbedMetadata = _embedMetadata.Checked, EmbedThumbnail = _embedThumbnail.Checked, WriteSubtitles = _subtitles.Checked, ExportLandscape16x9 = _landscape16x9.Checked };
        AppSettings.Save(_settings);
        var settings = new DownloadSettings(url, quality, clip, folder, _settings.FileName) { EmbedMetadata = _settings.EmbedMetadata, EmbedThumbnail = _settings.EmbedThumbnail, WriteSubtitles = _settings.WriteSubtitles, ExportLandscape16x9 = _settings.ExportLandscape16x9 };
        await RunDownloadAsync(settings);
    }

    private async Task RunDownloadAsync(DownloadSettings settings)
    {
        SetDownloading(true); _progress.Value = 0; SetStatus("Iniciando descarga…");
        _lastDownloadError = null;
        _downloadCancellationRequested = false;
        var startupCancellation = new CancellationTokenSource();
        _downloadStartupCancellation = startupCancellation;
        try
        {
            _downloader = new YtDlpProcess(); _downloader.ProgressReceived += OnProgressReceived; _downloader.Exited += OnDownloadExited;
            await _downloader.StartAsync(settings, startupCancellation.Token);
        }
        catch (OperationCanceledException) when (startupCancellation.IsCancellationRequested)
        {
            _downloader?.Dispose();
            _downloader = null;
            if (!IsDisposed && !Disposing) { SetDownloading(false); SetStatus("Descarga cancelada"); }
        }
        catch (Exception ex)
        {
            _downloader?.Dispose();
            _downloader = null;
            if (!IsDisposed && !Disposing)
            {
                SetDownloading(false);
                SetStatus("No se pudo iniciar la descarga");
                MessageBox.Show(ex.Message, "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            if (ReferenceEquals(_downloadStartupCancellation, startupCancellation)) _downloadStartupCancellation = null;
            startupCancellation.Dispose();
        }
    }

    private void OnProgressReceived(object? sender, DownloadEvent evt)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => OnProgressReceived(sender, evt))); return; }
        switch (evt.Type)
        {
            case DownloadEventType.Progress:
                if (evt.Percent.HasValue) _progress.Value = Math.Clamp((int)Math.Round(evt.Percent.Value), 0, 100);
                SetStatus(string.Join(" · ", new[] { evt.Size, evt.Speed is null ? null : "Velocidad " + evt.Speed, evt.Eta is null ? null : "Restan " + evt.Eta }.Where(x => x is not null)) is { Length: > 0 } value ? value : "Descargando…"); break;
            case DownloadEventType.Merging: SetStatus("Combinando audio y video…"); break;
            case DownloadEventType.Destination: SetStatus("Guardando: " + Path.GetFileName(evt.FilePath ?? "video")); break;
            case DownloadEventType.Extracting: SetStatus("Procesando audio…"); break;
            case DownloadEventType.Converting: SetStatus("Recortando y exportando MP4 apaisado 16:9…"); break;
            case DownloadEventType.Error: _lastDownloadError = evt.FilePath; SetStatus("Error: " + evt.FilePath); break;
        }
    }

    private void OnDownloadExited(object? sender, int code)
    {
        if (InvokeRequired) { BeginInvoke(new Action(() => OnDownloadExited(sender, code))); return; }
        if (code == 0)
        {
            SetStatus("Descarga completada ✓");
            _progress.Value = 100;
        }
        else if (_downloadCancellationRequested) SetStatus("Descarga cancelada");
        else
        {
            SetStatus($"La descarga falló (código {code})");
            var message = string.IsNullOrWhiteSpace(_lastDownloadError)
                ? $"yt-dlp terminó con el código {code}. Comprueba que el video se puede reproducir y que yt-dlp está actualizado."
                : _lastDownloadError;
            MessageBox.Show(message, "Voryda Down · error de descarga", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        _downloader?.Dispose(); _downloader = null; SetDownloading(false);
        _downloadCancellationRequested = false;
    }

    private void OpenClipRadar()
    {
        using var radar = new ClipRadarForm(PrepareClipDownload);
        radar.ShowDialog(this);
    }

    private void PrepareClipDownload(string url, string title, string start, string end)
    {
        _url.Text = url;
        _start.Text = start;
        _end.Text = end;
        _fileName.Text = "%(title)s__clip.%(ext)s";
        _landscape16x9.Checked = true;
        _settings = _settings with { ExportLandscape16x9 = true };
        AppSettings.Save(_settings);
        SetStatus("Clip seleccionado: " + title + " · revisa el tramo y pulsa Descargar");
        _ = LoadPreviewAsync();
    }

    private void OpenSettings()
    {
        using var dialog = new SettingsForm(_settings);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings = dialog.Settings with { LastQuality = IndexToQuality(_quality.SelectedIndex), EmbedMetadata = _embedMetadata.Checked, EmbedThumbnail = _embedThumbnail.Checked, WriteSubtitles = _subtitles.Checked, ExportLandscape16x9 = _landscape16x9.Checked }; _folder.Text = _settings.SaveFolder; _quality.SelectedIndex = QualityToIndex(_settings.LastQuality);
        _fileName.Text = _settings.FileName; _embedMetadata.Checked = _settings.EmbedMetadata; _embedThumbnail.Checked = _settings.EmbedThumbnail; _subtitles.Checked = _settings.WriteSubtitles; _landscape16x9.Checked = _settings.ExportLandscape16x9; AppSettings.Save(_settings); _ = RefreshToolStatusAsync();
    }

    private void BrowseButton_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog { Description = "Elige dónde guardar tus descargas", UseDescriptionForTitle = true, SelectedPath = _folder.Text };
        if (dialog.ShowDialog(this) == DialogResult.OK) { _folder.Text = dialog.SelectedPath; _settings = _settings with { SaveFolder = dialog.SelectedPath }; AppSettings.Save(_settings); }
    }

    private void CancelButton_Click(object? sender, EventArgs e) { _downloadCancellationRequested = true; _downloadStartupCancellation?.Cancel(); _downloader?.Cancel(); SetStatus("Cancelando…"); }
    private void OpenFolder() { try { Directory.CreateDirectory(_folder.Text); Process.Start(new ProcessStartInfo("explorer.exe", _folder.Text) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(ex.Message, "Voryda Down"); } }
    private static void OpenLink(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show("No se pudo abrir el enlace: " + ex.Message, "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Error); } }

    private async Task RefreshToolStatusAsync()
    {
        var refreshVersion = Interlocked.Increment(ref _toolStatusRefreshVersion);
        var tools = await Task.Run(() => (
            YtDlp: TryFind(YtDlpProcess.FindYtDlp),
            Ffmpeg: TryFind(YtDlpProcess.FindFfmpeg),
            Runtime: YtDlpProcess.FindYouTubeJavaScriptRuntime()));
        if (IsDisposed || Disposing || refreshVersion != _toolStatusRefreshVersion) return;

        var runtime = tools.Runtime is null ? "JS ✗" : "JS " + tools.Runtime.Name + " " + tools.Runtime.Version;
        _toolStatus.Text = $"yt-dlp {(tools.YtDlp ? "✓" : "✗")} · FFmpeg {(tools.Ffmpeg ? "✓" : "✗")} · {runtime}";
        _toolStatus.AutoEllipsis = true;
        _toolStatus.ForeColor = tools.YtDlp && tools.Ffmpeg && tools.Runtime is not null ? Muted : Color.FromArgb(168, 100, 35);
    }
    private static bool TryFind(Func<string> find) { try { _ = find(); return true; } catch { return false; } }

    private bool ValidateUrl(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) return true;
        MessageBox.Show("Introduce un enlace completo que empiece por http:// o https://.", "Voryda Down", MessageBoxButtons.OK, MessageBoxIcon.Warning); _url.Focus(); return false;
    }
    private static bool TryGetYouTubeEmbedUrl(string value, out string embedUrl)
    {
        embedUrl = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;

        var host = uri.Host;
        var isYouTube = host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
                        host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
                        host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
        if (!isYouTube) return false;

        string? videoId = null;
        if (host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
            videoId = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault();
        else if (uri.AbsolutePath.Equals("/watch", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var component in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = component.Split('=', 2);
                if (Uri.UnescapeDataString(pair[0]).Equals("v", StringComparison.OrdinalIgnoreCase))
                {
                    videoId = pair.Length > 1 ? Uri.UnescapeDataString(pair[1]) : null;
                    break;
                }
            }
        }
        else
        {
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && new[] { "embed", "shorts", "live", "v" }.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
                videoId = parts[1];
        }

        if (videoId is null || videoId.Length != 11 || !videoId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;
        embedUrl = $"https://www.youtube.com/embed/{Uri.EscapeDataString(videoId)}?playsinline=1&rel=0";
        return true;
    }
    private void SetPreviewLoading(bool loading) { _isLoadingPreview = loading; _previewButton.Enabled = !loading; _url.Enabled = !loading && !_isDownloading; _previewButton.Text = loading ? "Cargando…" : "Ver video"; }
    private void SetDownloading(bool value) { _isDownloading = value; _downloadButton.Enabled = !value; _cancelButton.Enabled = value; _previewButton.Enabled = !value && !_isLoadingPreview; _url.Enabled = !value && !_isLoadingPreview; _quality.Enabled = !value; _start.Enabled = !value; _end.Enabled = !value; _browseButton.Enabled = !value; _fileName.Enabled = !value; _embedMetadata.Enabled = !value; _embedThumbnail.Enabled = !value; _subtitles.Enabled = !value; _landscape16x9.Enabled = !value; }
    private void SetStatus(string value) => _status.Text = value;
    private void MainForm_FormClosing(object? sender, FormClosingEventArgs e) { if (_isDownloading && MessageBox.Show("Hay una descarga en curso. ¿Quieres salir?", "Voryda Down", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No) { e.Cancel = true; return; } if (_isDownloading) { _downloadStartupCancellation?.Cancel(); _downloader?.Cancel(); } _notifyIcon.Visible = false; }
    private void ShowFromTray() { WindowState = FormWindowState.Normal; Show(); Activate(); }
    private void HideToTray() { _notifyIcon.Visible = true; Hide(); }
    private void CloseApp() { _notifyIcon.Visible = false; Close(); }
    private static string IndexToQuality(int i) => i switch { 1 => "1080p", 2 => "720p", 3 => "480p", 4 => "audio", _ => "best" };
    private static int QualityToIndex(string q) => q switch { "1080p" => 1, "720p" => 2, "480p" => 3, "audio" => 4, _ => 0 };
    private static Panel Card() => new() { BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
    private static Label Heading(string text) => new() { Text = text, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Green, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 0, 6) };
    private static Label FieldLabel(string text) => new() { Text = text, Font = new Font("Segoe UI", 9, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Margin = new Padding(0, 8, 0, 3) };
    private static Button LinkButton(string text, EventHandler click) { var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Green, Cursor = Cursors.Hand, AutoSize = true }; b.FlatAppearance.BorderColor = Color.FromArgb(220, 226, 230); b.Click += click; return b; }
    private static void StyleButton(Button button, Color background, Color foreground) { button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 0; button.BackColor = background; button.ForeColor = foreground; button.Font = new Font("Segoe UI", 9, FontStyle.Bold); button.Cursor = Cursors.Hand; }
    private static Icon? LoadIcon() { try { var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AreaDown.ico"); if (File.Exists(path)) return new Icon(path); path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "assets", "AreaDown.ico"); return File.Exists(path) ? new Icon(path) : null; } catch { return null; } }
}

internal sealed record VideoPreview(string Title, string? Uploader, string? Duration, string? UploadDate, string? Resolution, string? FileSize, string? ThumbnailUrl, string? FormatSummary, string? WebpageUrl, double? DurationSeconds, string? DirectMediaUrl)
{
    public static VideoPreview Parse(string json)
    {
        using var doc = JsonDocument.Parse(json); var root = doc.RootElement;
        string? Get(string name) => root.TryGetProperty(name, out var p) && p.ValueKind is not JsonValueKind.Null and not JsonValueKind.Undefined ? p.ToString() : null;
        double? durationSeconds = null;
        string? duration = null;
        if (root.TryGetProperty("duration", out var d) && d.TryGetDouble(out var seconds) &&
            double.IsFinite(seconds) && seconds > 0 && seconds <= TimeSpan.MaxValue.TotalSeconds)
        {
            durationSeconds = seconds;
            duration = "Duración · " + TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? "h\\:mm\\:ss" : "m\\:ss");
        }
        var date = Get("upload_date"); if (date is { Length: 8 }) date = $"{date[..4]}-{date[4..6]}-{date[6..]}";
        var height = GetHeight(root); var resolution = height > 0 ? $"Resolución · {height}p" : null;
        var size = Get("filesize_approx") ?? Get("filesize"); if (long.TryParse(size, out var bytes)) size = "Tamaño aprox. · " + (bytes / 1048576d).ToString("N1") + " MB"; else size = null;
        string? formats = null;
        if (root.TryGetProperty("formats", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            var heights = list.EnumerateArray()
                .Select(GetHeight)
                .Where(value => value > 0)
                .Distinct()
                .OrderDescending()
                .Take(5)
                .ToArray();
            if (heights.Length > 0) formats = "Calidades · " + string.Join(" / ", heights.Select(value => value + "p"));
        }

        string? directUrl = null;
        if (root.TryGetProperty("formats", out var mediaFormats) && mediaFormats.ValueKind == JsonValueKind.Array)
        {
            var playableFormats = mediaFormats.EnumerateArray()
                .Where(format => GetPlayableMp4Url(format) is not null)
                .OrderBy(format => GetHeight(format) > 1080 ? 1 : 0)
                .ThenByDescending(GetHeight);
            directUrl = playableFormats.Select(GetPlayableMp4Url).FirstOrDefault(value => value is not null);
        }
        directUrl ??= GetPlayableMp4Url(root);
        if (!IsHttpUrl(directUrl) || Uri.TryCreate(directUrl, UriKind.Absolute, out var directUri) &&
            directUri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            directUrl = null;

        return new VideoPreview(Get("title") ?? "Video sin título", Get("uploader") ?? Get("channel"), duration, date is null ? null : "Publicado · " + date, resolution, size, Get("thumbnail"), formats, Get("webpage_url"), durationSeconds, directUrl);
    }

    private static string? GetPlayableMp4Url(JsonElement format)
    {
        if (format.ValueKind != JsonValueKind.Object) return null;
        if (!format.TryGetProperty("ext", out var extension) || !extension.ToString().Equals("mp4", StringComparison.OrdinalIgnoreCase)) return null;
        if (!format.TryGetProperty("vcodec", out var videoCodec) || videoCodec.ToString().Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        if (!format.TryGetProperty("acodec", out var audioCodec) || audioCodec.ToString().Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        return format.TryGetProperty("url", out var media) && IsHttpUrl(media.ToString()) ? media.ToString() : null;
    }

    private static int GetHeight(JsonElement format) =>
        format.ValueKind == JsonValueKind.Object && format.TryGetProperty("height", out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var height) ? height : 0;

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
}

internal sealed class SettingsForm : Form
{
    private readonly TextBox _folder = new(); private readonly TextBox _filename = new();
    public AppSettings Settings { get; private set; }
    public SettingsForm(AppSettings settings)
    {
        Settings = settings;
        Text = "Ajustes · Voryda Down";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(560, 330);
        MinimumSize = new Size(500, 290);
        BackColor = Color.FromArgb(246, 247, 249);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 2 };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        Controls.Add(root);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White, Padding = new Padding(14) };
        var content = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 6, Padding = new Padding(0, 0, 4, 4) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 40, 26, 40, 34, 40, 40 }) content.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        content.Controls.Add(new Label { Text = "Preferencias", Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = Color.FromArgb(30, 36, 42), Dock = DockStyle.Fill }, 0, 0);
        content.Controls.Add(new Label { Text = "Carpeta predeterminada", ForeColor = Color.FromArgb(104, 114, 124), TextAlign = ContentAlignment.BottomLeft, Dock = DockStyle.Fill }, 0, 1);
        var folder = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        folder.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folder.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        _folder.Text = settings.SaveFolder; _folder.Dock = DockStyle.Fill; _folder.ReadOnly = true;
        var browse = new Button { Text = "Cambiar…", Dock = DockStyle.Fill };
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog { SelectedPath = _folder.Text, Description = "Elige tu carpeta de descargas", UseDescriptionForTitle = true }; if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath; };
        folder.Controls.Add(_folder); folder.Controls.Add(browse, 1, 0); content.Controls.Add(folder, 0, 2);
        content.Controls.Add(new Label { Text = "Plantilla del nombre de archivo (variables yt-dlp admitidas)", ForeColor = Color.FromArgb(104, 114, 124), TextAlign = ContentAlignment.BottomLeft, Dock = DockStyle.Fill }, 0, 3);
        _filename.Text = settings.FileName; _filename.Dock = DockStyle.Fill; content.Controls.Add(_filename, 0, 4);
        content.Controls.Add(new Label { Text = "Calidad, metadatos y subtítulos se ajustan en la ventana principal.", ForeColor = Color.FromArgb(104, 114, 124), TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill }, 0, 5);
        scroll.Controls.Add(content);
        void FitContent() => content.Width = Math.Max(220, scroll.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
        scroll.Resize += (_, _) => FitContent();
        root.Controls.Add(scroll, 0, 0);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        var save = new Button { Text = "Guardar", DialogResult = DialogResult.OK, Width = 104, Height = 34 };
        save.Click += (_, _) => Settings = settings with { SaveFolder = _folder.Text, FileName = string.IsNullOrWhiteSpace(_filename.Text) ? "%(title)s.%(ext)s" : _filename.Text.Trim() };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Width = 104, Height = 34, Margin = new Padding(0, 0, 8, 0) };
        actions.Controls.Add(save); actions.Controls.Add(cancel); root.Controls.Add(actions, 0, 1);
        AcceptButton = save;
        CancelButton = cancel;
        Shown += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            var scale = Math.Max(1d, DeviceDpi / 96d);
            var maxWidth = Math.Max(500, (int)Math.Floor(area.Width / scale));
            var maxHeight = Math.Max(290, (int)Math.Floor(area.Height / scale));
            MinimumSize = new Size(Math.Min(500, maxWidth), Math.Min(290, maxHeight));
            Size = new Size(Math.Min(560, maxWidth), Math.Min(330, maxHeight));
            FitContent();
        };
    }
}
