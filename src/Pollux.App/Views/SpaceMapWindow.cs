using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Pollux.App.Services;
using Pollux.Core.Files;
using Pollux.Core.Space;
using Windows.ApplicationModel.DataTransfer;

namespace Pollux.App.Views;

/// <summary>
/// The Space Map: scans a folder (<see cref="SpaceScan"/>) and shows what takes its space as nested blocks
/// (space.html). The page names items only by id; every path the window acts on comes from its own scan. Created on
/// first use and kept hidden between uses; hiding cancels a running scan and drops the tree.
/// </summary>
internal sealed partial class SpaceMapWindow : Window
{
    private static SpaceMapWindow? _instance;

    private readonly App _app;
    private readonly Grid _root = new();
    private readonly WebView2 _web = new();
    private readonly DispatcherQueueTimer _progressTimer;
    private CoreWebView2? _core;
    private bool _ready;
    private string? _folder;
    private SpaceScan? _scan;
    private SpaceScanProgress? _progress;
    private CancellationTokenSource? _cancel;
    private int _generation;

    private SpaceMapWindow(App app)
    {
        _app = app;
        Title = "Space Map";
        SystemBackdrop = new MicaBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "pollux.ico"));
        var scale = Interop.Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1200 * scale), (int)(800 * scale)));
        _root.Children.Add(_web);
        Content = _root;
        _progressTimer = DispatcherQueue.CreateTimer();
        _progressTimer.Interval = TimeSpan.FromMilliseconds(250);
        _progressTimer.Tick += (_, _) => PostProgress();
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
        };
        _app.Services.SettingsChanged += PostTheme;
        Closed += (_, _) => _app.Services.SettingsChanged -= PostTheme;
        _ = InitWebAsync();
    }

    /// <summary>Opens the Space Map of <paramref name="folder"/> and starts scanning it.</summary>
    public static void Show(App app, string folder)
    {
        _instance ??= new SpaceMapWindow(app);
        _instance.Open(folder);
    }

    public static void Shutdown()
    {
        _instance?._cancel?.Cancel();
        _instance?.Close();
        _instance = null;
    }

    private void Open(string folder)
    {
        _folder = folder;
        _root.RequestedTheme = Theme.Current;
        Title = "Space Map – " + folder;
        AppWindow.Show(true);
        Activate();
        StartScan();
    }

    private void Hide()
    {
        AppWindow.Hide();
        _cancel?.Cancel();
        _generation++;
        _progressTimer.Stop();
        _scan = null;
        _progress = null;
    }

    // ---------------- scanning ----------------

    private void StartScan()
    {
        if (!_ready || _folder is not { } folder) return;
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        var generation = ++_generation;
        var progress = new SpaceScanProgress();
        _progress = progress;
        _scan = null;
        PostTheme();
        Post(WebHost.Json(("type", "scanning"), ("path", folder)));
        _progressTimer.Start();
        _ = ScanAsync(folder, progress, generation, token);
    }

    private async Task ScanAsync(string folder, SpaceScanProgress progress, int generation, CancellationToken token)
    {
        try
        {
            // Scanning and writing the message both take a while on a large drive: neither runs on the UI thread.
            var (scan, message) = await Task.Run(() =>
            {
                var s = SpaceScan.Run(folder, progress, Interop.FileIdFolderReader.Instance, token);
                return (s, SpaceMapJson.Message("tree", s, s.Root));
            }, token);
            if (generation != _generation) return;
            _scan = scan;
            Post(message);
        }
        catch (OperationCanceledException)
        {
            if (generation == _generation) Post(WebHost.Json(("type", "cancelled")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            if (generation == _generation) Post(WebHost.Json(("type", "failed"), ("text", ex.Message)));
            CrashLog.Write(ex);
        }
        finally
        {
            if (generation == _generation) _progressTimer.Stop();
        }
    }

    private void PostProgress()
    {
        if (_progress is not { } p) return;
        Post(WebHost.Json(("type", "progress"), ("files", (double)p.Files), ("bytes", (double)p.Bytes), ("folder", p.Folder)));
    }

    /// <summary>Sends the folder <paramref name="node"/> in detail, with a full budget of its own, for a zoom into it.</summary>
    private async Task SendDetailAsync(SpaceNode node)
    {
        var scan = _scan;
        if (scan is null || !node.IsFolder) return;
        var generation = _generation;
        var message = await Task.Run(() => SpaceMapJson.Message("subtree", scan, node));
        if (generation == _generation && ReferenceEquals(scan, _scan)) Post(message);
    }

    // ---------------- web ----------------

    private async Task InitWebAsync()
    {
        try
        {
            _core = await WebHost.InitializeAsync(_web, "space.html", WebViewKind.SpaceMap);
            _core.WebMessageReceived += Core_WebMessageReceived;
            _core.NavigationCompleted += (_, e) => { if (!e.IsSuccess) CrashLog.Write(new InvalidOperationException($"space.html navigation failed: {e.WebErrorStatus} {e.HttpStatusCode}")); };
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    private void Core_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        // Only space.html, parsed defensively (S-16). Items come back as ids into this window's own scan.
        var message = WebHost.Receive(args, WebViewKind.SpaceMap);
        if (message is null) return;
        switch (message.Type)
        {
            case "ready":
                _ready = true;
                StartScan();
                break;
            case "cancel":
                _cancel?.Cancel();
                break;
            case "rescan":
                StartScan();
                break;
            case "close":
                Hide();
                break;
            case "detail" when NodeOf(message) is { } folder:
                _ = SendDetailAsync(folder);
                break;
            case "reveal" when PathOf(message) is { } path:
                Reveal(path);
                break;
            case "open" when NodeOf(message) is { } node && _scan is { } scan:
                OpenItem(scan.PathOf(node), node.IsFolder);
                break;
            case "copyPath" when PathOf(message) is { } copied:
                CopyPath(copied);
                break;
            case "error":
                CrashLog.Write(new InvalidOperationException("space.html: " + message.Text("message")));
                break;
        }
    }

    private SpaceNode? NodeOf(WebMessage message) =>
        _scan is { } scan && message.Index("id", scan.Count) is { } id ? scan.Node(id) : null;

    private string? PathOf(WebMessage message) => NodeOf(message) is { } node ? _scan!.PathOf(node) : null;

    // ---------------- actions ----------------

    /// <summary>The Pollux window the actions go to: the last active one while it is shown, else a new one.</summary>
    private MainWindow? TargetWindow() => _app.LastActive is { IsHidden: false } window ? window : null;

    private void Reveal(string path)
    {
        if (TargetWindow() is { } window)
        {
            window.Reveal(path);
            window.Activate();
        }
        else _app.OpenNewWindow(path);
    }

    private void OpenItem(string path, bool isFolder)
    {
        if (!isFolder)
        {
            Shell.Open(path);
            return;
        }

        if (TargetWindow() is { } window)
        {
            window.Navigate(path);
            window.Activate();
        }
        else _app.OpenNewWindow(path);
    }

    private void CopyPath(string path)
    {
        var data = new DataPackage();
        data.SetText(path);
        Clipboard.SetContent(data);
        Clipboard.Flush();
        Post(WebHost.Json(("type", "status"), ("text", "Copied: " + path)));
    }

    private void PostTheme()
    {
        _root.RequestedTheme = Theme.Current;
        var a = Theme.Accent;
        Post(WebHost.Json(("type", "theme"), ("dark", Theme.Current == ElementTheme.Dark), ("accent", $"#{a.R:X2}{a.G:X2}{a.B:X2}")));
    }

    private void Post(string json)
    {
        if (_ready) _core?.PostWebMessageAsString(json);
    }
}
