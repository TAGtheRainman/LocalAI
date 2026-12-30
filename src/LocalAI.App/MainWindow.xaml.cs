using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using LocalAI.Core.Services;
using Microsoft.Web.WebView2.Core;
using WinForms = System.Windows.Forms;
using WpfMessageBox = System.Windows.MessageBox;

namespace LocalAI.App;

public partial class MainWindow : Window
{
    private readonly string _baseUrl;
    private readonly SettingsService _settingsService;
    private readonly Action _requestQuit;

    public MainWindow(string baseUrl, SettingsService settingsService, Action requestQuit)
    {
        InitializeComponent();
        _baseUrl = baseUrl;
        _settingsService = settingsService;
        _requestQuit = requestQuit;

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var userDataFolder = Path.Combine(AppContext.BaseDirectory, "data", "webview2");
        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await WebView.EnsureCoreWebView2Async(env);
        WebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
        WebView.Source = new Uri(_baseUrl);
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (!doc.RootElement.TryGetProperty("action", out var actionProp)) return;
            var action = actionProp.GetString();

            if (action == "popout-logs")
            {
                var logsWin = new LogsWindow(_baseUrl);
                logsWin.Show();
            }
            else if (action == "open-logs-folder")
            {
                var logsDir = Path.Combine(AppContext.BaseDirectory, "data", "logs");
                Directory.CreateDirectory(logsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", logsDir) { UseShellExecute = true });
            }
            else if (action == "browse-models-dir")
            {
                using var dialog = new WinForms.FolderBrowserDialog
                {
                    Description = "Select folder for local GGUF models",
                    UseDescriptionForTitle = true,
                    SelectedPath = _settingsService.Get().ModelsDirectory
                };
                if (dialog.ShowDialog() == WinForms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
                {
                    _settingsService.Update(s => s.ModelsDirectory = dialog.SelectedPath);
                    WebView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    {
                        type = "models-dir-updated",
                        path = dialog.SelectedPath
                    }));
                }
            }
        }
        catch
        {
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (System.Windows.Application.Current is App { IsExplicitExit: true })
        {
            return;
        }

        var settings = _settingsService.Get();
        var behavior = settings.CloseBehavior;

        if (string.Equals(behavior, "ask", StringComparison.OrdinalIgnoreCase))
        {
            var result = WpfMessageBox.Show(
                this,
                "Minimize LocalAI to the system tray instead of quitting?\n\n(You can change this anytime in Settings.)",
                "Close LocalAI",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }

            behavior = result == MessageBoxResult.Yes ? "tray" : "quit";
            _settingsService.Update(s => s.CloseBehavior = behavior);
        }

        if (string.Equals(behavior, "tray", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            Hide();
            return;
        }

        e.Cancel = true;
        _requestQuit();
    }
}
