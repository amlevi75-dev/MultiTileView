using System.Text.Encodings.Web;
using System.Text.Json;

namespace TileView;

/// <summary>Whole-app settings plus the tile layout. Persisted as JSON automatically.</summary>
public sealed class AppConfig
{
    public int Rows { get; set; } = 2;
    public int Columns { get; set; } = 2;
    public int Gap { get; set; } = 4;
    public int HeaderHeight { get; set; } = 28;
    public float HeaderFontSize { get; set; } = 10f;
    public bool CenterTitles { get; set; }
    public bool RightToLeftTitles { get; set; }
    public bool DarkMode { get; set; } = true;
    public bool StartFullscreen { get; set; }
    /// <summary>The one tile allowed to play sound (solo audio). Null = all tiles muted.</summary>
    public string? AudioTileId { get; set; }
    public string WindowTitle { get; set; } = "TileView";
    public string HeaderBackColor { get; set; } = "#2D2D30";
    public string HeaderForeColor { get; set; } = "#FFFFFF";

    /// <summary>Hosts allowed for Windows integrated auth (Kerberos/NTLM), e.g. "*.corp.local,intranet".</summary>
    public string AuthServerAllowlist { get; set; } = "";
    public bool IgnoreCertificateErrors { get; set; }

    public WindowPlacement? Window { get; set; }
    public List<TileConfig> Tiles { get; set; } = new();

    public void CopySettingsFrom(AppConfig o)
    {
        Rows = o.Rows; Columns = o.Columns; Gap = o.Gap;
        HeaderHeight = o.HeaderHeight; HeaderFontSize = o.HeaderFontSize;
        CenterTitles = o.CenterTitles; RightToLeftTitles = o.RightToLeftTitles;
        DarkMode = o.DarkMode; StartFullscreen = o.StartFullscreen;
        WindowTitle = o.WindowTitle;
        HeaderBackColor = o.HeaderBackColor; HeaderForeColor = o.HeaderForeColor;
        AuthServerAllowlist = o.AuthServerAllowlist;
        IgnoreCertificateErrors = o.IgnoreCertificateErrors;
    }

    public AppConfig Clone() => JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, ConfigStore.JsonOptions), ConfigStore.JsonOptions)!;
}

public sealed class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

public sealed class TileConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public bool ShowTitle { get; set; } = true;

    /// <summary>Null = use the global header colors.</summary>
    public string? HeaderBackColor { get; set; }
    public string? HeaderForeColor { get; set; }

    /// <summary>One or more pages. With more than one, the tile rotates between them.</summary>
    public List<TilePage> Pages { get; set; } = new();
    public int RotationSeconds { get; set; } = 30;
    public int RefreshSeconds { get; set; }
    /// <summary>Reload the tile if its main video stops advancing for this many seconds (0 = off).</summary>
    public int FreezeReloadSeconds { get; set; } = 30;

    /// <summary>
    /// FitWidth = scale the page so a PageWidth-wide desktop layout fits the tile width (no horizontal scroll).
    /// FitPage  = scale so the whole page (width and height) fits in the tile (no scrolling at all).
    /// Manual   = use Zoom.
    /// </summary>
    public string ScaleMode { get; set; } = ScaleModes.FitWidth;
    /// <summary>The screen width (CSS px) the page is laid out for before being scaled into the tile.</summary>
    public int PageWidth { get; set; } = 1280;
    public bool HideScrollbars { get; set; } = true;
    public double Zoom { get; set; } = 1.0;

    // Zero-based grid position and span
    public int Row { get; set; }
    public int Column { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColumnSpan { get; set; } = 1;

    public TileConfig Clone() => JsonSerializer.Deserialize<TileConfig>(JsonSerializer.Serialize(this, ConfigStore.JsonOptions), ConfigStore.JsonOptions)!;

    public bool Overlaps(TileConfig o) =>
        Row < o.Row + o.RowSpan && o.Row < Row + RowSpan &&
        Column < o.Column + o.ColumnSpan && o.Column < Column + ColumnSpan;
}

public static class ScaleModes
{
    public const string FitWidth = "FitWidth";
    public const string FitPage = "FitPage";
    public const string Manual = "Manual";
    public static readonly string[] All = { FitWidth, FitPage, Manual };
}

public sealed class TilePage
{
    public string Url { get; set; } = "";
    /// <summary>Optional; shown in the title bar while this page is displayed.</summary>
    public string? Title { get; set; }
    /// <summary>Optional CSS selector: show only this element of the page, stretched over the tile.</summary>
    public string? FocusSelector { get; set; }
}

/// <summary>Loads/saves the config file and decides where files live.</summary>
public sealed class ConfigStore
{
    public const int MaxGrid = 10;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // keep Hebrew readable in the file
    };

    public string ConfigPath { get; }
    public string UserDataFolder { get; }

    public ConfigStore(string? explicitPath)
    {
        var appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TileView");
        var portable = Path.Combine(AppContext.BaseDirectory, "tileview.json");

        if (!string.IsNullOrWhiteSpace(explicitPath)) ConfigPath = Path.GetFullPath(explicitPath);
        else if (File.Exists(portable)) ConfigPath = portable;
        else ConfigPath = Path.Combine(appData, "config.json");

        // Browser profile (cookies, logins) - shared by all tiles and instances
        UserDataFolder = Path.Combine(appData, "WebView2Data");
    }

    public AppConfig Load(out string? error)
    {
        error = null;
        if (!File.Exists(ConfigPath)) return new AppConfig();
        try
        {
            return ReadFile(ConfigPath);
        }
        catch (Exception ex)
        {
            try { File.Copy(ConfigPath, ConfigPath + ".broken", true); } catch { /* best effort */ }
            error = $"Could not read the configuration file:\n{ConfigPath}\n\n{ex.Message}\n\nA copy was saved as .broken and an empty layout was started.";
            return new AppConfig();
        }
    }

    public void Save(AppConfig cfg) => WriteFile(ConfigPath, cfg);

    public static AppConfig ReadFile(string path)
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOptions)
                  ?? throw new InvalidDataException("The file is empty.");
        Normalize(cfg);
        return cfg;
    }

    public static void WriteFile(string path, AppConfig cfg)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, JsonOptions));
        File.Move(tmp, path, overwrite: true); // atomic-ish replace, never leaves a half-written file
    }

    public static void Normalize(AppConfig c)
    {
        c.Tiles ??= new List<TileConfig>();
        c.WindowTitle ??= "TileView";
        c.AuthServerAllowlist ??= "";
        c.HeaderBackColor ??= "#2D2D30";
        c.HeaderForeColor ??= "#FFFFFF";
        c.Gap = Math.Clamp(c.Gap, 0, 40);
        c.HeaderHeight = Math.Clamp(c.HeaderHeight, 16, 80);
        c.HeaderFontSize = Math.Clamp(c.HeaderFontSize, 6f, 36f);

        foreach (var t in c.Tiles)
        {
            if (string.IsNullOrWhiteSpace(t.Id)) t.Id = Guid.NewGuid().ToString("N");
            t.Title ??= "";
            t.Pages ??= new List<TilePage>();
            t.Pages.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Url));
            t.Row = Math.Clamp(t.Row, 0, MaxGrid - 1);
            t.Column = Math.Clamp(t.Column, 0, MaxGrid - 1);
            t.RowSpan = Math.Clamp(t.RowSpan, 1, MaxGrid - t.Row);
            t.ColumnSpan = Math.Clamp(t.ColumnSpan, 1, MaxGrid - t.Column);
            t.Zoom = Math.Clamp(t.Zoom <= 0 ? 1.0 : t.Zoom, 0.25, 5.0);
            if (!ScaleModes.All.Contains(t.ScaleMode)) t.ScaleMode = ScaleModes.FitWidth;
            t.PageWidth = Math.Clamp(t.PageWidth <= 0 ? 1280 : t.PageWidth, 320, 7680);
            t.RotationSeconds = Math.Max(0, t.RotationSeconds);
            t.RefreshSeconds = Math.Max(0, t.RefreshSeconds);
            t.FreezeReloadSeconds = Math.Clamp(t.FreezeReloadSeconds, 0, 3600);
        }

        if (c.AudioTileId != null && !c.Tiles.Any(t => t.Id == c.AudioTileId)) c.AudioTileId = null;

        // Grow the grid so every tile fits
        int needRows = c.Tiles.Count == 0 ? 1 : c.Tiles.Max(t => t.Row + t.RowSpan);
        int needCols = c.Tiles.Count == 0 ? 1 : c.Tiles.Max(t => t.Column + t.ColumnSpan);
        c.Rows = Math.Clamp(Math.Max(c.Rows, needRows), 1, MaxGrid);
        c.Columns = Math.Clamp(Math.Max(c.Columns, needCols), 1, MaxGrid);
    }
}
