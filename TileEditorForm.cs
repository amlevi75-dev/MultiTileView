namespace TileView;

/// <summary>Dialog to add or edit one tile: title, URLs, rotation, refresh, zoom, position, colors.</summary>
internal sealed class TileEditorForm : Form
{
    private readonly TileConfig _tile;
    private readonly AppConfig _app;
    private readonly Func<TileConfig, string?> _validatePlacement;

    private readonly TextBox _txtTitle = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _chkShowTitle = new() { Text = "Show title bar", AutoSize = true };
    private readonly DataGridView _pages = new();
    private readonly NumericUpDown _numRotate;
    private readonly NumericUpDown _numRefresh;
    private readonly NumericUpDown _numFreeze;
    private readonly NumericUpDown _numZoom;
    private readonly NumericUpDown _numPageWidth;
    private readonly ComboBox _cmbScale = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(3, 3, 12, 3) };
    private readonly CheckBox _chkHideScroll = new() { Text = "Hide scrollbars", AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private readonly NumericUpDown _numRow;
    private readonly NumericUpDown _numCol;
    private readonly NumericUpDown _numRowSpan;
    private readonly NumericUpDown _numColSpan;
    private readonly CheckBox _chkCustomColors = new() { Text = "Custom colors", AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
    private readonly Button _btnBack;
    private readonly Button _btnFore;

    public TileConfig Result => _tile;

    public TileEditorForm(TileConfig tile, AppConfig app, Func<TileConfig, string?> validatePlacement, string caption)
    {
        _tile = tile;
        _app = app;
        _validatePlacement = validatePlacement;

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = caption;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        if (Ui.AppIcon != null) Icon = Ui.AppIcon;
        ClientSize = new Size(780, 720);
        MinimumSize = new Size(640, 600);

        _numRotate = Ui.Num(0, 86400, tile.RotationSeconds);
        _numRefresh = Ui.Num(0, 86400, tile.RefreshSeconds);
        _numFreeze = Ui.Num(0, 3600, tile.FreezeReloadSeconds);
        _numZoom = Ui.Num(25, 500, (int)Math.Round(tile.Zoom * 100));
        _numZoom.Increment = 5;
        _numPageWidth = Ui.Num(320, 7680, tile.PageWidth);
        _numPageWidth.Increment = 80;
        _cmbScale.Items.AddRange(new object[] { "Fit width to tile", "Fit whole page to tile", "Manual zoom" });
        _cmbScale.SelectedIndex = Math.Max(0, Array.IndexOf(ScaleModes.All, tile.ScaleMode));
        _cmbScale.SelectedIndexChanged += (_, _) => UpdateScaleControls();
        _chkHideScroll.Checked = tile.HideScrollbars;
        _numRow = Ui.Num(1, app.Rows, tile.Row + 1);
        _numCol = Ui.Num(1, app.Columns, tile.Column + 1);
        _numRowSpan = Ui.Num(1, app.Rows, tile.RowSpan);
        _numColSpan = Ui.Num(1, app.Columns, tile.ColumnSpan);
        _numRow.Width = _numCol.Width = _numRowSpan.Width = _numColSpan.Width = 55;

        bool custom = tile.HeaderBackColor != null || tile.HeaderForeColor != null;
        _btnBack = Ui.ColorButton(Ui.ParseColor(tile.HeaderBackColor, Ui.ParseColor(app.HeaderBackColor, Ui.DefaultHeaderBack)));
        _btnFore = Ui.ColorButton(Ui.ParseColor(tile.HeaderForeColor, Ui.ParseColor(app.HeaderForeColor, Color.White)));
        _chkCustomColors.Checked = custom;
        _btnBack.Enabled = _btnFore.Enabled = custom;
        _chkCustomColors.CheckedChanged += (_, _) => _btnBack.Enabled = _btnFore.Enabled = _chkCustomColors.Checked;

        _txtTitle.Text = tile.Title;
        _chkShowTitle.Checked = tile.ShowTitle;

        SetupPagesGrid();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(10),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        void AddRow(string label, Control control, bool fill = false)
        {
            root.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100f) : new RowStyle(SizeType.AutoSize));
            root.Controls.Add(Ui.Caption(label), 0, root.RowStyles.Count - 1);
            root.Controls.Add(control, 1, root.RowStyles.Count - 1);
        }

        AddRow("Title", _txtTitle);
        AddRow("", _chkShowTitle);
        AddRow("Pages", BuildPagesPanel(), fill: true);
        AddRow("", Ui.Hint("One row per URL. With 2+ rows the tile rotates. Page title is optional and shown next to the tile title.\nTo show only part of a page, it is easiest to right-click the tile title bar and choose Show only part of the page.\nIf no scheme is given, https:// is assumed (type http:// explicitly for plain-HTTP servers)."));
        AddRow("Rotate every", Ui.Flow(_numRotate, Ui.Hint("seconds (0 = off, only used with 2+ pages)")));
        AddRow("Auto-refresh", Ui.Flow(_numRefresh, Ui.Hint("seconds (0 = off). For 24/7 streams, e.g. 14400 = every 4 hours")));
        AddRow("Frozen video", Ui.Flow(Ui.Hint("Reload if the video stops for"), _numFreeze, Ui.Hint("seconds (0 = off)")));
        AddRow("Scaling", Ui.Flow(_cmbScale, _chkHideScroll));
        AddRow("", Ui.Flow(Ui.Hint("Lay out page as"), _numPageWidth, Ui.Hint("px wide"), Ui.Hint("   Zoom"), _numZoom, Ui.Hint("%")));
        AddRow("", Ui.Hint("Fit width: the page is drawn as on a screen this wide, then scaled to the tile (1280 suits most sites,\n1920 for full-HD dashboards). Fit whole page also shrinks it until the full height fits."));
        UpdateScaleControls();
        AddRow("Position", Ui.Flow(
            Ui.Hint("Row"), _numRow, Ui.Hint("Column"), _numCol,
            Ui.Hint("Row span"), _numRowSpan, Ui.Hint("Column span"), _numColSpan));
        AddRow("Title bar colors", Ui.Flow(_chkCustomColors, Ui.Hint("Background"), _btnBack, Ui.Hint("Text"), _btnFore));

        var ok = new Button { Text = "OK", Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
        ok.Click += OnOk;
        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0)
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(buttons, 0, root.RowStyles.Count - 1);
        root.SetColumnSpan(buttons, 2);
        root.RowCount = root.RowStyles.Count;

        Controls.Add(root);
        AcceptButton = ok;
        CancelButton = cancel;

        Shown += (_, _) => (_tile.Pages.Count == 0 ? (Control)_pages : _txtTitle).Focus();
    }

    private void UpdateScaleControls()
    {
        bool manual = _cmbScale.SelectedIndex == 2;
        _numZoom.Enabled = manual;
        _numPageWidth.Enabled = !manual;
    }

    private void SetupPagesGrid()
    {
        _pages.Dock = DockStyle.Fill;
        _pages.AllowUserToAddRows = true;
        _pages.AllowUserToDeleteRows = true;
        _pages.AllowUserToResizeRows = false;
        _pages.RowHeadersWidth = 28;
        _pages.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _pages.BackgroundColor = SystemColors.Window;
        _pages.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Page title (optional)", FillWeight = 25 });
        _pages.Columns.Add(new DataGridViewTextBoxColumn { Name = "Url", HeaderText = "URL", FillWeight = 50 });
        _pages.Columns.Add(new DataGridViewTextBoxColumn { Name = "Focus", HeaderText = "Show only (CSS selector, optional)", FillWeight = 25 });
        foreach (var p in _tile.Pages)
            _pages.Rows.Add(p.Title ?? "", p.Url, p.FocusSelector ?? "");
    }

    private Control BuildPagesPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Height = 180, Margin = new Padding(3) };
        var side = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.TopDown,
            Width = 90,
            WrapContents = false,
            Padding = new Padding(6, 0, 0, 0)
        };
        var up = new Button { Text = "▲ Up", Width = 80 };
        var down = new Button { Text = "▼ Down", Width = 80 };
        var remove = new Button { Text = "Remove", Width = 80 };
        up.Click += (_, _) => MoveRow(-1);
        down.Click += (_, _) => MoveRow(+1);
        remove.Click += (_, _) =>
        {
            var cell = _pages.CurrentCell;
            if (cell != null && !_pages.Rows[cell.RowIndex].IsNewRow)
            {
                _pages.CancelEdit();
                _pages.Rows.RemoveAt(cell.RowIndex);
            }
        };
        side.Controls.AddRange(new Control[] { up, down, remove });
        panel.Controls.Add(_pages);
        panel.Controls.Add(side);
        return panel;
    }

    private void MoveRow(int delta)
    {
        _pages.EndEdit();
        var cell = _pages.CurrentCell;
        if (cell == null) return;
        int i = cell.RowIndex, j = i + delta;
        if (_pages.Rows[i].IsNewRow || j < 0 || j >= _pages.Rows.Count || _pages.Rows[j].IsNewRow) return;
        var row = _pages.Rows[i];
        _pages.Rows.RemoveAt(i);
        _pages.Rows.Insert(j, row);
        _pages.CurrentCell = _pages.Rows[j].Cells[cell.ColumnIndex];
    }

    private void OnOk(object? sender, EventArgs e)
    {
        _pages.EndEdit();

        var pages = new List<TilePage>();
        foreach (DataGridViewRow r in _pages.Rows)
        {
            if (r.IsNewRow) continue;
            var title = (r.Cells[0].Value?.ToString() ?? "").Trim();
            var raw = (r.Cells[1].Value?.ToString() ?? "").Trim();
            var focus = (r.Cells[2].Value?.ToString() ?? "").Trim();
            if (raw.Length == 0)
            {
                if (title.Length > 0) { Ui.Error(this, $"The page \"{title}\" has no URL."); return; }
                continue;
            }
            if (!Ui.TryNormalizeUrl(raw, out var url)) { Ui.Error(this, $"This URL is not valid:\n{raw}"); return; }
            pages.Add(new TilePage
            {
                Url = url,
                Title = title.Length == 0 ? null : title,
                FocusSelector = focus.Length == 0 ? null : focus
            });
        }
        if (pages.Count == 0) { Ui.Error(this, "Add at least one URL."); return; }

        _tile.Title = _txtTitle.Text.Trim();
        _tile.ShowTitle = _chkShowTitle.Checked;
        _tile.Pages = pages;
        _tile.RotationSeconds = (int)_numRotate.Value;
        _tile.RefreshSeconds = (int)_numRefresh.Value;
        _tile.FreezeReloadSeconds = (int)_numFreeze.Value;
        _tile.Zoom = (double)_numZoom.Value / 100.0;
        _tile.ScaleMode = ScaleModes.All[Math.Max(0, _cmbScale.SelectedIndex)];
        _tile.PageWidth = (int)_numPageWidth.Value;
        _tile.HideScrollbars = _chkHideScroll.Checked;
        _tile.Row = (int)_numRow.Value - 1;
        _tile.Column = (int)_numCol.Value - 1;
        _tile.RowSpan = (int)_numRowSpan.Value;
        _tile.ColumnSpan = (int)_numColSpan.Value;
        _tile.HeaderBackColor = _chkCustomColors.Checked ? Ui.ToHtml(_btnBack.BackColor) : null;
        _tile.HeaderForeColor = _chkCustomColors.Checked ? Ui.ToHtml(_btnFore.BackColor) : null;

        var error = _validatePlacement(_tile);
        if (error != null) { Ui.Error(this, error); return; }

        DialogResult = DialogResult.OK;
        Close();
    }
}
