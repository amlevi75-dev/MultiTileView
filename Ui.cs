namespace TileView;

internal static class Ui
{
    public static readonly Color DarkBack = Color.FromArgb(30, 30, 30);
    public static readonly Color LightBack = Color.FromArgb(240, 240, 240);
    public static readonly Color DefaultHeaderBack = Color.FromArgb(45, 45, 48);

    /// <summary>The application icon (embedded resource), shared by all windows. Null if it can't be loaded.</summary>
    public static readonly Icon? AppIcon = LoadAppIcon();

    private static Icon? LoadAppIcon()
    {
        try
        {
            using var stream = typeof(Ui).Assembly.GetManifestResourceStream("TileView.app.ico");
            return stream == null ? null : new Icon(stream);
        }
        catch
        {
            return null;
        }
    }

    public static Color ParseColor(string? html, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(html)) return fallback;
        try { return ColorTranslator.FromHtml(html); }
        catch { return fallback; }
    }

    public static string ToHtml(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>A flat button that shows a color and opens a color picker on click.</summary>
    public static Button ColorButton(Color initial)
    {
        var b = new Button
        {
            Width = 70,
            Height = 24,
            FlatStyle = FlatStyle.Flat,
            BackColor = initial,
            Text = "",
            Margin = new Padding(3, 3, 12, 3)
        };
        b.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = b.BackColor, FullOpen = true };
            if (dlg.ShowDialog(b.FindForm()) == DialogResult.OK) b.BackColor = dlg.Color;
        };
        return b;
    }

    public static NumericUpDown Num(int min, int max, int value)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, Width = 70, Margin = new Padding(3, 3, 12, 3) };
        n.Value = Math.Clamp(value, min, max);
        return n;
    }

    public static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 7, 3, 3)
    };

    public static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(0, 7, 3, 3)
    };

    public static FlowLayoutPanel Flow(params Control[] controls)
    {
        var f = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = Padding.Empty,
            Dock = DockStyle.Fill
        };
        f.Controls.AddRange(controls);
        return f;
    }

    /// <summary>Accepts "server/page", "http://...", "https://...", "file://..." or "C:\path\file.html".</summary>
    public static bool TryNormalizeUrl(string input, out string url)
    {
        url = input.Trim();
        if (url.Length == 0) return false;

        if (url.Length > 2 && url[1] == ':' && (url[2] == '\\' || url[2] == '/'))
        {
            try { url = new Uri(url).AbsoluteUri; return true; } catch { return false; }
        }

        if (!url.Contains("://") && !url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url;

        return Uri.TryCreate(url, UriKind.Absolute, out var u) &&
               u.Scheme is "http" or "https" or "file" or "about";
    }

    public static void Error(IWin32Window owner, string message) =>
        MessageBox.Show(owner, message, "TileView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
