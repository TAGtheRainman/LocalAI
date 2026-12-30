using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace LocalAI.App;

public partial class LogsWindow : Window
{
    private readonly string _baseUrl;

    public LogsWindow(string baseUrl)
    {
        InitializeComponent();
        _baseUrl = baseUrl;
        Loaded += LogsWindow_Loaded;
    }

    private async void LogsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var userDataFolder = Path.Combine(AppContext.BaseDirectory, "data", "webview2");
        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await LogsWebView.EnsureCoreWebView2Async(env);
        LogsWebView.Source = new Uri($"{_baseUrl}/?view=logs");
    }
}
