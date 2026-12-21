using System.Collections.ObjectModel;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pollux.App.Services;
using Pollux.App.ViewModels;
using Pollux.Core.Compare;
using Pollux.Core.Files;
using Pollux.Core.Git;
using Pollux.Core.Navigation;
using Pollux.Core.Session;
using Pollux.Core.Settings;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Pollux.App.Views;

/// <summary>One Pane: its Tabs, path bar, Filter and file list (or Home).</summary>
public sealed partial class PaneView : UserControl
{
    private readonly PaneTabs _tabs;
    private static (PaneView Source, int Tab)? _draggedTab;
    private IPaneHost _host = null!;
    private CancellationTokenSource? _loadCts;
    private List<FileEntry> _entries = [];
    private CancellationTokenSource? _sizesCts;
    private Dictionary<string, long> _folderSizes = new(StringComparer.OrdinalIgnoreCase);
    private string? _sizesLocation;
    private bool _sizesWanted;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _sizesTimer;
    private List<FileItem> _visible = [];
    private FileSystemWatcher? _watcher;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _reloadTimer;
    private readonly TypeAheadMatcher _typeAhead = new();
    private bool _isActive;
    private string? _error;
    private FolderGit? _git;
    /// <summary>The git gate's last verdict and the location it was made for.</summary>
    private (string Location, GitGateResult Result)? _gitVerdict;
    private ViewMode _shownMode = ViewMode.Details;
    private FolderComparison? _comparison;
    private CompareSide _compareSide;

    public PaneView()
    {
        _tabs = new PaneTabs(NewTabLocation);
        InitializeComponent();
        InitializeColumns();
        // Mouse back/forward buttons, like Explorer. handledEventsToo: the ListView swallows presses on items.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnXButtonPressed), handledEventsToo: true);
        foreach (var list in (ListView[])[DetailsList, TilesList, IconsList]) _ = new MarqueeSelection(list, MarqueeLayer, () => _host.OnPaneActivated(this));
    }

    private void OnXButtonPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed) Back();
        else if (props.IsXButton2Pressed) Forward();
        else if (props.IsMiddleButtonPressed)
        {
            // Like a browser's background tab: the folder opens next to the current Tab, which stays shown.
            if (MiddleClickFolder(e.OriginalSource as DependencyObject) is not { } folder) return;
            NewTab(folder, activate: false);
            e.Handled = true;
            return;
        }
        else
        {
            // Primary presses only (touch and pen report as left): right-click has List_RightTapped, and a queued
            // FocusList would select the first row before a background context menu opens.
            if (props.IsLeftButtonPressed) ActivateOnPress(e.OriginalSource as DependencyObject);
            return;
        }
        _host.OnPaneActivated(this);
        e.Handled = true;
    }

    /// <summary>
    /// Any press inside an inactive pane activates it — including empty list space, the header or the home view,
    /// which never take focus themselves. Presses on rows, buttons or text boxes focus their own target, so only
    /// the "dead" areas move keyboard focus to the list. The tab strip is left to its Tapped handler: rebuilding it
    /// on press would remove the tab being dragged.
    /// </summary>
    private void ActivateOnPress(DependencyObject? source)
    {
        if (_isActive) return;
        var focusList = true;
        for (var d = source; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
        {
            if (d == TabStrip) return;
            if (d is ListViewItem or TextBox or Microsoft.UI.Xaml.Controls.Primitives.ButtonBase or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar) focusList = false;
        }
        _host.OnPaneActivated(this);
        if (focusList) FocusListSoon();
    }

    internal int Index { get; set; }
    internal TabModel Tab => _tabs.Active;
    internal IReadOnlyList<TabModel> Tabs => _tabs.Tabs;
    internal int ActiveTabIndex => _tabs.ActiveIndex;

    /// <summary>This Pane's Tabs; change them through EditTabs so the Pane shows the result.</summary>
    internal PaneTabs PaneTabs => _tabs;

    /// <summary>The folder shown, or null on Home and in the Recycle Bin.</summary>
    internal string? Folder => Tab.Folder;

    internal IReadOnlyList<FileItem> VisibleItems => _visible;
    internal int TotalCount => _entries.Count;

    internal IReadOnlyList<FileItem> SelectedItems => List.SelectedItems.OfType<FileItem>().ToList();

    internal IReadOnlyList<string> SelectedPaths => SelectedItems.Select(i => i.Path).ToList();

    internal bool IsFilterFocused => ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), FilterBox);
    internal bool IsListFocused => FocusManager.GetFocusedElement(XamlRoot) is ListViewItem or ListView;

    private PolluxSettings Settings => _host.Services.Settings;

    internal void Initialize(IPaneHost host, PaneSession session)
    {
        _host = host;
        ApplyColumnSettings();
        PropertyColumns.UseDateFormat(Settings.Files.DateFormat);
        _appliedSettings = SettingsStore.WithoutColumns(Settings);
        _tabs.Load(session);
        RenderTabs();
        _ = ShowCurrentAsync();
    }

    /// <summary>Replaces all Tabs (used when switching Workspaces).</summary>
    internal void LoadSession(PaneSession session) => EditTabs(t => t.Load(session));

    /// <summary>Stops background work when the window closes for good.</summary>
    internal void Shutdown()
    {
        _loadCts?.Cancel();
        _searchCts?.Cancel();
        _sizesCts?.Cancel();
        _propertiesCts.Cancel();
        _sizesTimer?.Stop();
        _reloadTimer?.Stop();
        StopWatching();
    }

    internal PaneSession ToSession() => _tabs.ToSession();

    internal bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            Card.BorderBrush = Res(value ? "PolluxAccentBrush" : "PolluxLineBrush");
            Card.BorderThickness = new Thickness(1);
            RenderTabs();
        }
    }

    internal void FocusList()
    {
        // Focusing an element of a hidden window activates it and takes the activation from Pollux's visible windows
        // (e.g. the Clipboard Stack opened on a cold start).
        if (_host.IsHidden) return;
        if (Tab.IsHome)
        {
            HomeHost.Focus(FocusState.Programmatic);
            return;
        }

        if (List.SelectedIndex < 0 && _visible.Count > 0) List.SelectedIndex = 0;
        var container = List.SelectedIndex >= 0 ? List.ContainerFromIndex(List.SelectedIndex) as ListViewItem : null;
        // Programmatic, not Keyboard: the focus frame then only shows when the last input came from the keyboard,
        // so clicking into a Pane does not flash it around the selected row.
        if (container is not null) container.Focus(FocusState.Programmatic);
        else if (_visible.Count > 0) List.Focus(FocusState.Programmatic);
        else
        {
            // An empty ListView holding the keyboard focus makes Windows activate this window again whenever it is
            // deactivated, so a Snap overlay opened over it closed at once (#65). The Pane takes the focus instead;
            // MainWindow.BuildContext counts it as the list.
            IsTabStop = true;
            Focus(FocusState.Programmatic);
        }
    }

    // ---------------- tabs ----------------

    /// <summary>
    /// Changes the Tabs of one or more Panes and shows the outcome: the shown Tabs remember their selection first,
    /// then every Pane redraws its tab strip and lists its active Tab again if that changed (or <paramref name="reload"/>).
    /// </summary>
    internal static void EditTabs(IReadOnlyList<PaneView> panes, Action change, bool reload = false)
    {
        var shown = new TabModel[panes.Count];
        for (var i = 0; i < panes.Count; i++)
        {
            panes[i].RememberSelection();
            shown[i] = panes[i].Tab;
        }

        change();
        for (var i = 0; i < panes.Count; i++)
        {
            panes[i].RenderTabs();
            if (reload || panes[i].Tab != shown[i]) _ = panes[i].ShowCurrentAsync();
        }
    }

    internal void EditTabs(Action<PaneTabs> change, bool reload = false) => EditTabs([this], () => change(_tabs), reload);

    /// <summary>Removes a Tab and returns its location (for moving it elsewhere).</summary>
    internal string DetachTab(int index)
    {
        var location = "";
        EditTabs(t => location = t.Detach(index), reload: true);
        return location;
    }

    internal void NewTab(string? location = null, bool activate = true) => EditTabs(t => t.New(location, activate));

    internal void CloseTab(int index) => EditTabs(t => t.Close(index), reload: index >= 0 && index < _tabs.Tabs.Count);

    internal void ReopenClosedTab() => EditTabs(t => t.ReopenClosed());

    internal void NextTab(int delta) => EditTabs(t => t.Next(delta));

    internal void SwitchTo(int index) => EditTabs(t => t.SwitchTo(index));

    private string NewTabLocation()
    {
        var l = _host?.Services.Settings.Tabs.NewTabLocation ?? "home";
        if (l.Equals("home", StringComparison.OrdinalIgnoreCase)) return WinPath.Home;
        l = Locations.Normalize(l);
        return Locations.Classify(l) == LocationKind.Folder && !Directory.Exists(l) ? WinPath.Home : l;
    }

    private void RenderTabs()
    {
        TabStrip.Children.Clear();
        for (var i = 0; i < Tabs.Count; i++)
        {
            var index = i;
            var on = i == ActiveTabIndex;
            var title = new TextBlock { Text = Tabs[i].Title, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
            var icon = TabGlyph(Tabs[i]) is { } glyph
                ? (FrameworkElement)new TextBlock { Text = glyph, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                : new Border { Width = 14, Height = 10, CornerRadius = new CornerRadius(2, 3, 2, 2), Background = Res("PolluxFolderBrush"), VerticalAlignment = VerticalAlignment.Center };
            var close = new Button
            {
                Content = "✕",
                FontSize = 9,
                Padding = new Thickness(4, 1, 4, 1),
                Style = Ui.FlatButton,
                Foreground = Res("PolluxMutedBrush"),
                Visibility = Settings.Tabs.ShowTabCloseButtons ? Visibility.Visible : Visibility.Collapsed,
                IsTabStop = false,
            };
            close.Click += (_, _) => CloseTab(index);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            panel.Children.Add(icon);
            panel.Children.Add(title);
            panel.Children.Add(close);
            var tab = new Border
            {
                Child = panel,
                Padding = new Thickness(10, 4, 4, 5),
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                Background = on ? Res("PolluxSurfaceBrush") : null,
                BorderBrush = on && _isActive ? Res("PolluxAccentBrush") : null,
                // Always reserve the 2px indicator so toggling the active pane doesn't shift the layout.
                BorderThickness = new Thickness(0, 0, 0, 2),
                Opacity = on ? 1 : 0.7,
            };
            ToolTipService.SetToolTip(tab, Tabs[i].Folder ?? Tabs[i].Title);
            tab.CanDrag = true;
            tab.AllowDrop = true;
            tab.DragStarting += (_, e) =>
            {
                _draggedTab = (this, index);
                e.Data.SetText(Tabs[index].Location);
                e.Data.RequestedOperation = DataPackageOperation.Move;
            };
            tab.DragOver += (_, e) =>
            {
                if (_draggedTab is null) return;
                e.AcceptedOperation = DataPackageOperation.Move;
                e.DragUIOverride.IsCaptionVisible = false;
                e.DragUIOverride.IsGlyphVisible = false;
            };
            tab.Drop += (_, e) =>
            {
                e.Handled = true; // the tab bar behind must not also handle it
                AcceptDraggedTab(index);
            };
            tab.DropCompleted += (_, _) => _draggedTab = null;
            AcceptFileDrops(tab, Tabs[i].Folder);
            // Activate on Tapped (not PointerPressed): rebuilding the strip on press would remove the tab being dragged.
            tab.Tapped += (_, _) =>
            {
                _host.OnPaneActivated(this);
                SwitchTo(index);
            };
            tab.PointerReleased += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.PointerUpdateKind == Microsoft.UI.Input.PointerUpdateKind.MiddleButtonReleased) CloseTab(index);
            };
            TabStrip.Children.Add(tab);
        }
    }

    /// <summary>Dropping a tab on the free part of the tab bar moves it to the end of this Pane.</summary>
    private void TabBar_DragOver(object sender, DragEventArgs e)
    {
        if (_draggedTab is null) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private void TabBar_Drop(object sender, DragEventArgs e) => AcceptDraggedTab(-1);

    /// <summary>
    /// Takes the tab being dragged: from this window (reorder / other pane) or from another Pollux window,
    /// which hands the tab over. <paramref name="targetIndex"/> -1 appends.
    /// </summary>
    private void AcceptDraggedTab(int targetIndex)
    {
        if (_draggedTab is not { } from) return;
        _draggedTab = null;
        if (from.Source._host == _host)
        {
            var end = from.Source == this ? Tabs.Count - 1 : Tabs.Count;
            _host.MoveTab(from.Source.Index, from.Tab, Index, targetIndex < 0 ? end : targetIndex);
            return;
        }

        if (from.Tab < 0 || from.Tab >= from.Source.Tabs.Count) return;
        EditTabs([from.Source, this], () => Core.Session.PaneTabs.Move(from.Source._tabs, from.Tab, _tabs, targetIndex < 0 ? Tabs.Count : targetIndex), reload: true);
        _host.OnPaneActivated(this);
        _host.Activate();
    }

    private void NewTab_Click(object sender, RoutedEventArgs e)
    {
        _host.OnPaneActivated(this);
        NewTab();
    }

    // ---------------- navigation ----------------

    internal void Navigate(string location, string? focusName = null)
    {
        if (location != WinPath.Home)
        {
            location = Locations.Normalize(location);
            // A .zip is entered like a folder; any other file opens.
            if (Locations.Classify(location) == LocationKind.Folder && File.Exists(location))
            {
                Shell.Open(location);
                return;
            }
        }

        RememberSelection();
        Tab.History.Navigate(location);
        Tab.Filter = null;
        Tab.SelectedNames = [];
        Tab.FocusName = focusName;
        RenderTabs();
        _ = ShowCurrentAsync();
    }

    internal void Back() => Step(Tab.History.Back(), childToFocus: null);
    internal void Forward() => Step(Tab.History.Forward(), childToFocus: null);

    private void Step(string? location, string? childToFocus)
    {
        if (location is null) return;
        Tab.Filter = null;
        Tab.FocusName = childToFocus;
        RenderTabs();
        _ = ShowCurrentAsync();
    }

    internal void Refresh()
    {
        if (_searchHits is not null) RefreshSearch();
        else _ = ShowCurrentAsync(keepSelection: true);
    }

    private void RememberSelection()
    {
        // Search results are not entries of the Tab's folder.
        if (Tab.IsHome || _searchHits is not null) return;
        Tab.SelectedNames = SelectedItems.Select(i => i.Entry.Name).ToList();
    }

    private Task _loading = Task.CompletedTask;

    /// <summary>Completes when the folder of the current Tab is listed (or its load was superseded or failed).</summary>
    internal Task ListingLoaded => _loading;

    /// <summary>Selects exactly the visible entries with these names (Copilot's Pollux tools); returns how many were selected.</summary>
    internal int SelectNames(IReadOnlyList<string> names)
    {
        if (Tab.IsHome || _searchHits is not null) return 0;
        Tab.SelectedNames = [.. names];
        Tab.FocusName = null;
        Present(Tab);
        return SelectedItems.Count;
    }

    private Task ShowCurrentAsync(bool keepSelection = false) => _loading = ShowCurrentCoreAsync(keepSelection);

    private async Task ShowCurrentCoreAsync(bool keepSelection)
    {
        _loadCts?.Cancel();
        _sizesCts?.Cancel();
        CancelPropertyReads();
        var cts = _loadCts = new CancellationTokenSource();
        var tab = Tab;
        if (tab.Location != _sizesLocation)
        {
            _folderSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            _sizesLocation = tab.Location;
            _sizesWanted = false;
        }

        if (keepSelection) RememberSelection();
        EndSearch();
        RenderCrumbs();
        ApplyFilterBar();
        _error = null;
        SignInButton.Visibility = Visibility.Collapsed;
        _host.OnPaneStateChanged(this);

        if (tab.IsHome)
        {
            StopWatching();
            ListHost.Visibility = Visibility.Collapsed;
            HomeHost.Visibility = Visibility.Visible;
            LoadingBar.Visibility = Visibility.Collapsed;
            InfoText.Text = "";
            TrustButton.Visibility = Visibility.Collapsed;
            RenderHome();
            ListingChanged?.Invoke();
            return;
        }

        if (tab.IsRecycleBin)
        {
            await ShowRecycleBinAsync(tab, cts.Token);
            return;
        }

        HomeHost.Visibility = Visibility.Collapsed;
        ListHost.Visibility = Visibility.Visible;
        var fileSystem = tab.Access.IsFileSystem;
        if (fileSystem) _host.Services.VisitLocation(tab.Location);
        else StopWatching();

        var started = DateTime.UtcNow;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var slowTimer = DispatcherQueue.CreateTimer();
        slowTimer.Interval = TimeSpan.FromMilliseconds(150);
        slowTimer.Tick += (_, _) =>
        {
            if (cts.IsCancellationRequested) { slowTimer.Stop(); return; }
            LoadingBar.Visibility = Visibility.Visible;
            if ((DateTime.UtcNow - started).TotalSeconds >= Settings.Files.SlowFolderSeconds)
            {
                EmptyText.Text = $"Still loading {tab.Location}…\nSlow or unreachable location. Esc or navigate away to cancel.";
                EmptyText.Visibility = Visibility.Visible;
            }
        };
        slowTimer.Start();

        var all = new List<FileEntry>();
        var first = true;
        string? fileFolder = null;
        try
        {
            await foreach (var batch in VirtualLocations.Reader.ReadAsync(tab.Location, 300, cts.Token))
            {
                all.AddRange(batch);
                if (first)
                {
                    first = false;
                    _entries = all;
                    Present(tab);
                    StartupLog.Mark("firstEntries");
                    CrashLog.Trace($"folder {tab.Location}: first {all.Count} rows after {stopwatch.ElapsedMilliseconds} ms");
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException or InvalidDataException)
        {
            // A Tab restored from a Session (or written by a build that browses .zip files) can point at a file:
            // show its folder with the file selected instead of the OS error ("The parameter is incorrect").
            if (ex is IOException && File.Exists(tab.Location)) fileFolder = WinPath.Parent(tab.Location);
            if (fileFolder is null)
            {
                _error = ex is DirectoryNotFoundException ? "Folder not found." : ex.Message;
                OfferSignIn(tab, ex);
            }
        }
        finally
        {
            slowTimer.Stop();
        }

        if (cts.IsCancellationRequested) return;
        if (fileFolder is not null)
        {
            // SelectedNames, not FocusName: FocusName is used up by the first batch and lost on the final Present.
            tab.SelectedNames = [WinPath.Name(tab.Location)];
            tab.History.ReplaceCurrent(fileFolder);
            RenderTabs();
            await ShowCurrentCoreAsync(keepSelection: false);
            return;
        }

        LoadingBar.Visibility = Visibility.Collapsed;
        // The first batch was shown with the focus name (the child Up came from); listing again must keep it selected.
        if (!first) RememberSelection();
        _entries = all;
        Present(tab);
        CrashLog.Trace($"folder {tab.Location}: all {all.Count} rows after {stopwatch.ElapsedMilliseconds} ms");
        if (!fileSystem)
        {
            _ = NameShellLocationAsync(tab);
            ListingChanged?.Invoke();
            return;
        }

        Watch(tab.Location);
        _ = LoadGitStatusAsync(tab, cts.Token);
        if (_sizesWanted || (Settings.Files.AutoFolderSizes && IsLocalDrive(tab.Location))) StartFolderSizes(tab, recomputeAll: false);
        ListingChanged?.Invoke();
    }

    /// <summary>Raised when the folder was read from disk again (or the Pane went Home); not when only the presentation changed.</summary>
    internal event Action? ListingChanged;

    /// <summary>Marks every row by how it compares to the other Pane's folder (<paramref name="side"/> is this Pane's side); null clears the marks.</summary>
    internal void SetCompare(FolderComparison? comparison, CompareSide side)
    {
        if (_comparison is null && comparison is null) return;
        _comparison = comparison;
        _compareSide = side;
        if (Tab.IsHome) return;
        // The rows stay as they are: only their marks change, so scroll position, caret and selection are not touched.
        var compared = ComparedNow(Tab);
        foreach (var item in _visible) item.SetCompare(compared?.MarkFor(_compareSide, item.Entry.Name) ?? CompareMark.None, _compareSide);
    }

    private FolderComparison? ComparedNow(TabModel tab) =>
        _comparison is { } c && string.Equals(tab.Location, c.FolderOf(_compareSide), StringComparison.OrdinalIgnoreCase) ? c : null;

    /// <summary>Lists the Recycle Bin through the shell: it spans all drives, so there is no folder to read, watch or git-check.</summary>
    private async Task ShowRecycleBinAsync(TabModel tab, CancellationToken ct)
    {
        StopWatching();
        HomeHost.Visibility = Visibility.Collapsed;
        ListHost.Visibility = Visibility.Visible;
        LoadingBar.Visibility = Visibility.Visible;
        List<FileEntry> entries;
        try
        {
            entries = [.. (await Interop.RecycleBin.ListAsync()).Select(i => i.ToEntry())];
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            entries = [];
            _error = ex.Message;
        }

        if (ct.IsCancellationRequested) return;
        LoadingBar.Visibility = Visibility.Collapsed;
        _entries = entries;
        Present(tab);
    }

    /// <summary>Shows the rows <see cref="FolderProjection"/> picks for the Tab and restores its selection.</summary>
    private void Present(TabModel tab)
    {
        if (_searchHits is not null)
        {
            PresentSearch();
            return;
        }

        var s = Settings.Files;
        var view = _view = CurrentView(tab);
        ApplyColumnSettings();
        var listing = FolderProjection.Project(_entries, tab.Location, Settings, tab.Filter, _git, tab.SelectedNames, tab.FocusName, folderSizes: _folderSizes, properties: PropertyColumns.Values, view: view);
        tab.FocusName = null;
        var compared = ComparedNow(tab);
        var items = listing.Rows.Select(r => new FileItem(r.Entry, s.DateFormat, s.ShowExtensions, folderSizeKnown: _folderSizes.ContainsKey(r.Entry.FullPath))
        {
            Highlights = r.Highlights,
            Git = r.Git,
            CompareState = compared?.MarkFor(_compareSide, r.Entry.Name) ?? CompareMark.None,
            CompareFrom = _compareSide,
        }).ToList();

        ShowViewMode(view.Mode);
        _visible = items;
        if (listing.Groups is { Count: > 0 } groups && _shownMode == ViewMode.Details)
        {
            // Rows are already in group order, so indices into _visible stay valid.
            var source = new CollectionViewSource
            {
                IsSourceGrouped = true,
                Source = groups.Select(g => new FileGroup(g.Title, items.GetRange(g.Start, g.Count))).ToList(),
            };
            List.ItemsSource = source.View;
        }
        else
        {
            List.ItemsSource = items;
        }

        UpdateSortHeader();

        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _error ?? (string.IsNullOrEmpty(tab.Filter) ? EmptyLabel(tab) : "no matches");
        FilterCount.Text = $"{items.Count}/{_entries.Count}";
        PresentGitInfo(tab);

        foreach (var i in listing.Selected) List.SelectedItems.Add(items[i]);
        if (listing.Selected.Count > 0) List.ScrollIntoView(items[listing.Selected[0]]);

        _host.OnPaneStateChanged(this);
        if (_isActive && (XamlRoot is not { } xamlRoot || FocusManager.GetFocusedElement(xamlRoot) is not TextBox)) FocusListSoon();
        LoadSortProperties(tab);
    }

    private void FocusListSoon() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, FocusList);

    /// <summary>Computes the sizes of the folders in the listing in the background (View: Calculate Folder Sizes).</summary>
    internal void CalculateFolderSizes()
    {
        if (Tab.Access.IsFileSystem) StartFolderSizes(Tab, recomputeAll: true);
    }

    private static bool IsLocalDrive(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            return new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void StartFolderSizes(TabModel tab, bool recomputeAll)
    {
        _sizesCts?.Cancel();
        var cts = _sizesCts = new CancellationTokenSource();
        _sizesWanted = true;
        var folders = _entries
            .Where(e => e.IsDirectory && (recomputeAll || !_folderSizes.ContainsKey(e.FullPath)) && Links.Classify(e.FullPath, e.Attributes) is null)
            .Select(e => e.FullPath)
            .ToList();
        if (folders.Count == 0) return;

        _ = Task.Run(() => FolderSizer.MeasureAllAsync(folders, (path, size) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (cts.IsCancellationRequested || tab != Tab) return;
                _folderSizes[path] = size;
                ScheduleSizesPresent(tab);
            });
        }, cts.Token)).ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
        {
            if (cts.IsCancellationRequested || tab != Tab) return;
            // All measured: the one time a list sorted by size is put in order again.
            _sizesTimer?.Stop();
            ShowFolderSizes(final: true);
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// Shows the sizes measured so far in the rows that are there, without building the list again (that would throw
    /// away the scroll position, the caret and the selection anchor while the user works). Only a list sorted by size
    /// has to be put in order again, and only when everything is measured.
    /// </summary>
    private void ShowFolderSizes(bool final)
    {
        if (Tab.IsHome) return;
        foreach (var item in _visible)
        {
            if (item.IsDirectory && _folderSizes.TryGetValue(item.Path, out var size)) item.SetFolderSize(size);
        }

        if (final && _view?.SortBy == SortColumn.Size)
        {
            RememberSelection();
            Present(Tab);
        }
    }

    private void ScheduleSizesPresent(TabModel tab)
    {
        if (_sizesTimer is null)
        {
            _sizesTimer = DispatcherQueue.CreateTimer();
            _sizesTimer.Interval = TimeSpan.FromMilliseconds(300);
            _sizesTimer.IsRepeating = false;
            _sizesTimer.Tick += (_, _) => ShowFolderSizes(final: false);
        }

        if (!_sizesTimer.IsRunning) _sizesTimer.Start();
    }

    /// <summary>
    /// The path bar's git part: the branch, a hint when the config scan refused git status, and "Trust this folder" in
    /// an untrusted repository. The branch is read on every presentation; hint and action come from the last verdict
    /// of the git gate for this location (<see cref="LoadGitStatusAsync"/>).
    /// </summary>
    private void PresentGitInfo(TabModel tab)
    {
        var branch = tab.Folder is { } folder ? GitInfo.BranchFor(folder) : null;
        var verdict = _gitVerdict is { } v && v.Location == tab.Location ? v.Result : null;
        var text = branch is null ? "" : "⎇ " + branch;
        if (verdict?.RefusedConfigKey is { } key)
        {
            text += (text.Length > 0 ? " · " : "") + GitConfigScan.ShortHint;
            ToolTipService.SetToolTip(InfoText, GitConfigScan.Hint(key));
        }
        else
        {
            ToolTipService.SetToolTip(InfoText, null);
        }

        InfoText.Text = text;
        TrustButton.Visibility = verdict is { CanTrust: true } && Settings.Files.GitStatus ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(TrustButton, verdict?.RepoRoot is { } root ? $"Add {root} to Trusted Folders so git status runs here" : null);
    }

    private void TrustButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gitVerdict is not { Result.RepoRoot: { } root } v || v.Location != Tab.Location) return;
        // The repository root, not the browsed subfolder; network locations are refused by the gate (S-01).
        if (GitGate.AddTrustedFolder(Settings.Files.TrustedFolders, root) is null) return;
        // SettingsChanged → ApplySettings asks the gate again, so letters appear.
        _host.Services.UpdateSettings(s => s.Files.TrustedFolders = GitGate.AddTrustedFolder(s.Files.TrustedFolders, root) ?? s.Files.TrustedFolders);
    }

    private async Task LoadGitStatusAsync(TabModel tab, CancellationToken ct)
    {
        // The git gate decides (ADR 0006): git status only runs in Trusted Folders, never for network gitdirs.
        var gate = GitInfo.Gate(Settings);
        var location = tab.Location;
        var verdict = await Task.Run(() => gate.Evaluate(location));
        if (ct.IsCancellationRequested || tab != Tab) return;
        var changedHint = _gitVerdict?.Location != location || _gitVerdict?.Result != verdict;
        _gitVerdict = (location, verdict);
        if (verdict is not { Mode: GitGateMode.RunStatus, RepoRoot: { } root })
        {
            if (_git is not null) { _git = null; RememberSelection(); Present(tab); }
            else if (changedHint) PresentGitInfo(tab);
            return;
        }

        var status = await GitInfo.StatusAsync(verdict, ct);
        if (ct.IsCancellationRequested || status is null || tab != Tab) return;
        _git = new FolderGit(status, root);
        RememberSelection();
        Present(tab);
    }

    // ---------------- view mode ----------------

    /// <summary>The ListView of the shown view mode; every list operation goes through it.</summary>
    private ListView List => ListFor(_shownMode);

    private ListView ListFor(ViewMode mode) => mode switch
    {
        ViewMode.Tiles => TilesList,
        ViewMode.Icons => IconsList,
        _ => DetailsList,
    };

    /// <summary>
    /// Shows the ListView of a view mode and empties the one shown before. Each mode has its own ListView with fixed
    /// template, container style and panel, so switching never swaps them on a live ListView.
    /// </summary>
    private void ShowViewMode(ViewMode mode)
    {
        if (mode == _shownMode) return;
        var old = List;
        // A remembered mode is shown on the first listing too, before the window has a XamlRoot (asking it then throws).
        var hadFocus = XamlRoot is { } root && FocusManager.GetFocusedElement(root) is DependencyObject f && IsWithin(f, old);
        old.ItemsSource = null;
        old.Visibility = Visibility.Collapsed;
        _shownMode = mode;
        List.Visibility = Visibility.Visible;
        Header.Visibility = mode == ViewMode.Details ? Visibility.Visible : Visibility.Collapsed;
        if (hadFocus) FocusListSoon();
    }

    /// <summary>Whether <paramref name="d"/> sits in a control that moves with the arrow keys itself, or in another Pane.</summary>
    private bool UsesArrowKeys(DependencyObject d)
    {
        for (var e = d; e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (e == this) return false;
            if (e is PaneView or Microsoft.UI.Xaml.Controls.Primitives.Selector or TreeView or Microsoft.UI.Xaml.Controls.Primitives.RangeBase) return true;
        }

        return false;
    }

    private static bool IsWithin(DependencyObject d, DependencyObject root)
    {
        for (var e = d; e is not null; e = VisualTreeHelper.GetParent(e)) if (e == root) return true;
        return false;
    }

    /// <summary>
    /// Tiles and Large Icons: the shell thumbnail over the folder/badge fallback. Asked for when a container is
    /// realized, so only entries on (or near) the screen load; cached thumbnails show at once.
    /// </summary>
    /// <summary>Asks for the shell icon of a realized row; the folder/badge drawing shows until it arrives.</summary>
    private void ShowIcon(ContentControl container, FileItem item)
    {
        var dips = _shownMode == ViewMode.Details ? 16 : 48;
        var key = Icons.KeyFor(item.Entry, dips, XamlRoot?.RasterizationScale ?? 1);
        item.Icon = Icons.Get(key, DispatcherQueue, loaded =>
        {
            if (ReferenceEquals(container.Content, item)) item.Icon = loaded;
        });
    }

    private void ShowThumbnail(ContentControl container, Grid root, FileItem item)
    {
        if (root.Children[0] is not Grid icon || icon.Children[0] is not UIElement fallback || icon.Children[1] is not Image image) return;
        // A mapped network drive (Z:\) looks local, but reading a file's content over SMB can hang the shared thumbnail thread.
        var onNetworkDrive = Drives.For(item.Path)?.Type == DriveType.Network;
        var key = ThumbnailKey.For(item.Entry, ViewModes.ThumbnailPixels(_shownMode, XamlRoot?.RasterizationScale ?? 1), onNetworkDrive);
        var cached = Thumbnails.Get(key, DispatcherQueue, loaded =>
        {
            if (!ReferenceEquals(container.Content, item)) return; // the container was recycled for another entry
            image.Source = loaded;
            fallback.Visibility = Visibility.Collapsed;
        });
        image.Source = cached;
        fallback.Visibility = cached is null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void SelectByName(string name)
    {
        Tab.FocusName = name;
        Refresh();
    }

    /// <summary>
    /// Called when settings change: re-present without reloading from disk. When only the column layout changed
    /// (a column resized, moved or toggled) the rows stay and just follow the new layout.
    /// </summary>
    internal void ApplySettings()
    {
        RenderTabs();
        PropertyColumns.UseDateFormat(Settings.Files.DateFormat);
        ApplyColumnSettings();
        var applied = SettingsStore.WithoutColumns(Settings);
        var columnsOnly = applied == _appliedSettings;
        _appliedSettings = applied;
        if (columnsOnly && !Tab.IsHome)
        {
            // A property column sorts by values that may still be missing.
            LoadSortProperties(Tab);
            return;
        }

        if (!Tab.IsHome)
        {
            RememberSelection();
            Present(Tab);
            // Trusted Folders or the git-status switch may have changed: ask the git gate again.
            if (Tab.Access.IsFileSystem && _loadCts is { IsCancellationRequested: false } cts) _ = LoadGitStatusAsync(Tab, cts.Token);
        }
        else
        {
            RenderHome();
        }
    }

    private void Watch(string folder)
    {
        StopWatching();
        if (WinPath.IsUnc(folder)) return; // network shares: no live watching, use refresh
        try
        {
            _watcher = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler h = (_, _) => DispatcherQueue.TryEnqueue(ScheduleReload);
            _watcher.Changed += h;
            _watcher.Created += h;
            _watcher.Deleted += h;
            _watcher.Renamed += (_, _) => DispatcherQueue.TryEnqueue(ScheduleReload);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            _watcher = null;
        }
    }

    private void ScheduleReload()
    {
        if (_reloadTimer is null)
        {
            _reloadTimer = DispatcherQueue.CreateTimer();
            _reloadTimer.Interval = TimeSpan.FromMilliseconds(250);
            _reloadTimer.IsRepeating = false;
            _reloadTimer.Tick += (_, _) => _ = ShowCurrentAsync(keepSelection: true);
        }

        _reloadTimer.Start();
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    // ---------------- breadcrumb / path box ----------------

    private Button Crumb(string label, string target)
    {
        var b = new Button
        {
            Content = label,
            FontFamily = Ui.Mono,
            FontSize = 12,
            Padding = new Thickness(5, 2, 5, 2),
            Style = Ui.FlatButton,
            IsTabStop = false,
            Tag = target,
        };
        if (Locations.Classify(target) == LocationKind.Folder) AcceptFileDrops(b, target);
        b.Click += (_, _) =>
        {
            _host.OnPaneActivated(this);
            if (!string.Equals(target, Tab.Location, StringComparison.OrdinalIgnoreCase)) Navigate(target);
        };
        return b;
    }

    private void CrumbHost_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && (fe == CrumbHost || fe == Crumbs || fe is ScrollViewer || fe.Parent == CrumbScroll)) EditPath();
    }

    // ---------------- filter ----------------

    internal void ShowFilter()
    {
        if (Tab.IsHome) return;
        if (IsSearchActive) CloseSearch();
        Tab.Filter ??= "";
        ApplyFilterBar();
        FilterBox.Focus(FocusState.Keyboard);
        FilterBox.SelectAll();
    }

    /// <summary>files.typeToFilter = filter: a letter typed in the list opens the Filter with it (or adds it to an open one), caret at the end.</summary>
    internal void TypeIntoFilter(char c)
    {
        var text = (Tab.Filter ?? "") + c;
        ShowFilter();
        FilterBox.Text = text;
        FilterBox.SelectionStart = text.Length;
    }

    internal void CloseFilter()
    {
        Tab.Filter = null;
        ApplyFilterBar();
        RememberSelection();
        Present(Tab);
        FocusList();
    }

    private void ApplyFilterBar()
    {
        var visible = Tab.Filter is not null && !Tab.IsHome;
        FilterBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && FilterBox.Text != Tab.Filter) FilterBox.Text = Tab.Filter;
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Tab.Filter is null || Tab.Filter == FilterBox.Text) return;
        Tab.Filter = FilterBox.Text;
        Tab.SelectedNames = [];
        Present(Tab);
        if (FilterKeys.SelectsFirstMatch(Tab.Filter, _visible.Count))
        {
            List.SelectedItems.Clear();
            List.SelectedItems.Add(_visible[0]);
            List.ScrollIntoView(_visible[0]);
        }
    }

    private void FilterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down:
                e.Handled = true;
                if (List.SelectedIndex < _visible.Count - 1) List.SelectedIndex++;
                List.ScrollIntoView(List.SelectedItem);
                break;
            case VirtualKey.Up:
                e.Handled = true;
                if (List.SelectedIndex > 0) List.SelectedIndex--;
                List.ScrollIntoView(List.SelectedItem);
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                OpenSelected();
                break;
        }
    }

    // Preview, not KeyDown: the TextBox has already deleted the last character when KeyDown arrives,
    // so only here does an empty text mean the Backspace had nothing left to delete.
    private void FilterBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Back || !FilterKeys.BackspaceCloses(FilterBox.Text)) return;
        e.Handled = true;
        CloseFilter();
    }

    // ---------------- list ----------------

    private void List_GotFocus(object sender, RoutedEventArgs e) => _host.OnPaneActivated(this);

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => _host.OnPaneStateChanged(this);

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileItem item) Open(item);
    }

    internal void SelectAll() => List.SelectAll();

    internal void SelectNone() => List.SelectedItems.Clear();

    internal void InvertSelection()
    {
        var inverted = _visible.Where(i => !List.SelectedItems.Contains(i)).ToList();
        List.SelectedItems.Clear();
        foreach (var item in inverted) List.SelectedItems.Add(item);
    }

    /// <summary>Selects (or deselects) the visible entries whose names match the wildcard <paramref name="patterns"/>.</summary>
    internal void SelectByPattern(string patterns, bool select)
    {
        var names = _visible.Select(i => i.Entry.Name).ToList();
        foreach (var index in WildcardMatcher.Indexes(names, patterns))
        {
            var item = _visible[index];
            if (select && !List.SelectedItems.Contains(item)) List.SelectedItems.Add(item);
            else if (!select) List.SelectedItems.Remove(item);
        }
    }

    internal void MoveSelection(int delta)
    {
        if (_visible.Count == 0) return;
        var i = Math.Clamp(List.SelectedIndex + delta, 0, _visible.Count - 1);
        List.SelectedItems.Clear();
        List.SelectedIndex = i;
        List.ScrollIntoView(_visible[i]);
    }

    /// <summary>
    /// Up/Down with nothing selected: selects the last or first entry, which the ListView does not do by itself.
    /// Focus may be anywhere in the window (right after start it is not in the list); only a control that uses the
    /// arrow keys itself keeps them. Returns false when something is selected or such a control has focus.
    /// </summary>
    internal bool StartSelection(DependencyObject? focused, bool down)
    {
        if (Tab.IsHome || List.SelectedItems.Count > 0) return false;
        if (focused is not null && !IsWithin(focused, List) && UsesArrowKeys(focused)) return false;
        var i = SelectionStart.Index(_visible.Count, down);
        if (i < 0) return true;
        List.SelectedIndex = i;
        List.ScrollIntoView(_visible[i]);
        // Realizes the container scrolled to, so FocusList focuses the row and not just the list.
        List.UpdateLayout();
        FocusList();
        return true;
    }

    /// <summary>Explorer-style type-ahead: typing selects the next entry starting with the typed text.</summary>
    internal void TypeAhead(char c)
    {
        var i = _typeAhead.Next(c, DateTime.UtcNow, List.SelectedIndex, _visible.Select(v => v.Entry.Name).ToList());
        if (i < 0) return;
        List.SelectedItems.Clear();
        List.SelectedIndex = i;
        List.ScrollIntoView(_visible[i]);
        FocusList();
    }

    private void List_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not FileItem item) return;
        if (args.ItemContainer.ContentTemplateRoot is not Panel root) return;
        ShowIcon(args.ItemContainer, item);
        if (_shownMode != ViewMode.Details)
        {
            if (root is Grid grid) ShowThumbnail(args.ItemContainer, grid, item);
            return;
        }

        RequestProperties(item);

        if (root.Children[0] is not StackPanel sp || sp.Children[1] is not TextBlock name) return;
        name.TextHighlighters.Clear();
        if (item.Highlights.Count == 0) return;
        var hl = new TextHighlighter { Background = Res("PolluxAccentSoftBrush"), Foreground = Res("PolluxAccentBrush") };
        foreach (var r in item.Highlights)
        {
            if (r.Start + r.Length <= item.Name.Length) hl.Ranges.Add(new TextRange { StartIndex = r.Start, Length = r.Length });
        }

        name.TextHighlighters.Add(hl);
    }

    private void List_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        _host.OnPaneActivated(this);
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileItem item && !List.SelectedItems.Contains(item))
        {
            List.SelectedItems.Clear();
            List.SelectedItems.Add(item);
        }

        // Shift+right-click goes straight to the full Windows menu, like Explorer's "Show more options".
        if (KeyInput.IsDown(VirtualKey.Shift) && SelectedItems.Count > 0 && !Tab.IsRecycleBin)
        {
            _host.Execute("file.shellMenu");
            e.Handled = true;
            return;
        }

        var menu = Tab.IsRecycleBin ? ContextMenus.ForRecycleBin(_host, SelectedItems)
            : Tab.Access.CanModify ? ContextMenus.ForSelection(_host, SelectedItems, Folder)
            : ContextMenus.ForReadOnly(_host, SelectedItems, Tab.Location);
        menu.ShowAt(List, e.GetPosition(List));
        e.Handled = true;
    }

    // ---------------- home ----------------

    private void RenderHome() => HomeView.Render(HomePanel, _host, this);

    internal static Brush Res(string key) => Theme.Brush(key);
}
