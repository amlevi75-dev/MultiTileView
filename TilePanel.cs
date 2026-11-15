using System.Diagnostics;
using System.Globalization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TileView;

/// <summary>One tile: a title bar plus a full WebView2 browser (no iframe restrictions).</summary>
internal sealed class TilePanel : Panel
{
    private readonly ToolTip _tip = new();
    private readonly Panel _header = new() { Dock = DockStyle.Top, Height = 28 };
    private readonly Label _title = new()
    {
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 6, 0)
    };
    private readonly Button _btnMax;
    private readonly Button _btnAudio;
    private Color _headerFore = Color.White;
    private readonly Button _btnEdit;
    private readonly Button _btnRemove;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly ToolStripMenuItem _miNext;
    private readonly ToolStripMenuItem _miMax;

    private readonly System.Windows.Forms.Timer _rotateTimer = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new();
    private readonly System.Windows.Forms.Timer _retryTimer = new() { Interval = 30_000 };
    private readonly System.Windows.Forms.Timer _fitTimer = new() { Interval = 300 };      // debounced re-fit
    private readonly System.Windows.Forms.Timer _fitLateTimer = new() { Interval = 2500 }; // re-fit after late-loading content
    private bool _fitting;
    private readonly System.Windows.Forms.Timer _focusTimer = new() { Interval = 3000 }; // keeps "show only" applied on dynamic pages
    private readonly System.Windows.Forms.Timer _pickTimer = new() { Interval = 400 };   // polls the element picker
    private DateTime _pickStarted;
    private bool _picking;
    private bool _focusActive;

    // Freeze watchdog: reload when the main video stops advancing (frozen / stalled stream)
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 5000 };
    private readonly List<CoreWebView2Frame> _frames = new();   // iframes, where embedded players usually live
    private double? _vidLastTime;
    private DateTime _vidLastProgress;
    private bool _vidSeenPlaying;
    private bool _watchBusy;
    private int _freezeReloads;
    private readonly ToolStripMenuItem _miPick;
    private readonly ToolStripMenuItem _miUnfocus;

    private AppConfig _app;
    private int _pageIndex;
    private bool _initStarted;
    private bool _ready;
    private string? _lastError;

    public TileConfig Config { get; private set; }
    public string TileId => Config.Id;
    public bool IsMaximized { get; set; }

    public event EventHandler? EditRequested;
    public event EventHandler? RemoveRequested;
    public event EventHandler? MaximizeToggleRequested;
    /// <summary>The speaker button / menu item was used: make this tile the only one with sound (or mute it if it already is).</summary>
    public event EventHandler? AudioSoloRequested;

    /// <summary>True when this tile is the one allowed to play sound. All tiles start muted.</summary>
    public bool AudioOn { get; private set; }
    /// <summary>Raised when the tile changed its own config (e.g. zoom from the context menu).</summary>
    public event EventHandler? ConfigChanged;

    public TilePanel(TileConfig config, AppConfig app)
    {
        Config = config;
        _app = app;
        Dock = DockStyle.Fill; // fill the whole grid cell (without this the tile stays at the default 200x100)

        _btnMax = HeaderButton("⤢", "Maximize / restore (or double-click the title)");
        _btnAudio = HeaderButton("🔇", "Play this tile's sound (mutes all other tiles)");
        _btnAudio.Font = new Font("Segoe UI Emoji", 10f);
        _btnAudio.Click += (_, _) => AudioSoloRequested?.Invoke(this, EventArgs.Empty);
        _btnEdit = HeaderButton("✎", "Edit tile");
        _btnRemove = HeaderButton("✕", "Remove tile");
        _btnMax.Click += (_, _) => MaximizeToggleRequested?.Invoke(this, EventArgs.Empty);
        _btnEdit.Click += (_, _) => EditRequested?.Invoke(this, EventArgs.Empty);
        _btnRemove.Click += (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty);
        _title.DoubleClick += (_, _) => MaximizeToggleRequested?.Invoke(this, EventArgs.Empty);

        // Dock order: last added is docked first -> buttons on the right, title fills the rest
        _header.Controls.Add(_title);
        _header.Controls.Add(_btnAudio);
        _header.Controls.Add(_btnMax);
        _header.Controls.Add(_btnEdit);
        _header.Controls.Add(_btnRemove);

        Controls.Add(_web);
        Controls.Add(_header);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Edit tile...", null, (_, _) => EditRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Reload", null, (_, _) => Reload());
        _miNext = new ToolStripMenuItem("Next page", null, (_, _) => NextPage(manual: true));
        menu.Items.Add(_miNext);
        menu.Items.Add(new ToolStripSeparator());
        _miPick = new ToolStripMenuItem("Show only part of the page...", null, (_, _) => StartPick());
        _miUnfocus = new ToolStripMenuItem("Show the whole page", null, (_, _) => SetFocusSelector(null));
        menu.Items.Add(_miPick);
        menu.Items.Add(_miUnfocus);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Fit width to tile", null, (_, _) => SetScaleMode(ScaleModes.FitWidth));
        menu.Items.Add("Fit whole page to tile", null, (_, _) => SetScaleMode(ScaleModes.FitPage));
        menu.Items.Add("Zoom in", null, (_, _) => ChangeZoom(+0.1));
        menu.Items.Add("Zoom out", null, (_, _) => ChangeZoom(-0.1));
        menu.Items.Add("Zoom 100%", null, (_, _) => ChangeZoom(0));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open in default browser", null, (_, _) => OpenExternally());
        _miMax = new ToolStripMenuItem("Maximize", null, (_, _) => MaximizeToggleRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(_miMax);
        var miAudio = new ToolStripMenuItem("Play this tile's sound (solo)", null, (_, _) => AudioSoloRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(miAudio);
        menu.Opening += (_, _) => miAudio.Text = AudioOn ? "Mute this tile" : "Play this tile's sound (solo)";
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Remove tile", null, (_, _) => RemoveRequested?.Invoke(this, EventArgs.Empty));
        menu.Opening += (_, _) =>
        {
            _miNext.Visible = Config.Pages.Count > 1;
            _miMax.Text = IsMaximized ? "Restore" : "Maximize";
            _miPick.Enabled = _ready && !_picking;
            _miUnfocus.Visible = CurrentPage?.FocusSelector != null;
        };
        _header.ContextMenuStrip = menu;
        _title.ContextMenuStrip = menu;

        _rotateTimer.Tick += (_, _) => { if (!_picking) NextPage(manual: false); };
        _refreshTimer.Tick += (_, _) => { if (!_picking) Reload(); };
        _focusTimer.Tick += (_, _) => ApplyFocus();
        _watchTimer.Tick += (_, _) => CheckVideoFrozen();
        _pickTimer.Tick += (_, _) => PollPick();
        _retryTimer.Tick += (_, _) => { _retryTimer.Stop(); NavigateCurrent(); };
        _fitTimer.Tick += async (_, _) => { _fitTimer.Stop(); await FitAsync(); };
        _fitLateTimer.Tick += async (_, _) => { _fitLateTimer.Stop(); await FitAsync(); };
    }

    private Button HeaderButton(string glyph, string tip)
    {
        var b = new Button
        {
            Text = glyph,
            Dock = DockStyle.Right,
            Width = 30,
            FlatStyle = FlatStyle.Flat,
            TabStop = false,
            Font = new Font("Segoe UI Symbol", 10f),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        _tip.SetToolTip(b, tip);
        return b;
    }

    /// <summary>Applies (possibly changed) settings without reloading unless the URLs changed.</summary>
    public void ApplyConfig(TileConfig config, AppConfig app, bool editMode)
    {
        bool pagesChanged = !SamePages(Config.Pages, config.Pages);
        Config = config;
        _app = app;

        var back = Ui.ParseColor(config.HeaderBackColor, Ui.ParseColor(app.HeaderBackColor, Ui.DefaultHeaderBack));
        var fore = Ui.ParseColor(config.HeaderForeColor, Ui.ParseColor(app.HeaderForeColor, Color.White));

        _header.Visible = config.ShowTitle || editMode; // always show in edit mode so the tile can be edited
        _header.Height = app.HeaderHeight;
        _header.BackColor = back;
        _title.ForeColor = fore;
        if (Math.Abs(_title.Font.Size - app.HeaderFontSize) > 0.01f || !_title.Font.Bold)
            _title.Font = new Font("Segoe UI", app.HeaderFontSize, FontStyle.Bold);
        _title.RightToLeft = app.RightToLeftTitles ? RightToLeft.Yes : RightToLeft.No;
        _title.TextAlign = app.CenterTitles ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft;

        _headerFore = fore;
        foreach (var b in new[] { _btnAudio, _btnMax, _btnEdit, _btnRemove })
        {
            b.BackColor = back;
            b.ForeColor = fore;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, 0.3f);
        }
        _btnEdit.Visible = editMode;
        _btnRemove.Visible = editMode;

        BackColor = app.DarkMode ? Ui.DarkBack : Ui.LightBack;
        _web.DefaultBackgroundColor = BackColor;

        SetTimer(_rotateTimer, config.Pages.Count > 1 ? config.RotationSeconds : 0);
        SetTimer(_refreshTimer, config.RefreshSeconds);

        if (_ready)
        {
            _web.CoreWebView2.Profile.PreferredColorScheme = app.DarkMode
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Auto;
            ApplyScrollbarStyle();
            ApplyFocus();
            ScheduleFit();
            if (pagesChanged)
            {
                _pageIndex = 0;
                NavigateCurrent();
            }
        }
        UpdateTitle();
        UpdateAudioButton();
    }

    // ------------------------------------------------------------ solo audio

    /// <summary>Turns this tile's sound on or off. The main window keeps at most one tile on.</summary>
    public void SetAudio(bool on)
    {
        AudioOn = on;
        if (_ready)
        {
            try { _web.CoreWebView2.IsMuted = !on; }
            catch (InvalidOperationException) { /* browser closing */ }
        }
        UpdateAudioButton();
    }

    /// <summary>
    /// 🔊 = this tile's sound is on. 🔇 = muted; drawn in an accent color when the page is
    /// actually producing sound, so you can see which muted tiles have something to hear.
    /// </summary>
    private void UpdateAudioButton()
    {
        if (IsDisposed) return;
        bool playing = false;
        if (_ready)
        {
            try { playing = _web.CoreWebView2.IsDocumentPlayingAudio; }
            catch (InvalidOperationException) { }
        }
        _btnAudio.Text = AudioOn ? "🔊" : "🔇";
        _btnAudio.ForeColor = AudioOn ? Color.FromArgb(80, 220, 120)
            : playing ? Color.FromArgb(255, 196, 0)
            : _headerFore;
        _tip.SetToolTip(_btnAudio,
            AudioOn ? "Sound on - click to mute this tile"
            : playing ? "This tile is playing sound (muted) - click to hear only this tile"
            : "Play this tile's sound (mutes all other tiles)");
    }

    /// <summary>Creates the browser. Safe to call more than once.</summary>
    public async Task InitAsync(CoreWebView2Environment env)
    {
        if (_initStarted) return;
        _initStarted = true;
        try
        {
            await _web.EnsureCoreWebView2Async(env);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _lastError = "Browser failed to start";
            _tip.SetToolTip(_title, ex.Message);
            UpdateTitle();
            return;
        }
        if (IsDisposed) return;

        var core = _web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false; // zoom is controlled per tile, avoids accidental Ctrl+wheel changes
        // Hardening for an unattended display
        core.Settings.AreDevToolsEnabled = false;          // no F12 console for passers-by
        core.Settings.IsWebMessageEnabled = false;         // no page -> host message channel (none is used)
        core.Settings.AreHostObjectsAllowed = false;       // no .NET objects exposed to pages
        core.Settings.IsGeneralAutofillEnabled = false;    // don't store form data
        core.Settings.IsPasswordAutosaveEnabled = false;   // don't store passwords
        core.Settings.IsReputationCheckingRequired = false; // no SmartScreen URL lookups to Microsoft

        // Block navigation to anything that isn't a web page / allowed scheme (e.g. custom protocol handlers)
        core.NavigationStarting += (_, e) =>
        {
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) ||
                u.Scheme is not ("http" or "https" or "file" or "about" or "data" or "blob"))
            {
                e.Cancel = true;
                return;
            }
            _focusActive = false;          // new document: "show only" is re-applied once it loads
            ResetVideoWatch();
            if (_picking) EndPick(null);   // the picker lives in the old document
        };
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true; // never start external apps from a page
        core.Profile.PreferredColorScheme = _app.DarkMode
            ? CoreWebView2PreferredColorScheme.Dark
            : CoreWebView2PreferredColorScheme.Auto;

        // Keep popups / target=_blank inside the tile
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            core.Navigate(e.Uri);
        };
        core.ServerCertificateErrorDetected += (_, e) =>
        {
            // Only for hosts that are explicitly configured in one of this tile's page URLs.
            // A redirect to any other host with a bad certificate is still blocked (prevents MITM).
            if (_app.IgnoreCertificateErrors &&
                Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var req) &&
                Config.Pages.Any(p => Uri.TryCreate(p.Url, UriKind.Absolute, out var pu) &&
                                      string.Equals(pu.Host, req.Host, StringComparison.OrdinalIgnoreCase)))
            {
                e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            }
        };
        core.NavigationCompleted += OnNavigationCompleted;
        core.DOMContentLoaded += (_, _) => { ApplyScrollbarStyle(); ApplyFocus(); ScheduleFit(); };
        core.FrameCreated += (_, e) =>
        {
            var frame = e.Frame;
            _frames.Add(frame);
            frame.Destroyed += (_, _) => _frames.Remove(frame);
        };
        core.ProcessFailed += (_, e) =>
        {
            // Self-heal: a crashed or hung page is reloaded by the retry timer
            _lastError = "Page process " + e.ProcessFailedKind;
            UpdateTitle();
            _retryTimer.Stop();
            _retryTimer.Interval = 5_000;
            _retryTimer.Start();
        };

        // Every tile starts muted unless it is the chosen audio tile - set before the first page loads
        core.IsMuted = !AudioOn;
        core.IsDocumentPlayingAudioChanged += (_, _) => UpdateAudioButton();
        core.IsMutedChanged += (_, _) => UpdateAudioButton();

        _ready = true;
        _focusTimer.Start();
        _watchTimer.Start();
        NavigateCurrent();
        RefreshBrowserBounds();
    }

    /// <summary>
    /// Forces the WebView2 to re-read its size. Guards against the browser keeping a size it was
    /// created with (e.g. before layout/DPI scaling finished), which shows the page small in a corner.
    /// </summary>
    public void RefreshBrowserBounds()
    {
        if (!_ready || IsDisposed || !IsHandleCreated) return;
        BeginInvoke((MethodInvoker)(() =>
        {
            if (IsDisposed) return;
            _web.Dock = DockStyle.None;
            var area = ClientRectangle;
            if (_header.Visible) { area.Y += _header.Height; area.Height -= _header.Height; }
            _web.Bounds = new Rectangle(area.X, area.Y, Math.Max(1, area.Width - 1), Math.Max(1, area.Height - 1));
            _web.Dock = DockStyle.Fill; // re-layout to the real size -> WebView2 gets the correct bounds
        }));
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        RefreshBrowserBounds();
        ScheduleFit();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ScheduleFit();
    }

    private void SetScaleMode(string mode)
    {
        Config.ScaleMode = mode;
        ScheduleFit(0);
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ScheduleFit(int delayMs = 300)
    {
        if (!_ready || IsDisposed) return;
        _fitTimer.Stop();
        _fitTimer.Interval = Math.Max(1, delayMs);
        _fitTimer.Start();
    }

    /// <summary>
    /// Scales the page to the tile. Zoom is relative to the screen's DPI scale, so:
    ///   CSS pixels shown across the tile = tile width in device pixels / (dpiScale * zoom)
    /// FitWidth: choose zoom so exactly PageWidth CSS pixels span the tile.
    /// FitPage:  additionally shrink so the full document height fits too.
    /// </summary>
    private async Task FitAsync()
    {
        if (!_ready || IsDisposed || _fitting) return;
        if (Config.ScaleMode == ScaleModes.Manual) { SetZoom(Config.Zoom); return; }
        // A focused element already fills the tile; scale 1:1 so player controls stay readable
        if (_focusActive) { SetZoom(1.0); return; }

        int w = _web.ClientSize.Width, h = _web.ClientSize.Height;
        if (w < 20 || h < 20) return;
        double dpi = DeviceDpi / 96.0;
        double zoom = w / (dpi * Config.PageWidth);

        if (Config.ScaleMode == ScaleModes.FitPage)
        {
            _fitting = true;
            try
            {
                SetZoom(zoom);          // lay the page out at the target width first
                await Task.Delay(200);  // let it re-flow
                if (!_ready || IsDisposed) return;
                // Read-only measurement of the page height; nothing is sent anywhere
                var json = await _web.CoreWebView2.ExecuteScriptAsync(
                    "Math.max(document.documentElement ? document.documentElement.scrollHeight : 0," +
                    " document.body ? document.body.scrollHeight : 0)");
                if (double.TryParse(json, NumberStyles.Float, CultureInfo.InvariantCulture, out var contentHeight) && contentHeight > 0)
                    zoom = Math.Min(zoom, h / (dpi * contentHeight));
            }
            catch
            {
                // page navigated away mid-measurement - the next fit will catch up
            }
            finally
            {
                _fitting = false;
            }
            if (!_ready || IsDisposed) return;
        }
        SetZoom(zoom);
    }

    // ------------------------------------------------------------ freeze watchdog

    private void ResetVideoWatch()
    {
        _vidLastTime = null;
        _vidSeenPlaying = false;
        _vidLastProgress = DateTime.UtcNow;
    }

    /// <summary>
    /// Every 5 s: find the largest video (main page and iframes) and check that its playback time moves.
    /// Only a video that has been playing and then stops for FreezeReloadSeconds triggers a reload,
    /// so pages with a paused preview or no video are left alone.
    /// </summary>
    private async void CheckVideoFrozen()
    {
        if (!_ready || IsDisposed || _picking || _watchBusy || Config.FreezeReloadSeconds <= 0) return;
        _watchBusy = true;
        try
        {
            double? time = null;
            double bestArea = -1;

            async Task Probe(Func<Task<string>> run)
            {
                string json;
                try { json = await run(); }
                catch { return; } // frame gone / cross-process frame not ready
                if (string.IsNullOrEmpty(json) || json == "null") return;
                try
                {
                    var arr = System.Text.Json.JsonSerializer.Deserialize<double[]>(json);
                    if (arr is { Length: 2 } && arr[1] > bestArea) { bestArea = arr[1]; time = arr[0]; }
                }
                catch { /* unexpected result - ignore */ }
            }

            await Probe(() => _web.CoreWebView2.ExecuteScriptAsync(PageScripts.VideoProgress));
            foreach (var frame in _frames.ToArray())
                await Probe(() => frame.ExecuteScriptAsync(PageScripts.VideoProgress));
            if (IsDisposed || !_ready) return;

            var now = DateTime.UtcNow;
            if (time == null) { ResetVideoWatch(); return; } // no video on the page

            bool moved = _vidLastTime == null || Math.Abs(time.Value - _vidLastTime.Value) > 0.05;
            if (_vidLastTime != null && moved) _vidSeenPlaying = true;
            _vidLastTime = time;

            if (moved) { _vidLastProgress = now; return; }
            if (!_vidSeenPlaying) return; // never started (e.g. waiting for a click) - nothing to recover

            if ((now - _vidLastProgress).TotalSeconds >= Config.FreezeReloadSeconds)
            {
                _freezeReloads++;
                _tip.SetToolTip(_title,
                    $"Video froze - reloaded automatically at {DateTime.Now:HH:mm} ({_freezeReloads} time(s) so far)");
                ResetVideoWatch();
                NavigateCurrent(); // fresh load of the configured URL (new stream token)
            }
        }
        finally
        {
            _watchBusy = false;
        }
    }

    // ------------------------------------------------------------ "show only part of the page"

    private TilePage? CurrentPage => Config.Pages.Count == 0 ? null : Config.Pages[_pageIndex % Config.Pages.Count];

    /// <summary>Applies (or removes) the current page's "show only" selector. Idempotent and cheap.</summary>
    private async void ApplyFocus()
    {
        if (!_ready || IsDisposed || _picking) return;
        var selector = CurrentPage?.FocusSelector;
        if (selector == null && !_focusActive) return;

        string result;
        try { result = await _web.CoreWebView2.ExecuteScriptAsync(PageScripts.Focus(selector)); }
        catch { return; } // page navigating / browser closing
        if (IsDisposed) return;

        bool active = result == "\"ok\"";
        if (active != _focusActive)
        {
            _focusActive = active;
            ScheduleFit(50);
        }
        if (result == "\"invalid\"")
        {
            _tip.SetToolTip(_title, "The \"show only\" selector is not valid: " + selector);
        }
    }

    private void SetFocusSelector(string? selector)
    {
        var page = CurrentPage;
        if (page == null) return;
        page.FocusSelector = string.IsNullOrWhiteSpace(selector) ? null : selector.Trim();
        ConfigChanged?.Invoke(this, EventArgs.Empty);
        ApplyFocus();
    }

    private async void StartPick()
    {
        if (!_ready || _picking || CurrentPage == null) return;

        // Show the whole page while picking
        if (_focusActive)
        {
            try { await _web.CoreWebView2.ExecuteScriptAsync(PageScripts.Focus(null)); } catch { return; }
            _focusActive = false;
        }
        string started;
        try { started = await _web.CoreWebView2.ExecuteScriptAsync(PageScripts.StartPicker); }
        catch { return; }
        if (started != "\"started\"" && started != "\"busy\"") return;

        _picking = true;
        _pickStarted = DateTime.UtcNow;
        _web.Focus(); // so arrow keys / Esc reach the page
        _pickTimer.Start();
        UpdateTitle();
    }

    private async void PollPick()
    {
        if (!_picking || !_ready || IsDisposed) { _pickTimer.Stop(); return; }
        if (DateTime.UtcNow - _pickStarted > TimeSpan.FromMinutes(2))
        {
            try { await _web.CoreWebView2.ExecuteScriptAsync(PageScripts.CancelPicker); } catch { }
            EndPick(null);
            return;
        }

        string json;
        try { json = await _web.CoreWebView2.ExecuteScriptAsync(PageScripts.ReadPicked); }
        catch { return; }
        if (!_picking || json == "null") return;

        string? picked;
        try { picked = System.Text.Json.JsonSerializer.Deserialize<string>(json); }
        catch { picked = null; }
        EndPick(string.IsNullOrEmpty(picked) ? null : picked);
    }

    /// <param name="selector">The chosen selector, or null when cancelled.</param>
    private void EndPick(string? selector)
    {
        _pickTimer.Stop();
        _picking = false;
        UpdateTitle();
        if (selector != null) SetFocusSelector(selector);
        else ApplyFocus(); // cancelled: restore the previous "show only", if any
    }

    private void SetZoom(double zoom)
    {
        zoom = Math.Clamp(zoom, 0.25, 5.0); // WebView2's supported range
        if (Math.Abs(_web.ZoomFactor - zoom) > 0.001) _web.ZoomFactor = zoom;
    }

    /// <summary>Hides (or restores) scrollbars with a page style. The page can still scroll with the mouse wheel.</summary>
    private void ApplyScrollbarStyle()
    {
        if (!_ready || IsDisposed) return;
        var on = Config.HideScrollbars ? "true" : "false";
        try { _ = _web.CoreWebView2.ExecuteScriptAsync(
            "(function(on){var id='tileview-noscroll';var s=document.getElementById(id);" +
            "if(on&&!s){s=document.createElement('style');s.id=id;" +
            "s.textContent='::-webkit-scrollbar{display:none!important}html,body{scrollbar-width:none!important}';" +
            "(document.head||document.documentElement).appendChild(s);}" +
            "else if(!on&&s){s.remove();}})(" + on + ")"); }
        catch (InvalidOperationException) { /* browser closing */ }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // Chromium can reset zoom on navigation; re-apply scaling now and again after late content
        ApplyScrollbarStyle();
        ApplyFocus();
        ScheduleFit();
        _fitLateTimer.Stop();
        _fitLateTimer.Start();

        if (e.IsSuccess)
        {
            _lastError = null;
            _retryTimer.Stop();
            _tip.SetToolTip(_title, _web.Source?.ToString() ?? "");
        }
        else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            _lastError = e.WebErrorStatus.ToString();
            _tip.SetToolTip(_title, $"Failed to load ({_lastError}). Retrying every 30 seconds.");
            _retryTimer.Stop();
            _retryTimer.Interval = 30_000;
            _retryTimer.Start();
        }
        UpdateTitle();
    }

    private void NavigateCurrent()
    {
        if (!_ready || IsDisposed || Config.Pages.Count == 0) { UpdateTitle(); return; }
        _pageIndex %= Config.Pages.Count;
        var url = Config.Pages[_pageIndex].Url;
        if (_picking) EndPick(null);
        try
        {
            _web.CoreWebView2.Navigate(url);
        }
        catch (ArgumentException)
        {
            _lastError = "Invalid URL";
            _tip.SetToolTip(_title, "Invalid URL: " + url);
        }
        UpdateTitle();
    }

    public void Reload()
    {
        if (!_ready) return;
        // After a failure, navigate again to the configured URL instead of reloading the error page
        if (_lastError != null) NavigateCurrent();
        else _web.CoreWebView2.Reload();
    }

    private void NextPage(bool manual)
    {
        if (Config.Pages.Count < 2) return;
        _pageIndex = (_pageIndex + 1) % Config.Pages.Count;
        NavigateCurrent();
        if (manual && _rotateTimer.Enabled) { _rotateTimer.Stop(); _rotateTimer.Start(); }
    }

    private void ChangeZoom(double delta)
    {
        // Start from what is currently shown, so zooming from a fitted tile feels natural
        double current = _ready && Config.ScaleMode != ScaleModes.Manual ? _web.ZoomFactor : Config.Zoom;
        Config.ScaleMode = ScaleModes.Manual;
        Config.Zoom = delta == 0 ? 1.0 : Math.Clamp(Math.Round(current + delta, 2), 0.25, 5.0);
        if (_ready) _web.ZoomFactor = Config.Zoom;
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OpenExternally()
    {
        var url = _ready ? _web.Source?.ToString() : null;
        if (string.IsNullOrEmpty(url) && Config.Pages.Count > 0) url = Config.Pages[_pageIndex % Config.Pages.Count].Url;
        // SECURITY: the URL can be controlled by the web page, and ShellExecute would happily run
        // file:// executables or custom protocol handlers. Only hand plain web URLs to the shell.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Ui.Error(this, "Only http:// and https:// pages can be opened in the default browser.");
            return;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Ui.Error(this, ex.Message); }
    }

    private void UpdateTitle()
    {
        var pages = Config.Pages;
        string text = Config.Title.Trim();
        if (pages.Count > 0)
        {
            var page = pages[_pageIndex % pages.Count];
            if (!string.IsNullOrWhiteSpace(page.Title))
                text = text.Length == 0 ? page.Title!.Trim() : $"{text} — {page.Title!.Trim()}";
            if (text.Length == 0)
                text = Uri.TryCreate(page.Url, UriKind.Absolute, out var u) ? u.Host : page.Url;
            if (pages.Count > 1)
                text += $"   ({_pageIndex % pages.Count + 1}/{pages.Count})";
        }
        else if (text.Length == 0)
        {
            text = "(no URL)";
        }
        if (_lastError != null) text = "⚠ " + text;
        if (_picking) text = "◎ Click the part to show (↑ bigger, ↓ smaller, Esc cancel) — " + text;
        _title.Text = text;
    }

    private static void SetTimer(System.Windows.Forms.Timer timer, int seconds)
    {
        if (seconds <= 0) { timer.Stop(); return; }
        int ms = (int)Math.Min(int.MaxValue, seconds * 1000L);
        if (timer.Enabled && timer.Interval == ms) return; // don't reset a running countdown
        timer.Stop();
        timer.Interval = ms;
        timer.Start();
    }

    private static bool SamePages(List<TilePage> a, List<TilePage> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (!string.Equals(a[i].Url, b[i].Url, StringComparison.Ordinal)) return false;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rotateTimer.Dispose();
            _fitTimer.Dispose();
            _fitLateTimer.Dispose();
            _focusTimer.Dispose();
            _pickTimer.Dispose();
            _watchTimer.Dispose();
            _refreshTimer.Dispose();
            _retryTimer.Dispose();
            _tip.Dispose();
            _header.ContextMenuStrip?.Dispose();
            _web.Dispose();
        }
        base.Dispose(disposing);
    }
}
