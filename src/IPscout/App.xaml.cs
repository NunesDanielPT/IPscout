using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using IPscout.Core.Net;
using IPscout.Core.Util;
using Microsoft.Win32;

namespace IPscout;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static OuiDb Oui { get; set; } = OuiDb.Empty;
    public static string LogPath => Path.Combine(AppSettings.Folder, "ipscout.log");
    public static string OuiUserPath => Path.Combine(AppSettings.Folder, "oui.csv.gz");
    /// <summary>Modo de demonstração (dados fictícios, não mexe na rede). Usado para as capturas de ecrã do build.</summary>
    public static bool Demo { get; private set; }
    public static bool TutorialShown { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Um erro inesperado nunca deve fechar a app a meio de um evento: regista e continua.
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log("FATAL", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log("TASK", a.Exception); a.SetObserved(); };
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Demo = e.Args.Contains("--demo") || e.Args.Contains("--screenshots");
        bool firstRun = !File.Exists(AppSettings.FilePath);
        Settings = Demo ? new AppSettings { ShowTutorialOnStartup = false, CheckUpdatesOnStartup = false } : AppSettings.Load();
        if (firstRun && !Demo) Settings.Language = InstallerLanguage() ?? Settings.Language;
        var langArg = e.Args.FirstOrDefault(a => a.StartsWith("--lang="));
        if (langArg is not null) Settings.Language = langArg[7..];
        Loc.Language = Settings.Language == "en" ? "en" : "pt";
        LoadOui();

        base.OnStartup(e);

        var shotsIdx = Array.IndexOf(e.Args, "--screenshots");
        if (shotsIdx >= 0)
        {
            var outDir = e.Args.Length > shotsIdx + 1 ? e.Args[shotsIdx + 1] : "screenshots";
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.InvokeAsync(async () =>
            {
                int code = 0;
                try { await Screenshots.Run(outDir); }
                catch (Exception ex) { Log("SCREENSHOTS", ex); code = 1; }
                Shutdown(code);
            });
            return;
        }

        OpenMain();
    }

    public static void OpenMain(MainWindow? replacing = null)
    {
        var win = new MainWindow();
        Current.MainWindow = win;
        win.Show();
        if (replacing is not null) { replacing.SkipExitChecks = true; replacing.Close(); }
    }

    /// <summary>Lista de fabricantes: a descarregada nas Definições (mais recente) ou a que vem com a app.</summary>
    public static void LoadOui()
    {
        try
        {
            if (File.Exists(OuiUserPath))
            {
                using var f = File.OpenRead(OuiUserPath);
                Oui = OuiDb.FromGzip(f);
                if (Oui.Count > 0) return;
            }
        }
        catch (Exception ex) { Log("OUI USER", ex); }
        try
        {
            using var s = typeof(App).Assembly.GetManifestResourceStream("IPscout.oui.csv.gz");
            if (s is not null) Oui = OuiDb.FromGzip(s);
        }
        catch (Exception ex) { Log("OUI", ex); }
    }

    /// <summary>O instalador guarda o idioma escolhido (pt/en) no registo.</summary>
    private static string? InstallerLanguage()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\IPscout");
            var v = k?.GetValue("InstallLanguage") as string;
            return v is "pt" or "en" ? v : null;
        }
        catch { return null; }
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log("UI", e.Exception);
        e.Handled = true;
        try
        {
            if (MainWindow is MainWindow mw) mw.ShowStatus("⚠ " + e.Exception.GetBaseException().Message);
        }
        catch { }
    }

    private static readonly object LogLock = new();

    public static void Log(string where, Exception? ex)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(AppSettings.Folder);
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 2_000_000) fi.Delete();
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {ex}\n");
            }
        }
        catch { }
    }
}
