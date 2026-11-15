using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace TileView;

internal sealed class MainForm : Form
{
    private readonly ConfigStore _store;
    private AppConfig _cfg;
    private readonly string? _startupError;

    private readonly MenuStrip _menu = new();
    private readonly Label _editBanner = new()
    {
        Dock = DockStyle.Top,
        Height = 26,
        TextAlign = ContentAlignment.MiddleCenter,
        BackColor = Color.FromArgb(0, 102, 204),
        ForeColor = Color.White,
        Text = "EDIT MODE  —  click  +  to add a tile,  ✎  to edit,  ✕  to remove.  File ▸ Settings for grid size.  Ctrl+E to finish."
    };
    private readonly TableLayoutPanel _grid = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Dictionary<string, TilePanel> _tiles = new();
    private readonly List<Control> _placeholders = new();
    private readonly System.Windows.Forms.Timer _saveTimer = new() { Interval = 800 };

    private readonly ToolStripMenuItem _miEdit = new("&Edit mode") { ShortcutKeyDisplayString = "Ctrl+E" };
    private readonly ToolStripMenuItem _miFullscreen = new("&Fullscreen") { ShortcutKeyDisplayString = "F11" };
    private readonly ToolStripMenuItem _miDark = new("&Dark mode");

    private CoreWebView2Environment? _env;
    private bool _editMode;
    private bool _fullscreen;
    private TilePanel? _maximized;
    private FormBorderStyle _prevBorder;
    private FormWindowState _prevState;

    public MainForm(ConfigStore store)
    {
        _store = store;
        _cfg = store.Load(out _startupError);

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9f);
        Size = new Size(1280, 800);
        StartPosition = FormStartPosition.CenterScreen;
        if (Ui.AppIcon != null) Icon = Ui.AppIcon;

        // Dock order: grid fills what's left after the menu and banner
        Controls.Add(_grid);
        Controls.Add(_editBanner);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        BuildMenu();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };

        ApplyWindowPlacement();
        _editMode = _cfg.Tiles.Count == 0; // first run: open in edit mode
        ApplyTheme();
        Relayout();
    }

    // ---------------------------------------------------------------- startup

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_startupError != null) Ui.Error(this, _startupError);
        if (_cfg.StartFullscreen) ToggleFullscreen();

        try
        {
            _env = await CreateEnvironmentAsync();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Ui.Error(this,
                "The Microsoft Edge WebView2 Runtime is not installed on this computer.\n\n" +
                "Either install the WebView2 Evergreen Standalone Installer, or extract a\n" +
                "Fixed Version runtime into a folder named \"WebView2Runtime\" next to TileView.exe.");
            return;
        }
        catch (Exception ex)
        {
            Ui.Error(this, "Could not start the WebView2 browser engine:\n\n" + ex.Message);
            return;
        }
        InitPendingTiles();
    }

    private async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        var args = new List<string>
        {
            // Reduce background calls the Chromium engine makes on its own (not used by TileView)
            "--disable-background-networking",
            "--no-pings",
            // Unattended display: let a reloaded stream start playing without a click
            "--autoplay-policy=no-user-gesture-required"
        };

        // SECURITY: this value is passed on the browser command line. A tampered/imported config
        // with spaces could inject other switches (e.g. --remote-debugging-port), so only accept
        // host-name characters and drop the value otherwise.
        var allow = _cfg.AuthServerAllowlist.Trim();
        if (allow.Length > 0)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(allow, @"^[A-Za-z0-9.*_\-,:\[\]]+$"))
                args.Add("--auth-server-allowlist=" + allow);
            else
                Ui.Error(this, "The Windows auth host list in the configuration contains invalid characters and was ignored.");
        }

        var options = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = string.Join(" ", args),
            // Off: don't automatically sign in to Microsoft/Entra ID sites with the Windows account.
            // Intranet Kerberos/NTLM is unaffected (controlled by the allowlist above).
            AllowSingleSignOnUsingOSPrimaryAccount = false
        };

        // Optional Fixed Version runtime shipped next to the exe (for servers without the Evergreen runtime)
        string? browserFolder = null;
        var fixedDir = Path.Combine(AppContext.BaseDirectory, "WebView2Runtime");
        if (Directory.Exists(fixedDir))
        {
            var exe = Directory.GetFiles(fixedDir, "msedgewebview2.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe != null) browserFolder = Path.GetDirectoryName(exe);
        }

        Directory.CreateDirectory(_store.UserDataFolder);
        return await CoreWebView2Environment.CreateAsync(browserFolder, _store.UserDataFolder, options);
    }

    private void InitPendingTiles()
    {
        if (_env == null) return;
        foreach (var tile in _tiles.Values) _ = tile.InitAsync(_env); // no-op for already initialized tiles
    }

    // ---------------------------------------------------------------- menu & keys

    private void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(Item("&Add tile...", "Ctrl+N", () => AddTile(null, null)));
        file.DropDownItems.Add(Item("&Settings...", "Ctrl+,", OpenSettings));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("&Import layout...", null, ImportLayout));
        file.DropDownItems.Add(Item("E&xport layout...", null, ExportLayout));
        file.DropDownItems.Add(Item("Show config &file", null, ShowConfigFile));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(Item("E&xit", "Alt+F4", Close));

        var view = new ToolStripMenuItem("&View");
        _miEdit.Click += (_, _) => ToggleEditMode();
        _miFullscreen.Click += (_, _) => ToggleFullscreen();
        _miDark.Click += (_, _) => { _cfg.DarkMode = !_cfg.DarkMode; ApplyTheme(); Relayout(); SaveNow(); };
        view.DropDownItems.Add(_miEdit);
        view.DropDownItems.Add(_miFullscreen);
        view.DropDownItems.Add(_miDark);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(Item("&Reload all tiles", "Ctrl+F5", ReloadAll));
        view.DropDownItems.Add(Item("&Mute all tiles", "Ctrl+M", () => SetAudioTile(null)));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(Item("&Keyboard shortcuts", null, () => MessageBox.Show(this,
            "Ctrl+E\tToggle edit mode\n" +
            "Ctrl+N\tAdd tile\n" +
            "Ctrl+,\tSettings\n" +
            "F11\tFullscreen on/off\n" +
            "Esc\tRestore maximized tile / leave fullscreen\n" +
            "Ctrl+F5\tReload all tiles\n" +
            "Ctrl+M\tMute all tiles\n\n" +
            "Click a tile's speaker button to hear only that tile.\n" +
            "Right-click a tile's title bar for reload, zoom, maximize and more.\n" +
            "Double-click a title bar to maximize that tile.",
            "Keyboard shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Information)));

        _menu.Items.AddRange(new ToolStripItem[] { file, view, help });
    }

    private static ToolStripMenuItem Item(string text, string? shortcut, Action onClick)
    {
        var mi = new ToolStripMenuItem(text);
        if (shortcut != null) mi.ShortcutKeyDisplayString = shortcut;
        mi.Click += (_, _) => onClick();
        return mi;
    }

    // Handled here (not via menu ShortcutKeys) so keys also work in fullscreen when the menu is hidden.
    // The WebView2 control forwards accelerator keys from the page to ProcessCmdKey.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F11: ToggleFullscreen(); return true;
            case Keys.Control | Keys.E: ToggleEditMode(); return true;
            case Keys.Control | Keys.N: AddTile(null, null); return true;
            case Keys.Control | Keys.Oemcomma: OpenSettings(); return true;
            case Keys.Control | Keys.F5: ReloadAll(); return true;
            case Keys.Control | Keys.M: SetAudioTile(null); return true;
            case Keys.Escape when _maximized != null: RestoreMaximized(); return true;
            case Keys.Escape when _fullscreen: ToggleFullscreen(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------------------------------------------------------------- layout

    private void Relayout()
    {
        if (_maximized != null) { _maximized.IsMaximized = false; _maximized = null; }

        _grid.SuspendLayout();

        foreach (var p in _placeholders) { _grid.Controls.Remove(p); p.Dispose(); }
        _placeholders.Clear();

        _grid.ColumnStyles.Clear();
        _grid.RowStyles.Clear();
        _grid.ColumnCount = _cfg.Columns;
        _grid.RowCount = _cfg.Rows;
        for (int c = 0; c < _cfg.Columns; c++) _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / _cfg.Columns));
        for (int r = 0; r < _cfg.Rows; r++) _grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / _cfg.Rows));

        int half = _cfg.Gap / 2;
        var margin = new Padding(half, half, _cfg.Gap - half, _cfg.Gap - half);
        _grid.Padding = margin;

        // Remove tiles that were deleted from the config
        var ids = _cfg.Tiles.Select(t => t.Id).ToHashSet();
        foreach (var id in _tiles.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            var dead = _tiles[id];
            _grid.Controls.Remove(dead);
            dead.Dispose();
            _tiles.Remove(id);
        }

        // Add new tiles, move existing ones (existing browsers are kept, so pages don't reload)
        foreach (var t in _cfg.Tiles)
        {
            if (!_tiles.TryGetValue(t.Id, out var panel))
            {
                panel = CreateTilePanel(t);
                _tiles[t.Id] = panel;
                _grid.Controls.Add(panel, t.Column, t.Row);
            }
            else
            {
                _grid.SetCellPosition(panel, new TableLayoutPanelCellPosition(t.Column, t.Row));
            }
            _grid.SetColumnSpan(panel, t.ColumnSpan);
            _grid.SetRowSpan(panel, t.RowSpan);
            panel.Margin = margin;
            panel.Visible = true;
            panel.ApplyConfig(t, _cfg, _editMode);
            panel.SetAudio(t.Id == _cfg.AudioTileId);
        }

        // In edit mode, empty cells get an "Add tile" button
        if (_editMode)
        {
            var occupied = new bool[_cfg.Rows, _cfg.Columns];
            foreach (var t in _cfg.Tiles)
                for (int r = t.Row; r < Math.Min(_cfg.Rows, t.Row + t.RowSpan); r++)
                    for (int c = t.Column; c < Math.Min(_cfg.Columns, t.Column + t.ColumnSpan); c++)
                        occupied[r, c] = true;

            for (int r = 0; r < _cfg.Rows; r++)
                for (int c = 0; c < _cfg.Columns; c++)
                {
                    if (occupied[r, c]) continue;
                    var b = new Button
                    {
                        Text = "+  Add tile",
                        Dock = DockStyle.Fill,
                        FlatStyle = FlatStyle.Flat,
                        Margin = margin,
                        Cursor = Cursors.Hand,
                        Font = new Font("Segoe UI", 12f),
                        ForeColor = _cfg.DarkMode ? Color.Silver : Color.DimGray,
                        BackColor = _cfg.DarkMode ? Color.FromArgb(40, 40, 40) : Color.FromArgb(228, 228, 228)
                    };
                    b.FlatAppearance.BorderColor = Color.Gray;
                    int rr = r, cc = c;
                    b.Click += (_, _) => AddTile(rr, cc);
                    _grid.Controls.Add(b, c, r);
                    _placeholders.Add(b);
                }
        }

        _grid.ResumeLayout(true);
        InitPendingTiles();
    }

    private TilePanel CreateTilePanel(TileConfig t)
    {
        var p = new TilePanel(t, _cfg);
        p.EditRequested += (_, _) => EditTile(p.TileId);
        p.RemoveRequested += (_, _) => RemoveTile(p.TileId);
        p.MaximizeToggleRequested += (_, _) => ToggleMaximize(p);
        p.AudioSoloRequested += (_, _) => SetAudioTile(_cfg.AudioTileId == p.TileId ? null : p.TileId);
        p.ConfigChanged += (_, _) => ScheduleSave();
        return p;
    }

    private void ToggleMaximize(TilePanel p)
    {
        if (_maximized == p) { RestoreMaximized(); return; }
        if (_maximized != null) _maximized.IsMaximized = false;

        var t = p.Config;
        _grid.SuspendLayout();
        for (int c = 0; c < _grid.ColumnStyles.Count; c++)
        {
            bool inside = c >= t.Column && c < t.Column + t.ColumnSpan;
            _grid.ColumnStyles[c].SizeType = inside ? SizeType.Percent : SizeType.Absolute;
            _grid.ColumnStyles[c].Width = inside ? 100f / t.ColumnSpan : 0f;
        }
        for (int r = 0; r < _grid.RowStyles.Count; r++)
        {
            bool inside = r >= t.Row && r < t.Row + t.RowSpan;
            _grid.RowStyles[r].SizeType = inside ? SizeType.Percent : SizeType.Absolute;
            _grid.RowStyles[r].Height = inside ? 100f / t.RowSpan : 0f;
        }
        foreach (Control ctl in _grid.Controls) ctl.Visible = ctl == p;
        _grid.ResumeLayout(true);

        _maximized = p;
        p.IsMaximized = true;
    }

    private void RestoreMaximized() => Relayout();

    // Moving between monitors with different scaling, or an RDP session changing resolution
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        foreach (var t in _tiles.Values) t.RefreshBrowserBounds();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        foreach (var t in _tiles.Values) t.RefreshBrowserBounds();
    }

    // ---------------------------------------------------------------- tile actions

    private string? ValidatePlacement(TileConfig cand)
    {
        if (cand.Row + cand.RowSpan > _cfg.Rows || cand.Column + cand.ColumnSpan > _cfg.Columns)
            return $"The tile does not fit in the {_cfg.Rows} × {_cfg.Columns} grid.\nReduce the span or enlarge the grid in File ▸ Settings.";
        var clash = _cfg.Tiles.FirstOrDefault(t => t.Id != cand.Id && t.Overlaps(cand));
        return clash == null
            ? null
            : $"The tile overlaps \"{DisplayName(clash)}\" (row {clash.Row + 1}, column {clash.Column + 1}).\nChoose another position or span.";
    }

    private static string DisplayName(TileConfig t) =>
        !string.IsNullOrWhiteSpace(t.Title) ? t.Title
        : t.Pages.Count > 0 ? t.Pages[0].Url
        : "(untitled)";

    private void AddTile(int? row, int? col)
    {
        if (row == null || col == null)
        {
            var free = FindFreeCell();
            if (free == null)
            {
                Ui.Error(this, "The grid is full. Add rows or columns in File ▸ Settings, or remove a tile.");
                return;
            }
            row = free.Value.Item1;
            col = free.Value.Item2;
        }

        var tile = new TileConfig { Row = row.Value, Column = col.Value };
        using var dlg = new TileEditorForm(tile, _cfg, ValidatePlacement, "Add tile");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _cfg.Tiles.Add(dlg.Result);
        SaveNow();
        Relayout();
    }

    private (int, int)? FindFreeCell()
    {
        for (int r = 0; r < _cfg.Rows; r++)
            for (int c = 0; c < _cfg.Columns; c++)
            {
                var probe = new TileConfig { Id = "", Row = r, Column = c };
                if (!_cfg.Tiles.Any(t => t.Overlaps(probe))) return (r, c);
            }
        return null;
    }

    private void EditTile(string id)
    {
        int idx = _cfg.Tiles.FindIndex(t => t.Id == id);
        if (idx < 0) return;

        using var dlg = new TileEditorForm(_cfg.Tiles[idx].Clone(), _cfg, ValidatePlacement, "Edit tile");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _cfg.Tiles[idx] = dlg.Result;
        SaveNow();
        Relayout();
    }

    private void RemoveTile(string id)
    {
        var t = _cfg.Tiles.FirstOrDefault(x => x.Id == id);
        if (t == null) return;
        if (MessageBox.Show(this, $"Remove the tile \"{DisplayName(t)}\"?", "Remove tile",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        _cfg.Tiles.Remove(t);
        if (_cfg.AudioTileId == id) _cfg.AudioTileId = null;
        SaveNow();
        Relayout();
    }

    /// <summary>Solo audio: only the given tile plays sound (null = all muted). Remembered between runs.</summary>
    private void SetAudioTile(string? tileId)
    {
        _cfg.AudioTileId = tileId;
        foreach (var t in _tiles.Values) t.SetAudio(t.TileId == tileId);
        ScheduleSave();
    }

    private void ReloadAll()
    {
        foreach (var t in _tiles.Values) t.Reload();
    }

    // ---------------------------------------------------------------- settings / import / export

    private void OpenSettings()
    {
        using var dlg = new SettingsForm(_cfg, _store.ConfigPath);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var n = dlg.Result;

        var outside = _cfg.Tiles.Where(t => t.Row + t.RowSpan > n.Rows || t.Column + t.ColumnSpan > n.Columns).ToList();
        if (outside.Count > 0)
        {
            var names = string.Join("\n", outside.Select(t => "•  " + DisplayName(t)));
            if (MessageBox.Show(this,
                    $"These tiles don't fit in a {n.Rows} × {n.Columns} grid and will be removed:\n\n{names}\n\nContinue?",
                    "Settings", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _cfg.Tiles.RemoveAll(t => outside.Contains(t));
        }

        bool restartNeeded = !string.Equals(n.AuthServerAllowlist, _cfg.AuthServerAllowlist, StringComparison.OrdinalIgnoreCase);
        _cfg.CopySettingsFrom(n);
        ApplyTheme();
        SaveNow();
        Relayout();

        if (restartNeeded && _env != null)
            MessageBox.Show(this, "Restart TileView to apply the Windows authentication host list.", "Settings",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ImportLayout()
    {
        using var ofd = new OpenFileDialog { Filter = "TileView layout (*.json)|*.json|All files (*.*)|*.*", Title = "Import layout" };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        AppConfig imported;
        try { imported = ConfigStore.ReadFile(ofd.FileName); }
        catch (Exception ex) { Ui.Error(this, "Could not read the layout file:\n\n" + ex.Message); return; }

        if (MessageBox.Show(this, $"Replace the current layout with {imported.Tiles.Count} tile(s) from this file?",
                "Import layout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        // An imported file must not silently weaken security settings
        if (imported.IgnoreCertificateErrors &&
            MessageBox.Show(this, "The imported layout turns ON \"Ignore certificate errors\".\n\nKeep that setting?",
                "Import layout", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            imported.IgnoreCertificateErrors = false;
        if (!string.Equals(imported.AuthServerAllowlist, _cfg.AuthServerAllowlist, StringComparison.OrdinalIgnoreCase) &&
            imported.AuthServerAllowlist.Length > 0 &&
            MessageBox.Show(this, $"The imported layout sends your Windows credentials (Kerberos/NTLM) to:\n{imported.AuthServerAllowlist}\n\nKeep that setting?",
                "Import layout", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            imported.AuthServerAllowlist = _cfg.AuthServerAllowlist;

        imported.Window = _cfg.Window;
        foreach (var p in _tiles.Values) { _grid.Controls.Remove(p); p.Dispose(); }
        _tiles.Clear();
        _cfg = imported;
        ApplyTheme();
        SaveNow();
        Relayout();
    }

    private void ExportLayout()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "TileView layout (*.json)|*.json",
            FileName = "tileview-layout.json",
            Title = "Export layout"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try { ConfigStore.WriteFile(sfd.FileName, _cfg); }
        catch (Exception ex) { Ui.Error(this, "Could not save the file:\n\n" + ex.Message); }
    }

    private void ShowConfigFile()
    {
        SaveNow();
        try { Process.Start("explorer.exe", $"/select,\"{_store.ConfigPath}\""); }
        catch (Exception ex) { Ui.Error(this, ex.Message); }
    }

    // ---------------------------------------------------------------- modes & theme

    private void ToggleEditMode()
    {
        _editMode = !_editMode;
        ApplyTheme();
        Relayout();
    }

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _prevBorder = FormBorderStyle;
            _prevState = WindowState;
            _menu.Visible = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal; // needed so Maximized covers the taskbar
            WindowState = FormWindowState.Maximized;
            _fullscreen = true;
        }
        else
        {
            _menu.Visible = true;
            FormBorderStyle = _prevBorder;
            WindowState = FormWindowState.Normal;
            WindowState = _prevState;
            _fullscreen = false;
        }
        _miFullscreen.Checked = _fullscreen;
    }

    private void ApplyTheme()
    {
        var back = _cfg.DarkMode ? Ui.DarkBack : Ui.LightBack;
        BackColor = back;
        _grid.BackColor = back;
        _miDark.Checked = _cfg.DarkMode;
        _miEdit.Checked = _editMode;
        _editBanner.Visible = _editMode;
        Text = _editMode ? $"{_cfg.WindowTitle}  —  Edit mode" : _cfg.WindowTitle;
    }

    // ---------------------------------------------------------------- persistence

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        try { _store.Save(_cfg); }
        catch (Exception ex) { Ui.Error(this, $"Could not save settings to\n{_store.ConfigPath}\n\n{ex.Message}"); }
    }

    private void ApplyWindowPlacement()
    {
        var w = _cfg.Window;
        if (w == null || w.Width < 200 || w.Height < 150) return;
        var rect = new Rectangle(w.X, w.Y, w.Width, w.Height);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect))) return; // monitor gone
        StartPosition = FormStartPosition.Manual;
        Bounds = rect;
        if (w.Maximized) WindowState = FormWindowState.Maximized;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_fullscreen)
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _cfg.Window = new WindowPlacement
            {
                X = b.X, Y = b.Y, Width = b.Width, Height = b.Height,
                Maximized = WindowState == FormWindowState.Maximized
            };
        }
        _saveTimer.Stop();
        SaveNow();
        base.OnFormClosing(e);
    }
}
