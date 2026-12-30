using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using LocalAI.App.Platform;
using LocalAI.App.Server;
using LocalAI.Core.Services;
using WinForms = System.Windows.Forms;
using WpfApp = System.Windows.Application;

namespace LocalAI.App;

public partial class App : WpfApp
{
    private LocalApiHost? _apiHost;
    private LlamaServerSupervisor? _supervisor;
    private SettingsService? _settingsService;
    private WinForms.NotifyIcon? _trayIcon;
    private MainWindow? _mainWindow;
    private bool _isExplicitExit;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var baseDir = AppContext.BaseDirectory;
        var dataDir = Path.Combine(baseDir, "data");
        var modelsDir = Path.Combine(baseDir, "models");
        var toolsDir = Path.Combine(baseDir, "tools");
        var uiDir = Path.Combine(baseDir, "ui");

        var logsDir = Path.Combine(dataDir, "logs");

        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "0.4.1";

        var logs = new LogRingBuffer(2000, logsDir);
        logs.Step("app", $"LocalAI v{version} starting", $"Portable root: {baseDir}");

        _settingsService = new SettingsService(dataDir, modelsDir, version);
        var currentSettings = _settingsService.Get();
        var hardwareProbe = new WindowsHardwareProbe(currentSettings.ModelsDirectory, logs);
        var resourceMonitor = new WindowsResourceMonitor();
        var catalog = new CuratedCatalogService();
        var secrets = new DpapiSecretStore(dataDir);
        _supervisor = new LlamaServerSupervisor(toolsDir, logs);
        var downloader = new ModelDownloadService(logs);
        var runtimeManager = new RuntimeManagerService(toolsDir, logs);
        var uiTelemetry = new UiTelemetryLogger(logsDir);
        var footprintSampler = new ProcessFootprintSampler();

        _apiHost = new LocalApiHost(
            uiDirectory: uiDir,
            toolsDirectory: toolsDir,
            appVersion: version,
            settings: _settingsService,
            hardwareProbe: hardwareProbe,
            resourceMonitor: resourceMonitor,
            catalog: catalog,
            supervisor: _supervisor,
            downloader: downloader,
            runtimeManager: runtimeManager,
            uiTelemetry: uiTelemetry,
            footprintSampler: footprintSampler,
            logs: logs,
            secrets: secrets);

        await _apiHost.StartAsync();
        logs.Step("api", $"Local API host listening on {_apiHost.BaseUrl}");

        InitializeTrayIcon();

        _mainWindow = new MainWindow(_apiHost.BaseUrl, _settingsService, RequestQuit);
        _mainWindow.Show();
    }

    private void InitializeTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open LocalAI", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Open Engine Logs", null, (_, _) =>
        {
            if (_apiHost is not null)
            {
                var logsWin = new LogsWindow(_apiHost.BaseUrl);
                logsWin.Show();
            }
        });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quit LocalAI", null, (_, _) => RequestQuit());

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "LocalAI",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    public bool IsExplicitExit => _isExplicitExit;

    public async void RequestQuit()
    {
        _isExplicitExit = true;
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        if (_supervisor is not null)
        {
            await _supervisor.DisposeAsync();
        }
        if (_apiHost is not null)
        {
            await _apiHost.DisposeAsync();
        }

        Shutdown();
    }
}
