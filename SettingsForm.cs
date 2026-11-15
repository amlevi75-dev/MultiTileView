namespace TileView;

/// <summary>Global settings: grid size, look and feel, browser options.</summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig _result;

    private readonly NumericUpDown _numRows, _numCols, _numGap, _numHeaderHeight, _numFont;
    private readonly TextBox _txtWindowTitle = new() { Dock = DockStyle.Fill };
    private readonly TextBox _txtAllowlist = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _chkCenter = new() { Text = "Center titles", AutoSize = true };
    private readonly CheckBox _chkRtl = new() { Text = "Right-to-left titles (Hebrew)", AutoSize = true };
    private readonly CheckBox _chkDark = new() { Text = "Dark mode", AutoSize = true };
    private readonly CheckBox _chkFullscreen = new() { Text = "Start in fullscreen (kiosk)", AutoSize = true };
    private readonly CheckBox _chkIgnoreCert = new() { Text = "Ignore certificate errors (internal CAs / self-signed)", AutoSize = true };
    private readonly Button _btnBack, _btnFore;

    public AppConfig Result => _result;

    public SettingsForm(AppConfig current, string configPath)
    {
        _result = current.Clone();

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Settings";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        if (Ui.AppIcon != null) Icon = Ui.AppIcon;
        // Size to content so OK/Cancel are always visible, whatever the DPI or font
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _numRows = Ui.Num(1, ConfigStore.MaxGrid, current.Rows);
        _numCols = Ui.Num(1, ConfigStore.MaxGrid, current.Columns);
        _numGap = Ui.Num(0, 40, current.Gap);
        _numHeaderHeight = Ui.Num(16, 80, current.HeaderHeight);
        _numFont = Ui.Num(6, 36, (int)Math.Round(current.HeaderFontSize));
        _txtWindowTitle.Text = current.WindowTitle;
        _txtAllowlist.Text = current.AuthServerAllowlist;
        _chkCenter.Checked = current.CenterTitles;
        _chkRtl.Checked = current.RightToLeftTitles;
        _chkDark.Checked = current.DarkMode;
        _chkFullscreen.Checked = current.StartFullscreen;
        _chkIgnoreCert.Checked = current.IgnoreCertificateErrors;
        _btnBack = Ui.ColorButton(Ui.ParseColor(current.HeaderBackColor, Ui.DefaultHeaderBack));
        _btnFore = Ui.ColorButton(Ui.ParseColor(current.HeaderForeColor, Color.White));

        var root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            Padding = new Padding(10),
            MinimumSize = new Size(640, 0)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        void AddRow(string label, Control control)
        {
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(Ui.Caption(label), 0, root.RowStyles.Count - 1);
            root.Controls.Add(control, 1, root.RowStyles.Count - 1);
        }

        AddRow("Grid", Ui.Flow(Ui.Hint("Rows"), _numRows, Ui.Hint("Columns"), _numCols, Ui.Hint("Gap (px)"), _numGap));
        AddRow("Title bar", Ui.Flow(Ui.Hint("Height"), _numHeaderHeight, Ui.Hint("Font size"), _numFont));
        AddRow("Title bar colors", Ui.Flow(Ui.Hint("Background"), _btnBack, Ui.Hint("Text"), _btnFore));
        AddRow("", _chkCenter);
        AddRow("", _chkRtl);
        AddRow("", _chkDark);
        AddRow("", _chkFullscreen);
        AddRow("Window title", _txtWindowTitle);
        AddRow("Windows auth hosts", _txtAllowlist);
        AddRow("", Ui.Hint("Comma-separated hosts for Kerberos/NTLM single sign-on, e.g. *.corp.local,intranet\nLeave empty to use the Windows Intranet zone. Requires restarting TileView."));
        AddRow("", _chkIgnoreCert);
        AddRow("Config file", new TextBox { Text = configPath, ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle });

        var ok = new Button { Text = "OK", Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
        ok.Click += OnOk;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(buttons, 0, root.RowStyles.Count - 1);
        root.SetColumnSpan(buttons, 2);
        root.RowCount = root.RowStyles.Count;

        Controls.Add(root);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void OnOk(object? sender, EventArgs e)
    {
        var allow = _txtAllowlist.Text.Replace(" ", "").Trim(',');
        if (allow.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(allow, @"^[A-Za-z0-9.*_\-,:\[\]]+$"))
        {
            Ui.Error(this, "The Windows auth host list can only contain host names, wildcards and commas.");
            return;
        }

        _result.Rows = (int)_numRows.Value;
        _result.Columns = (int)_numCols.Value;
        _result.Gap = (int)_numGap.Value;
        _result.HeaderHeight = (int)_numHeaderHeight.Value;
        _result.HeaderFontSize = (float)_numFont.Value;
        _result.HeaderBackColor = Ui.ToHtml(_btnBack.BackColor);
        _result.HeaderForeColor = Ui.ToHtml(_btnFore.BackColor);
        _result.CenterTitles = _chkCenter.Checked;
        _result.RightToLeftTitles = _chkRtl.Checked;
        _result.DarkMode = _chkDark.Checked;
        _result.StartFullscreen = _chkFullscreen.Checked;
        _result.WindowTitle = string.IsNullOrWhiteSpace(_txtWindowTitle.Text) ? "TileView" : _txtWindowTitle.Text.Trim();
        _result.AuthServerAllowlist = allow;
        _result.IgnoreCertificateErrors = _chkIgnoreCert.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }
}
