namespace TileView;

internal static class Program
{
    /// <summary>
    /// Usage:
    ///   TileView.exe                      -> uses tileview.json next to the exe if present,
    ///                                        otherwise %LocalAppData%\TileView\config.json
    ///   TileView.exe --config wall2.json  -> uses that file (run one instance per screen)
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        // Must happen before any window exists. WebView2 needs the host to be per-monitor DPI aware,
        // otherwise pages render in a fraction of the tile on scaled displays (125%, 150%...).
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();

        string? configPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if ((args[i] == "--config" || args[i] == "-c") && i + 1 < args.Length)
                configPath = args[++i];
        }

        Application.Run(new MainForm(new ConfigStore(configPath)));
    }
}
