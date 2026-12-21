using Microsoft.UI.Dispatching;
using Pollux.Core;
using Pollux.Core.Commands;
using Pollux.Core.Places;
using Pollux.Core.Session;
using Pollux.Core.Settings;

namespace Pollux.App.Services;

/// <summary>App-wide state shared by all windows: settings, keybindings, Bookmarks, Recent, session. Lives as long as the process.</summary>
internal sealed class AppServices
{
    private readonly DispatcherQueue _dispatcher;
    private readonly List<FileSystemWatcher> _watchers = [];
    private DispatcherQueueTimer? _reloadDebounce;
    private DispatcherQueueTimer? _saveDebounce;
    private readonly Task<Core.Files.FolderViews> _folderViews;
    private readonly SettingsDocument _settings;

    public AppServices(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        Paths = PolluxPaths.Current();
        Directory.CreateDirectory(Paths.ConfigDirectory);
        Directory.CreateDirectory(Paths.DataDirectory);

        SettingsFile = Path.Combine(Paths.ConfigDirectory, "settings.json");
        KeybindingsFile = Path.Combine(Paths.ConfigDirectory, "keybindings.json");
        BookmarksFile = Path.Combine(Paths.ConfigDirectory, "bookmarks.json");
        RecentFile = Path.Combine(Paths.DataDirectory, "recent.json");
        SessionFile = Path.Combine(Paths.DataDirectory, "session.json");

        _settings = SettingsDocument.Open(SettingsFile);
        Keys = LoadKeybindings();
        Bookmarks = File.Exists(BookmarksFile) ? JsonFile.Load(BookmarksFile, StateJson.Default.BookmarkList) : DefaultBookmarks();
        Recent = JsonFile.Load(RecentFile, StateJson.Default.RecentList);
        Session = JsonFile.Load(SessionFile, StateJson.Default.SessionState);
        Workspaces = new Core.Workspaces.WorkspaceStore(Path.Combine(Paths.ConfigDirectory, "workspaces"));
        var folderViewsFile = Paths.FolderViewsFile;
        _folderViews = Task.Run(() => new Core.Files.FolderViews(folderViewsFile));
        SeedTrustedFolders();
    }

    /// <summary>
    /// First start after the update: Bookmarks that are or contain repositories become Trusted Folders once (ADR 0006),
    /// never an Untrusted Place or a network location. Skipped while settings.json has an error: it would trust them
    /// for this run only and seed again once the file reads.
    /// </summary>
    private void SeedTrustedFolders()
    {
        if (SettingsError is not null) return;
        var bookmarks = Bookmarks.Flat.Select(b => b.Path).ToList();
        _settings.Update(s => Core.Git.TrustedFolderSeeding.RunOnce(s, bookmarks, Core.Origins.Origin.System));
    }

    public PolluxPaths Paths { get; }
    public string SettingsFile { get; }
    public string KeybindingsFile { get; }
    public string BookmarksFile { get; }
    public string RecentFile { get; }
    public string SessionFile { get; }

    public PolluxSettings Settings => _settings.Current;

    /// <summary>Why settings.json could not be read or saved; while it could not be read, changes hold for this run only.</summary>
    public string? SettingsError => _settings.Error;

    public string? KeybindingsError { get; private set; }
    public KeybindingMap Keys { get; private set; }
    public BookmarkList Bookmarks { get; }
    public RecentList Recent { get; }
    public SessionState Session { get; }
    public Core.Workspaces.WorkspaceStore Workspaces { get; }
    public ShellNewService ShellNew { get; } = new();

    /// <summary>The views folders remember (folder-views.json); read in the background at start, saved debounced.</summary>
    public Core.Files.FolderViews FolderViews => _folderViews.Result;

    /// <summary>Raised on the UI thread after a folder's remembered view changed; Panes show the location again if their view changed.</summary>
    public event Action? FolderViewsChanged;

    /// <summary>Changes the remembered views and lets every Pane follow.</summary>
    public void ChangeFolderViews(Action<Core.Files.FolderViews> change)
    {
        change(FolderViews);
        FolderViewsChanged?.Invoke();
    }

    /// <summary>Writes pending folder views now (window closed, exit).</summary>
    public void SaveFolderViews()
    {
        if (_folderViews.IsCompletedSuccessfully) _folderViews.Result.Flush();
    }

    /// <summary>Raised on the UI thread after settings.json or keybindings.json changed.</summary>
    public event Action? SettingsChanged;

    /// <summary>Raised on the UI thread after Bookmarks or Recent changed.</summary>
    public event Action? PlacesChanged;

    public void StartWatching()
    {
        var w = new FileSystemWatcher(Paths.ConfigDirectory)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        w.Changed += OnConfigFileChanged;
        w.Created += OnConfigFileChanged;
        w.Renamed += OnConfigFileChanged;
        _watchers.Add(w);
    }

    private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
    {
        var name = Path.GetFileName(e.FullPath);
        if (name is not ("settings.json" or "keybindings.json"))
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            _reloadDebounce ??= CreateTimer(TimeSpan.FromMilliseconds(150), ReloadConfig);
            _reloadDebounce.Start();
        });
    }

    public void ReloadConfig()
    {
        _settings.Reload();
        Keys = LoadKeybindings();
        SettingsChanged?.Invoke();
    }

    /// <summary>
    /// Changes the settings and saves them (see <see cref="SettingsDocument.Update"/>): <paramref name="change"/> works on
    /// the settings it is given. Every window follows, also when the change could not be saved.
    /// </summary>
    public void UpdateSettings(Action<PolluxSettings> change)
    {
        _settings.Update(change);
        Keys = LoadKeybindings();
        SettingsChanged?.Invoke();
    }

    /// <summary>Settings: Reset all settings. A settings.json Pollux could not read is kept as settings.json.broken.</summary>
    public void ResetSettings()
    {
        _settings.Reset();
        Keys = LoadKeybindings();
        SettingsChanged?.Invoke();
    }

    public void SaveKeybindings(IEnumerable<KeybindingEntry> entries)
    {
        AtomicFile.WriteAllText(KeybindingsFile, KeybindingMap.SerializeUserFile(entries));
        Keys = LoadKeybindings();
        SettingsChanged?.Invoke();
    }

    public List<KeybindingEntry> ReadUserKeybindings()
    {
        try
        {
            return File.Exists(KeybindingsFile) ? KeybindingMap.ParseUserFile(File.ReadAllText(KeybindingsFile)) : [];
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return [];
        }
    }

    private KeybindingMap LoadKeybindings()
    {
        if (!File.Exists(KeybindingsFile))
        {
            AtomicFile.WriteAllText(KeybindingsFile, """
                // Pollux keybindings. Same format as VS Code's keybindings.json:
                //   { "key": "ctrl+n", "command": "tab.new" }     add a binding
                //   { "key": "ctrl+t", "command": "-tab.new" }    remove a default binding
                // All command ids are listed in the Settings page (Keyboard section) and the command palette.
                []
                """);
        }

        try
        {
            var keys = CommandRegistry.Keybindings(Settings.Copilot, ReadUserKeybindingsStrict());
            KeybindingsError = null;
            return keys;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            KeybindingsError = "keybindings.json has an error: " + ex.Message;
            return CommandRegistry.Keybindings(Settings.Copilot, []);
        }
    }

    private List<KeybindingEntry> ReadUserKeybindingsStrict() => KeybindingMap.ParseUserFile(File.ReadAllText(KeybindingsFile));

    public void PlacesUpdated()
    {
        PlacesChanged?.Invoke();
        _saveDebounce ??= CreateTimer(TimeSpan.FromSeconds(1), SavePlaces);
        _saveDebounce.Start();
    }

    public void SavePlaces()
    {
        JsonFile.Save(BookmarksFile, Bookmarks, StateJson.Default.BookmarkList);
        JsonFile.Save(RecentFile, Recent, StateJson.Default.RecentList);
    }

    public void SaveSession() => JsonFile.Save(SessionFile, Session, StateJson.Default.SessionState);

    public void VisitLocation(string path)
    {
        Recent.Visit(path, DateTime.Now, Settings.Recent.MaxItems, Settings.Recent.Exclude);
        PlacesUpdated();
    }

    private static BookmarkList DefaultBookmarks()
    {
        var list = new BookmarkList();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        list.Add(Path.Combine(profile, "Downloads"), "Downloads", "Daily");
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Desktop", "Daily");
        list.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documents", "Daily");
        foreach (var candidate in new[] { Path.Combine(profile, "source", "repos"), Path.Combine(profile, "repos"), @"C:\dev" })
        {
            if (Directory.Exists(candidate))
            {
                list.Add(candidate, Path.GetFileName(candidate), "Code");
                break;
            }
        }

        return list;
    }

    private DispatcherQueueTimer CreateTimer(TimeSpan interval, Action action)
    {
        var t = _dispatcher.CreateTimer();
        t.Interval = interval;
        t.IsRepeating = false;
        t.Tick += (_, _) => action();
        return t;
    }
}
