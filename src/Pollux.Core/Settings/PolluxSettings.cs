namespace Pollux.Core.Settings;

public enum ThemeMode { System, Light, Dark }

/// <summary>What a file list sorts by: a built-in column, or (from <see cref="Dimensions"/> on) a shell property column.</summary>
public enum SortColumn { Name, Modified, Type, Size, Created, Attributes, Extension, Dimensions, Duration, Authors, Title, FileVersion, Company, DateTaken }

/// <summary>How the title bar shows the menus: as a menu bar, behind a ☰ button, or not at all.</summary>
public enum MenuBarMode { Visible, Compact, Hidden }

/// <summary>How the Details view groups its rows under headers.</summary>
public enum GroupBy { None, Type, Modified }

/// <summary>Everything a user can configure in settings.json. Every property has a sensible default.</summary>
public sealed class PolluxSettings
{
    public AppearanceSettings Appearance { get; set; } = new();
    public AppSettings App { get; set; } = new();
    public FilesSettings Files { get; set; } = new();
    public TabsSettings Tabs { get; set; } = new();
    public SidebarSettings Sidebar { get; set; } = new();
    public RecentSettings Recent { get; set; } = new();
    public StatusBarSettings StatusBar { get; set; } = new();
    public TerminalSettings Terminal { get; set; } = new();
    public IntegrationSettings Integration { get; set; } = new();
    public FilterSettings Filter { get; set; } = new();
    public SearchSettings Search { get; set; } = new();
    public NotesSettings Notes { get; set; } = new();
    public DownloadsSettings Downloads { get; set; } = new();
    public UpdatesSettings Updates { get; set; } = new();
    public InboxSettings Inbox { get; set; } = new();
    public PreviewSettings Preview { get; set; } = new();
    public CopilotSettings Copilot { get; set; } = new();
    public ClipboardSettings Clipboard { get; set; } = new();
    public CompareSettings Compare { get; set; } = new();
    public SnapSettings Snap { get; set; } = new();

    /// <summary>Pollux keeps running after the last window closes: the tray setting is on, or the Clipboard History or Snap needs it (ADR 0003).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool KeepsResident => App.Resident || Clipboard.Enabled || Snap.Enabled;
}

/// <summary>What happens with a Snap right after the area, window or screen was chosen.</summary>
public enum SnapAfterCapture
{
    Board,
    Clipboard,
    Save,
    // "Float" alone trips CA1720 (type name); settings.json still says "float".
    [System.Text.Json.Serialization.JsonStringEnumMemberName("float")]
    AsFloat,
}

public sealed class SnapSettings
{
    /// <summary>Take Snaps with the global hotkey and the Snap commands. Opt-in; while on, Pollux stays resident even if App.Resident is off.</summary>
    public bool Enabled { get; set; }
    /// <summary>Global hotkey that starts an area Snap.</summary>
    public string GlobalHotkey { get; set; } = "win+alt+s";
    /// <summary>Write every Snap as a PNG into the Snaps folder.</summary>
    public bool AutoSave { get; set; } = true;
    /// <summary>Where Snaps are saved; empty = Pictures\Snaps.</summary>
    public string Folder { get; set; } = "";
    /// <summary>Board copies the Snap and opens the Snap Board; Clipboard only copies; Save only writes the file; Float keeps it on screen.</summary>
    public SnapAfterCapture AfterCapture { get; set; } = SnapAfterCapture.Board;
    /// <summary>Seconds "Snap: Area After Delay" waits before freezing the screen.</summary>
    public int DelaySeconds { get; set; } = 3;
    /// <summary>Language Snap text recognition reads, e.g. "de-DE"; empty = the first Windows profile language with OCR installed.</summary>
    public string OcrLanguage { get; set; } = "";
    /// <summary>Opt-in: Win+Shift+S starts an area Snap instead of Windows' snipping tool.</summary>
    public bool TakeOverWinShiftS { get; set; }
    /// <summary>Opt-in: the Print key starts an area Snap, Alt+Print a window Snap.</summary>
    public bool TakeOverPrintKey { get; set; }
    /// <summary>Snaps taken more than this many days ago go to the Recycle Bin; 0 = keep them all.</summary>
    public int KeepDays { get; set; }

    /// <summary>The Snaps folder: the configured one, or "Snaps" inside the given Pictures folder.</summary>
    public string FolderOrDefault(string picturesFolder) =>
        string.IsNullOrWhiteSpace(Folder) ? Path.Combine(picturesFolder, "Snaps") : Folder;
}

public sealed class ClipboardSettings
{
    /// <summary>Record every Clip into the Clipboard History. Opt-in; while on, Pollux stays resident even if App.Resident is off.</summary>
    public bool Enabled { get; set; }
    /// <summary>Stop recording Clips for now without turning the Clipboard History off.</summary>
    public bool Paused { get; set; }
    /// <summary>Larger text copies are not recorded.</summary>
    public int MaxTextKilobytes { get; set; } = 1024;
    /// <summary>Larger image copies are not recorded.</summary>
    public int MaxImageMegabytes { get; set; } = 20;
    /// <summary>At most this many Clips (Kept Clips not counted); 0 = no limit.</summary>
    public int MaxClips { get; set; } = 500;
    /// <summary>Clips older than this rotate out (Kept Clips never do); 0 = no limit.</summary>
    public int MaxAgeDays { get; set; } = 30;
    /// <summary>Process names (e.g. "KeePass") whose copies are never recorded.</summary>
    public List<string> ExcludeProcesses { get; set; } = [];
    /// <summary>Ctrl+V in a folder creates a .txt or .png from a Clip's text or image when the clipboard holds no files.</summary>
    public bool PasteAsFile { get; set; } = true;
    /// <summary>Global hotkey that opens the Clipboard Stack.</summary>
    public string GlobalHotkey { get; set; } = "win+alt+v";
    /// <summary>Opt-in: Win+V opens the Clipboard Stack instead of Windows' clipboard history.</summary>
    public bool TakeOverWinV { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public Clipboard.ClipRetention Retention => new(MaxClips, MaxAgeDays);
}

public sealed class PreviewSettings
{
    /// <summary>Show the preview pane next to the Panes (Alt+P).</summary>
    public bool PaneVisible { get; set; }
    public double PaneWidth { get; set; } = 380;
    /// <summary>Files larger than this are shown as hex instead of text.</summary>
    public int MaxTextMegabytes { get; set; } = 4;
    /// <summary>Show Office documents, mails, fonts etc. with the preview handlers Windows has registered (ADR 0009).</summary>
    public bool UseShellHandlers { get; set; } = true;
}

public sealed class AppearanceSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    /// <summary>Hex color like "#0f6cbd"; null follows the Windows accent color.</summary>
    public string? AccentColor { get; set; }
    public string UiFont { get; set; } = "Segoe UI Variable Text";
    public string MonoFont { get; set; } = "Cascadia Mono";
    public double FontSize { get; set; } = 13;
    public bool Mica { get; set; } = true;
    /// <summary>The ☰ button by default; Visible collapses to it by itself when the window is too narrow.</summary>
    public MenuBarMode MenuBar { get; set; } = MenuBarMode.Compact;
    /// <summary>A search box in the middle of the title bar that opens the command palette.</summary>
    public bool CommandCenter { get; set; } = true;
}

public sealed class AppSettings
{
    /// <summary>Keep a background process with tray icon so new windows open instantly (ADR 0003).</summary>
    public bool Resident { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool RestoreWindows { get; set; } = true;
    public bool StartupLog { get; set; } = true;
    public bool TakeOverWinE { get; set; }
    public string GlobalHotkey { get; set; } = "win+alt+e";
}

public sealed class CompareSettings
{
    /// <summary>Compare the subfolders of both Panes' folders too (Pane: Compare Folders).</summary>
    public bool Recursive { get; set; }
    /// <summary>Read files of the same size and compare their content, not only size and modified time.</summary>
    public bool Content { get; set; }

    /// <summary>The comparison rules; hidden entries are compared when the Panes show them.</summary>
    public Compare.CompareOptions Options(bool includeHidden) => new(Recursive, Content, includeHidden);
}

public sealed class FilesSettings
{
    public bool ShowHidden { get; set; }
    public bool ShowSystem { get; set; }
    public bool ShowExtensions { get; set; } = true;
    public bool FoldersFirst { get; set; } = true;
    public SortColumn SortBy { get; set; } = SortColumn.Name;
    public bool SortDescending { get; set; }
    /// <summary>Details columns shown beyond Name, Modified, Type and Size (ids: "created", "dimensions", …).</summary>
    public List<string> Columns { get; set; } = [];
    /// <summary>Every shown Details column left to right (ids); empty: Name, Modified, Type, Size, then <see cref="Columns"/>.</summary>
    public List<string> ColumnOrder { get; set; } = [];
    /// <summary>Details column widths the user changed, by id (e.g. {"name": 320, "dimensions": 96}).</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];
    public GroupBy GroupBy { get; set; } = GroupBy.None;
    public string DateFormat { get; set; } = "yyyy-MM-dd HH:mm";
    public bool ConfirmDelete { get; set; }
    public bool ConfirmPermanentDelete { get; set; } = true;
    /// <summary>"typeAhead": typing in the file list selects the next match. "filter": it opens the Filter with the typed letter.</summary>
    public string TypeToFilter { get; set; } = Files.TypeToFilter.TypeAhead;
    /// <summary>Compute folder sizes automatically in folders on local drives (otherwise on demand).</summary>
    public bool AutoFolderSizes { get; set; }
    /// <summary>Show git status letters (M/A/U/…) and dim ignored files in repositories. Runs git.exe locally.</summary>
    public bool GitStatus { get; set; } = true;
    /// <summary>Trusted Folders (ADR 0006): git status only runs in these folders and their subfolders. Network locations are ignored.</summary>
    public List<string> TrustedFolders { get; set; } = [];
    /// <summary>Set once Trusted Folders were seeded from the Bookmarks (first start after the update), so seeding never repeats.</summary>
    public bool TrustedFoldersSeeded { get; set; }
    /// <summary>"pollux": own transfer queue with progress in the status bar. "windows": the shell's copy dialogs.</summary>
    public string OperationEngine { get; set; } = Operations.OperationEngine.Pollux;
    /// <summary>When a file already exists at the target (Pollux engine only).</summary>
    public Operations.ConflictPolicy ConflictPolicy { get; set; } = Operations.ConflictPolicy.Ask;
    /// <summary>Seconds before a slow (e.g. network) folder shows a timeout hint.</summary>
    public int SlowFolderSeconds { get; set; } = 5;
    /// <summary>View mode of a Tab that has not picked its own (view.details / view.tiles / view.icons).</summary>
    public Files.ViewMode ViewMode { get; set; } = Files.ViewMode.Details;
    /// <summary>
    /// Each folder remembers its own view mode, sort, grouping and Details columns; the settings above are the defaults
    /// for folders without one. Off: view mode per Tab, sort, grouping and columns global.
    /// </summary>
    public bool RememberFolderViews { get; set; } = true;
}

public sealed class TabsSettings
{
    /// <summary>"home" or an absolute folder path.</summary>
    public string NewTabLocation { get; set; } = "home";
    public bool DualPaneOnStart { get; set; } = true;
    public bool ShowTabCloseButtons { get; set; } = true;
}

public sealed class SidebarSettings
{
    public bool Visible { get; set; } = true;
    public double Width { get; set; } = 220;
    public bool ShowRecent { get; set; } = true;
    public bool ShowDrives { get; set; } = true;
    public int RecentCount { get; set; } = 5;
}

public sealed class RecentSettings
{
    public int MaxItems { get; set; } = 50;
    public List<string> Exclude { get; set; } = [];
}

public sealed class StatusBarSettings
{
    public bool Visible { get; set; } = true;
    public int RefreshSeconds { get; set; } = 2;
    public bool Cpu { get; set; } = true;
    public bool Gpu { get; set; } = true;
    public bool Vram { get; set; } = true;
    public bool Ram { get; set; } = true;
    public bool Disk { get; set; } = true;
    public bool Selection { get; set; } = true;
    /// <summary>Remaining Copilot premium requests; only shown while Copilot is enabled and the quota is known.</summary>
    public bool CopilotQuota { get; set; } = true;
}

public sealed class TerminalSettings
{
    /// <summary>"wt" (Windows Terminal), "pwsh", "powershell" or "cmd".</summary>
    public string App { get; set; } = "wt";
    public string WindowsTerminalProfile { get; set; } = "";
    public string FallbackShell { get; set; } = "pwsh";
    /// <summary>Shell of the embedded terminal: "pwsh" (falls back to Windows PowerShell), "powershell" or "cmd".</summary>
    public string EmbeddedShell { get; set; } = "pwsh";
    public double PanelHeight { get; set; } = 260;
    public double FontSize { get; set; } = 13;
    /// <summary>cd the embedded terminal into the active pane's folder whenever it changes.</summary>
    public bool FollowPane { get; set; }
}

public sealed class IntegrationSettings
{
    public string VsCodeCommand { get; set; } = "code";
    /// <summary>Command used to open a folder in the GitHub Copilot app; "{path}" is replaced.</summary>
    public string CopilotAppCommand { get; set; } = "";
}

public sealed class FilterSettings
{
    public bool MatchInitials { get; set; } = true;
}

public sealed class SearchSettings
{
    public List<string> IndexRoots { get; set; } = [];
    public bool IndexBookmarks { get; set; } = true;
    public bool IndexDownloads { get; set; } = true;
    public bool IndexDesktop { get; set; } = true;
    public bool IndexDocuments { get; set; } = true;
    public List<string> ExcludeNames { get; set; } = ["node_modules", ".git", "bin", "obj", ".vs", "packages", "__pycache__", ".venv"];
    public int MaxResults { get; set; } = 50;
    public bool IndexNetworkPaths { get; set; }
    /// <summary>Folder Search does not read larger files when searching for text.</summary>
    public int MaxContentFileMegabytes { get; set; } = 10;
}

public sealed class NotesSettings
{
    /// <summary>Empty means Documents\Pollux\Notes.</summary>
    public string Folder { get; set; } = "";
    public string GlobalHotkey { get; set; } = "win+alt+n";
    public double EditorFontSize { get; set; } = 14;
    public bool WordWrap { get; set; } = true;
}

public sealed class DownloadsSettings
{
    public string GlobalHotkey { get; set; } = "win+alt+d";
    public int MaxItems { get; set; } = 30;
    public bool GridView { get; set; } = true;
}

public sealed class UpdatesSettings
{
    /// <summary>Opt-in: runs winget, which talks to the network (ADR 0001).</summary>
    public bool CheckAutomatically { get; set; }
    public int CheckIntervalHours { get; set; } = 24;
    public List<string> IgnoredPackages { get; set; } = [];
}

public sealed class InboxSettings
{
    public bool HideDesktopIcons { get; set; }
    public string SortTarget { get; set; } = "";
}
