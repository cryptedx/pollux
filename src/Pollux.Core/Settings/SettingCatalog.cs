using Pollux.Core.Files;
using Pollux.Core.Git;
using Pollux.Core.Launch;
using Pollux.Core.Operations;

namespace Pollux.Core.Settings;

/// <summary>
/// Every setting of settings.json as data: what the Settings window shows (section, label, help, editor, bounds,
/// options, visibility), what only the file holds, and for each what the Admin Instance does with it (ADR 0008).
/// The Settings window renders <see cref="All"/>; <see cref="EffectiveSettings"/> applies the Admin rules.
/// </summary>
public static class SettingCatalog
{
    /// <summary>The accent that marks the Admin Instance, whatever appearance.accentColor says.</summary>
    public const string AdminAccentColor = "#e5484d";

    private static readonly AdminRule Applies = AdminRule.Applies;
    private static readonly AdminRule Default = AdminRule.Default;
    private static readonly AdminRule Off = AdminRule.Off;

    /// <summary>"Open terminal here": Windows Terminal or a shell window.</summary>
    private static readonly string[] TerminalApps = ["wt", .. ShellKinds.Names];

    /// <summary>The settings the Settings window shows, in its order.</summary>
    public static IReadOnlyList<ShownSetting> All { get; } =
    [
        Choice<ThemeMode>("Appearance", "appearance.theme", "Theme", "System follows the Windows light/dark setting.", Applies),
        Text("Appearance", "appearance.accentColor", "Accent color", "Hex like #4cc2ff. Empty follows the Windows accent color.", AdminRule.Fixed(AdminAccentColor), "#4cc2ff"),
        Toggle("Appearance", "appearance.mica", "Mica background", "Translucent Windows 11 window background.", Applies),
        Choice<MenuBarMode>("Appearance", "appearance.menuBar", "Menu bar", "Compact (default): the menus behind ☰. Visible: File, Edit, View … in the title bar; in narrow windows it collapses to ☰. Hidden: no menus, only the command palette.", Applies),
        Toggle("Appearance", "appearance.commandCenter", "Command center", "A search box in the title bar that opens the command palette (Ctrl+Shift+P).", Applies),
        Text("Appearance", "appearance.uiFont", "UI font", "", Applies),
        Text("Appearance", "appearance.monoFont", "Monospace font", "Paths, sizes, status bar and palette.", Applies),
        Number("Appearance", "appearance.fontSize", "Font size", "", Applies, 9, 24, 0.5),

        Toggle("Startup", "app.resident", "Keep running in the background", "Tray icon; windows open instantly. Off: Pollux quits when the last window closes (unless the Clipboard History or Snap is on).", Off),
        Toggle("Startup", "app.startWithWindows", "Start with Windows", "Starts hidden in the tray at login.", Off),
        Toggle("Startup", "app.restoreWindows", "Restore windows", "Reopen windows with their panes and tabs.", Applies),
        Toggle("Startup", "app.takeOverWinE", "Open Pollux with Win+E", "Replaces Explorer's Win+E while Pollux runs. Turn off to restore Explorer.", Off),
        Text("Startup", "app.globalHotkey", "Global hotkey: new window", "Works from any app while Pollux runs.", Off, "win+alt+e"),
        Toggle("Startup", "app.startupLog", "Write startup timing log", "%LocalAppData%\\Pollux\\logs\\startup.log (local only).", Applies),

        Toggle("Files", "files.showHidden", "Show hidden files", "Ctrl+H toggles.", Applies),
        Toggle("Files", "files.showSystem", "Show protected system files", "", Applies),
        Toggle("Files", "files.showExtensions", "Show file extensions", "", Applies),
        Options("Files", "files.typeToFilter", "Typing in the file list", "typeAhead: selects the next entry starting with the typed text. filter: opens the Filter (Ctrl+F) with the typed letter.", Applies, [TypeToFilter.TypeAhead, TypeToFilter.Filter]),
        Options("Files", "files.operationEngine", "Copy / move engine", "pollux: queue with progress in the status bar, pause and cancel. windows: the classic Windows copy dialogs.", Applies, [OperationEngine.Pollux, OperationEngine.Windows]),
        Choice<ConflictPolicy>("Files", "files.conflictPolicy", "When a file already exists", "Ask, or decide automatically.", Applies),
        Toggle("Files", "files.gitStatus", "Git status in file lists", "Letters M/A/U/R/D next to changed files; ignored files dimmed. Runs git locally.", Applies),
        Lines("Files", "files.trustedFolders", "Trusted Folders", "git status only runs in these folders and their subfolders; elsewhere only the branch is shown. One path per line; delete a line to stop trusting it. Network paths and mapped network drives are not accepted.", Applies, @"C:\dev",
            parse: lines => GitGate.Sanitize(lines)),
        Toggle("Files", "files.autoFolderSizes", "Calculate folder sizes automatically", "On local drives; otherwise use View: Calculate Folder Sizes (Alt+S).", Applies),
        Toggle("Files", "files.foldersFirst", "Folders first", "", Applies),
        Choice<SortColumn>("Files", "files.sortBy", "Sort by", "", Applies),
        Lines("Files", "files.columns", "Extra columns", "Shown beyond Name, Modified, Type and Size: created, attributes, extension, dimensions, duration, authors, title, fileVersion, company, dateTaken. Right-click the column header to toggle.", Applies, "created"),
        Lines("Files", "files.columnOrder", "Column order", "Every shown column left to right, one id per line; empty = default order. Drag a column header to move it.", Applies, "name"),
        Lines("Files", "files.columnWidths", "Column widths", "id=width per line; columns not listed use their default width (Name fills the free space). Drag the gap between column headers to resize, double-click it to reset.", Applies, "name=320",
            format: value => ColumnLayout.FormatWidths(value as Dictionary<string, double>), parse: ColumnLayout.ParseWidths),
        Choice<GroupBy>("Files", "files.groupBy", "Group by", "Command palette: View: Cycle Grouping.", Applies),
        Toggle("Files", "files.sortDescending", "Sort descending", "", Applies),
        Choice<ViewMode>("Files", "files.viewMode", "Default view mode", "Details, Tiles or Icons (large, with thumbnails) for folders (or, without per-folder views, Tabs) that have not picked their own. Ctrl+Alt+1/2/3 switch the current one.", Applies),
        Toggle("Files", "files.rememberFolderViews", "Remember view per folder", "Each folder keeps its own view mode, sort, grouping and columns; the settings above are the defaults for the others. View: Reset View for This Folder forgets one, View: Apply View to Subfolders passes it down. Off: view mode per Tab, the rest global.", Applies),
        Text("Files", "files.dateFormat", "Date format", ".NET format string.", Applies, "yyyy-MM-dd HH:mm"),
        Toggle("Files", "files.confirmDelete", "Confirm delete to recycle bin", "", Applies),
        Toggle("Files", "files.confirmPermanentDelete", "Confirm permanent delete", "Shift+Del.", Applies),
        Number("Files", "files.slowFolderSeconds", "Slow folder hint after (seconds)", "For network paths that hang.", Applies, 1, 60),

        Text("Tabs & Panes", "tabs.newTabLocation", "New tab opens", "\"home\" or a folder path.", Applies, "home"),
        Toggle("Tabs & Panes", "tabs.dualPaneOnStart", "Dual pane in new windows", "", Applies),
        Toggle("Tabs & Panes", "tabs.showTabCloseButtons", "Show close buttons on tabs", "Middle-click always closes.", Applies),

        Toggle("Sidebar", "sidebar.visible", "Show sidebar", "Ctrl+B toggles.", Applies),
        Number("Sidebar", "sidebar.width", "Width", "", Applies, 140, 480, 10),
        Toggle("Sidebar", "sidebar.showRecent", "Show Recent", "", Applies),
        Number("Sidebar", "sidebar.recentCount", "Recent entries in sidebar", "", Applies, 0, 20),
        Toggle("Sidebar", "sidebar.showDrives", "Show drives", "", Applies),
        Number("Sidebar", "recent.maxItems", "Remember up to N recent locations", "", Applies, 0, 500),
        Lines("Sidebar", "recent.exclude", "Never remember these folders", "One path per line; subfolders included.", Applies, @"C:\Temp"),

        Toggle("Status Bar", "statusBar.visible", "Show status bar", "", Applies),
        Number("Status Bar", "statusBar.refreshSeconds", "Refresh interval (seconds)", "Only while a window is visible.", Applies, 1, 60),
        Toggle("Status Bar", "statusBar.cpu", "CPU", "", Applies),
        Toggle("Status Bar", "statusBar.gpu", "GPU", "", Applies),
        Toggle("Status Bar", "statusBar.vram", "Video memory", "", Applies),
        Toggle("Status Bar", "statusBar.ram", "System memory", "", Applies),
        Toggle("Status Bar", "statusBar.disk", "Drive free space", "", Applies),
        Toggle("Status Bar", "statusBar.selection", "Selection info", "", Applies),
        Toggle("Status Bar", "statusBar.copilotQuota", "Copilot premium requests", "Remaining premium requests; only while Copilot is enabled and has been used.", Applies, requiresCopilot: true),

        Lines("Search", "search.indexRoots", "Index roots", "Folders Quick Search (Ctrl+P) covers, one per line, e.g. your repos folder.", Applies, @"C:\dev"),
        Toggle("Search", "search.indexBookmarks", "Index bookmarked folders", "", Applies),
        Toggle("Search", "search.indexDownloads", "Index Downloads", "", Applies),
        Toggle("Search", "search.indexDesktop", "Index Desktop", "", Applies),
        Toggle("Search", "search.indexDocuments", "Index Documents", "", Applies),
        Toggle("Search", "search.indexNetworkPaths", "Index network paths", "Can be slow.", Applies),
        Lines("Search", "search.excludeNames", "Skip folders named", "One per line.", Applies, "node_modules"),
        Number("Search", "search.maxResults", "Max results", "", Applies, 10, 500, 10),
        Number("Search", "search.maxContentFileMegabytes", "Largest file searched for text (MB)", "Folder Search (Ctrl+Shift+F) skips bigger files when looking for text.", Applies, 1, 1024),
        Toggle("Search", "filter.matchInitials", "Filter matches word initials", "\"dbp\" finds Directory.Build.props.", Applies),

        // Command and terminal settings: a process running as the user can point them at its own program (S-09).
        Options("Tools", "terminal.app", "Terminal", "", Default, TerminalApps),
        Text("Tools", "terminal.windowsTerminalProfile", "Windows Terminal profile", "Empty = default profile.", Default, "PowerShell"),
        Options("Tools", "terminal.fallbackShell", "Fallback shell", "Used when Windows Terminal is missing.", Default, ShellKinds.Names),
        Options("Tools", "terminal.embeddedShell", "Embedded terminal shell", "Ctrl+ö toggles the panel.", Applies, ShellKinds.Names),
        Number("Tools", "terminal.panelHeight", "Embedded terminal height", "", Applies, 120, 900, 10),
        Number("Tools", "terminal.fontSize", "Embedded terminal font size", "", Applies, 8, 28),
        Toggle("Tools", "terminal.followPane", "Terminal follows active pane", "cd into the folder whenever the active pane changes location.", Applies),
        Text("Tools", "integration.vsCodeCommand", "VS Code command", "", Default, "code"),
        Text("Tools", "integration.copilotAppCommand", "GitHub Copilot app command", "Command to open a folder; {path} is replaced.", Off, "copilot {path}"),

        Text("Notes", "notes.folder", "Notes folder", "Empty = Documents\\Pollux\\Notes. Plain Markdown files.", Applies, @"Documents\Pollux\Notes"),
        Text("Notes", "notes.globalHotkey", "Global hotkey: new note", "", Off, "win+alt+n"),
        Number("Notes", "notes.editorFontSize", "Editor font size", "", Applies, 9, 32),
        Toggle("Notes", "notes.wordWrap", "Word wrap", "", Applies),

        Text("Downloads", "downloads.globalHotkey", "Global hotkey: Downloads Stack", "Also: left-click the tray icon.", Off, "win+alt+d"),
        Number("Downloads", "downloads.maxItems", "Items in the Downloads Stack", "", Applies, 5, 200),
        Toggle("Downloads", "downloads.gridView", "Grid view", "Off = list.", Applies),

        Toggle("Updates", "updates.checkAutomatically", "Check for app updates with winget", "Opt-in. winget contacts the internet; Pollux itself never does.", Off),
        Number("Updates", "updates.checkIntervalHours", "Check interval (hours)", "", Applies, 1, 168),
        Lines("Updates", "updates.ignoredPackages", "Ignored packages", "winget package ids, one per line.", Applies, "Microsoft.Teams"),

        Toggle("Preview", "preview.paneVisible", "Show preview pane", "Alt+P toggles. Follows the selection in the active pane.", Applies),
        Number("Preview", "preview.paneWidth", "Preview pane width", "", Applies, 220, 1200, 20),
        Number("Preview", "preview.maxTextMegabytes", "Largest file shown as text (MB)", "Bigger files are shown as hex.", Applies, 1, 64),
        // The prevhost.exe surrogate would run third-party handler code elevated.
        Toggle("Preview", "preview.useShellHandlers", "Use Windows preview handlers", "Office documents, mails, Visio and fonts are shown by the handlers Windows has registered (like Explorer's preview pane). They run in Windows' prevhost.exe, not in Pollux; downloaded files are never shown this way.", Off),

        Toggle("Inbox", "inbox.hideDesktopIcons", "Hide desktop icons", "Keeps the desktop clean; use Pollux's Inbox to see its files.", Off),
        Text("Inbox", "inbox.sortTarget", "Sort Inbox into", "Folder that \"Sort Inbox\" moves files into (by type). Empty = Documents\\Inbox.", Applies, @"Documents\Inbox"),

        // ADR 0005: never in the Admin Instance.
        Toggle("Copilot", "copilot.enabled", "Enable Copilot", "Off by default. On: the GitHub Copilot CLI runs as a separate process once you use Copilot; it, not Pollux, talks to GitHub. Not available in the Admin Instance.", Off),
        Choice<CopilotAgentMode>("Copilot", "copilot.defaultAgentMode", "Agent Mode of new Chats", "Interactive works step by step with you, Plan only plans, Autopilot keeps working until the task is done. Each Chat can switch.", Applies),
        Choice<CopilotPermissionMode>("Copilot", "copilot.defaultPermissionMode", "Permission Mode of new Chats", "Manual asks for each action, Assisted lets a second model approve what it judges safe, AllowAll asks for nothing. Guard Rules always apply; your organization may block a mode.", Applies),
        Text("Copilot", "copilot.proxy", "Copilot proxy", "Proxy for the Copilot CLI only (e.g. http://proxy:8080). Empty = the CLI's own environment.", Applies, "http://proxy:8080"),
        Text("Copilot", "copilot.caCertificates", "Copilot CA certificates", "PEM file with extra CA certificates for the Copilot CLI only, e.g. a corporate root.", Applies, @"C:\certs\corp.pem"),
        Text("Copilot", "copilot.cliPath", "Copilot CLI path", "Empty = the CLI bundled with Pollux. Another CLI version may not speak Pollux's protocol.", Applies, @"C:\tools\copilot.exe"),

        Toggle("Clipboard", "clipboard.enabled", "Record Clipboard History", "Off by default. Keeps every Clip (text, images, file lists) encrypted on this PC only. While on, Pollux keeps running in the background even if that setting is off.", Off),
        Text("Clipboard", "clipboard.globalHotkey", "Global hotkey: Clipboard Stack", "Works from any app while Pollux runs.", Off, "win+alt+v"),
        Toggle("Clipboard", "clipboard.takeOverWinV", "Open the Clipboard Stack with Win+V", "Turns off Windows' own clipboard history while Pollux runs and takes over Win+V. Turn off to restore Windows (also on quit and uninstall).", Off),
        Toggle("Clipboard", "clipboard.paused", "Pause", "Copies are not recorded while paused. Also in the tray menu and the command palette.", Applies),
        Lines("Clipboard", "clipboard.excludeProcesses", "Never record copies from", "Process names, one per line. Password managers that mark their copies as private are always skipped.", Applies, "KeePass"),
        Number("Clipboard", "clipboard.maxTextKilobytes", "Largest text Clip (KB)", "Larger copies are not recorded (noted in logs\\pollux.log). 0 = no limit.", Applies, 0, 102400, 64),
        Number("Clipboard", "clipboard.maxImageMegabytes", "Largest image Clip (MB)", "Larger copies are not recorded. 0 = no limit.", Applies, 0, 500),
        Number("Clipboard", "clipboard.maxClips", "Keep up to N Clips", "Older Clips rotate out; Kept Clips never do. 0 = no limit.", Applies, 0, 10000, 50),
        Number("Clipboard", "clipboard.maxAgeDays", "Keep Clips for (days)", "Whichever limit hits first. 0 = no limit.", Applies, 0, 3650),
        Toggle("Clipboard", "clipboard.pasteAsFile", "Ctrl+V creates a file", "In a folder, Ctrl+V with text or an image (and no files) on the clipboard creates a .txt or .png. Files still paste as a Transfer.", Applies),

        Toggle("Snap", "snap.enabled", "Take Snaps", "Off by default. Screenshots of an area with a global hotkey, saved as PNG files on this PC only. While on, Pollux keeps running in the background even if that setting is off. Not available in the Admin Instance.", Off),
        Text("Snap", "snap.globalHotkey", "Global hotkey: Snap an area", "Works from any app while Pollux runs.", Off, "win+alt+s"),
        Toggle("Snap", "snap.takeOverWinShiftS", "Snap with Win+Shift+S", "Win+Shift+S starts an area Snap instead of Windows' snipping tool. Turn off to give the key back. Nothing in Windows' settings is changed.", Off),
        Toggle("Snap", "snap.takeOverPrintKey", "Snap with the Print key", "Print starts an area Snap, Alt+Print a window Snap. Ctrl+Print and Shift+Print stay with Windows. Turn off to give the key back.", Off),
        Choice<SnapAfterCapture>("Snap", "snap.afterCapture", "After a Snap", "Board: copy and open the Snap Board. Clipboard: only copy. Save: only save the file. Float: keep it on screen.", Applies,
            labels: ["Board", "Clipboard", "Save", "Float"]),
        Toggle("Snap", "snap.autoSave", "Save every Snap", "Writes each Snap as a PNG into the Snaps folder.", Applies),
        Number("Snap", "snap.delaySeconds", "Delay for \"Area After Delay\" (seconds)", "", Applies, 1, 60),
        Text("Snap", "snap.ocrLanguage", "Text recognition language", "Language tag such as de-DE or en-US. Empty = the first Windows display language that has text recognition installed. Recognition runs in Windows, on this PC only.", Applies, "de-DE"),
        Number("Snap", "snap.keepDays", "Keep Snaps for (days)", "Snaps taken longer ago go to the Recycle Bin, checked at start and once a day. Only files named like a Snap are touched. 0 = keep them all.", Applies, 0, 3650),
        Text("Snap", "snap.folder", "Snaps folder", "Empty = Pictures\\Snaps.", Applies, @"Pictures\Snaps"),
    ];

    /// <summary>The settings only settings.json holds, each with the reason the window does not show it.</summary>
    public static IReadOnlyList<HiddenSetting> NotShown { get; } =
    [
        new("compare.recursive", "Switched by Pane: Compare Folders and its options.", Applies),
        new("compare.content", "Switched by Pane: Compare Folders and its options.", Applies),
        new("files.trustedFoldersSeeded", "Pollux's own record that Trusted Folders were seeded from the Bookmarks once.", Applies),
        new("copilot.guardRules.blockedCommands", "Guard Rule extensions are edited in settings.json.", Applies),
        new("copilot.guardRules.askCommands", "Guard Rule extensions are edited in settings.json.", Applies),
        new("copilot.guardRules.protectedPaths", "Guard Rule extensions are edited in settings.json.", Applies),
        new("copilot.guardRules.untrustedPaths", "Guard Rule extensions are edited in settings.json.", Applies),
        new("copilot.promptTemplates", "Prompt templates are edited in settings.json.", Applies),
    ];

    private static readonly Dictionary<string, Setting> ByKey = All.Concat<Setting>(NotShown).ToDictionary(s => s.Key, StringComparer.Ordinal);

    /// <summary>Every setting of settings.json, shown or not.</summary>
    public static IEnumerable<Setting> Every => ByKey.Values;

    /// <summary>The settings the window shows now: Copilot UI outside its own section only while Copilot is available.</summary>
    public static IEnumerable<ShownSetting> Shown(bool copilotAvailable) => All.Where(s => copilotAvailable || !s.RequiresCopilot);

    /// <summary>The setting at <paramref name="key"/>; throws for a key settings.json does not have.</summary>
    public static Setting Find(string key) =>
        ByKey.TryGetValue(key, out var setting) ? setting : throw new ArgumentException($"settings.json has no setting {key}", nameof(key));

    private static ToggleSetting Toggle(string section, string key, string label, string help, AdminRule admin, bool requiresCopilot = false) =>
        new(section, key, label, help, admin) { RequiresCopilot = requiresCopilot };

    private static NumberSetting Number(string section, string key, string label, string help, AdminRule admin, double minimum, double maximum, double step = 1) =>
        new(section, key, label, help, admin, minimum, maximum, step);

    private static ChoiceSetting Choice<T>(string section, string key, string label, string help, AdminRule admin, string[]? labels = null)
        where T : struct, Enum =>
        ChoiceSetting.ForEnum<T>(section, key, label, help, admin, labels);

    private static ChoiceSetting Options(string section, string key, string label, string help, AdminRule admin, IReadOnlyList<string> options) =>
        ChoiceSetting.ForStrings(section, key, label, help, admin, options);

    private static TextSetting Text(string section, string key, string label, string help, AdminRule admin, string placeholder = "") =>
        new(section, key, label, help, admin, placeholder);

    private static LinesSetting Lines(string section, string key, string label, string help, AdminRule admin, string placeholder,
        Func<object?, IReadOnlyList<string>>? format = null, Func<IReadOnlyList<string>, object>? parse = null) =>
        new(section, key, label, help, admin, placeholder, format, parse);
}
