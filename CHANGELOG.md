# Changelog

## 1.8.3 — 2026-12-23

### Security

- **Copilot Guard Rules** judge many less common forms of commands like the usual ones: more shells and interpreters, also with a version in their name, targets written straight into an option, and paths in the spelling of another shell. They ask, and what is blocked stays blocked.
- **Copying or moving a folder that is a repository of its own asks**, because its git settings and hooks come along.
- **Variables that change which programs or code run** (`PATH`, `LD_PRELOAD`, `NODE_OPTIONS` and others) ask. Harmless values stay allowed.

### Fixed

- Searching for text such as `// TODO` no longer counts as reading from a network location.

## 1.8.2 — 2026-12-23

### Security

- **Copilot Guard Rules** judge the programs a command makes git start: settings (`git -c …`, `git config`), `rebase --exec`, `submodule foreach`, `bisect run` and variables such as `GIT_PAGER`. They ask, and what is blocked stays blocked (`git -c alias.x='!sudo ls' x`). Settings known to be harmless stay allowed.
- **Writing into a repository's `.git` folder asks**, for shell commands and file tools alike.
- **Protected files** such as `.env` and `~/.ssh` are recognised in more spellings that bash, PowerShell or cmd understand.
- **Blocked commands** are also seen behind `timeout`, `nice` or `/usr/bin/env`, and a download piped into another interpreter such as `python3.12` or `deno` is blocked like one piped into `sh`.
- `git credential` and `git maintenance start` ask.

## 1.8.1 — 2026-12-21

### Security

- **Copilot Guard Rules** also judge commands a shell gets as input (`bash <<< "…"`, `echo … | bash`) or through `powershell "…"`, `eval`, `xargs` and `wsl -d`. A shell or interpreter without a script or visible code asks, and so does `xargs`.

## 1.8.0 — 2026-12-21

### Added

- **Space Map:** `Alt+Shift+S` scans the current folder and shows what takes its space as nested blocks, sized by bytes and coloured by file type. Double-click or the wheel zooms into a folder, `Backspace` zooms out, a click on a type highlights it, `Enter` shows the item in Pollux.
- **Menus and command center in the title bar:** the ☰ button lists the commands with their keys, sorted into File, Edit, View, Go, Panes, Bookmarks, Tools and Help. The search box in the middle opens the command palette, which starts with the recently used commands. `appearance.menuBar` switches between `compact` (☰, the default), `visible` and `hidden`; `appearance.commandCenter` turns the search box off.
- **Type to filter:** with `files.typeToFilter` set to `filter`, typing a letter or digit in the file list opens the Filter with that character in it, instead of Explorer-style type-ahead (default: `typeAhead`, unchanged).
- The Filter selects the first match whenever something matches, so `Enter` opens it at once (also after `Ctrl+F`). `Backspace` in an empty Filter closes it and returns to the list.
- `Up` and `Down` start the selection in a Pane with nothing selected: `Down` selects the first entry, `Up` the last, in every view mode.
- *Tab: Move to New Window* also works for the Recycle Bin, This PC, Network, Libraries and servers.

### Changed

- Commands that cannot run in the current location now say why everywhere, also on Home. Context menus no longer offer actions that would only be refused, such as copying a server.
- Rename and New check names by one rule and explain what is wrong: reserved names such as `CON`, names over 255 characters, and a dot or space at the end.
- A single click on the tray icon opens the Downloads Stack after the Windows double-click time, so a double-click no longer flashes it.
- The settings `appearance.density` and `files.singleClickOpen` are gone; they never had an effect. Old settings files still load.
- **Git status:** changes inside submodules are no longer shown. Partial clones and repositories that use alternates, `core.worktree` or `core.excludesFile` show only the branch.
- **Inbox:** sorting runs through Pollux's queue, keeps both files on a name clash, and one `Ctrl+Z` in Pollux undoes the whole sort.

### Fixed

- **Settings:** Pollux no longer overwrites a `settings.json` it could not read. Changes then apply to the running session only, and Pollux says so until the file is fixed. An edit you just saved in another editor is kept. `null` means the default everywhere, and errors name the line, or the setting when a value has the wrong type.
- Bookmarks, chats and other state files with a syntax error are kept as `*.broken`, and a locked file is no longer replaced by an empty one.
- **Batch rename:** if a failed rename cannot be rolled back completely, Pollux says how many rename steps are left and offers Undo for them.
- **Undo:** an undo right after a copy or move has finished is no longer refused.
- **Updates:** packages that were updated leave the list, also after *Update selected as admin*.
- **Snap:** dragging a Snap out of the Snap Board grip or a Float handed over no file, so every drop target got nothing. Drag-out works again; the Float's gesture is now `Ctrl`+drag, because Explorer read `Alt` as a request for a shortcut and refused the drop.
- **Snap:** the overlay started with `Print` or `Win+Shift+S` ignored `Esc`, the arrow keys, `Enter` and `C` when the desktop or another app was in front. It takes the keyboard now.
- **Snap:** the overlay from `Win+Alt+S` closed at once while an empty folder was open. In an empty folder the Pane now takes the keyboard focus, and Paste, `Backspace`, `Tab` and Undo keep working there.
- **Snap:** the overlay and Floats no longer show a window frame, which had shifted the image by 3 px. A Float at 100 % is sharp and exact, and it zooms down to 10 % instead of stopping at Windows' minimum window size.
- **Snap Board:** the ruler snaps on the pixel row the pointer is in, so a 90 px bar reads 90 px. The ruler's label stays inside the Snap instead of being cut off near an edge.
- **Start with Windows:** Pollux only changes an existing `Run` value at start when it is its own or points at an exe that is gone. A second copy (a portable zip, a test clone) no longer takes autostart from the installed Pollux or leaves a value pointing at a deleted exe.
- *Go: Downloads* follows a Downloads folder that was moved.

### Security

Findings of the security review of 2026-10-25 and its follow-up; details in `SECURITY.md` (S-21 to S-32). Updating is recommended.

- **Copilot Guard Rules:** a redirect without a space (`echo x>C:\path`) is checked like any other write, also when several are chained (S-21). *Allow for this Chat* covers only the tool you allowed (S-22), and an approval belongs to exactly one Chat (S-30). An approval prompt no longer takes the keyboard focus, so an `Enter` you are typing cannot press *Allow*.
- **Path bar:** autocomplete no longer contacts a server while you type or paste a `\\server` path, except the one the Tab is already on (S-24).
- **Copy and move** with Pollux's own engine (the default) no longer follow links: a link is skipped with an error instead of copying or deleting what it points to; a move on the same drive moves the link itself (S-29). The **Notes** list leaves links out (S-30).
- **Mark-of-the-Web:** a mark that cannot be read counts as "from the Internet", and one that cannot be written is reported (S-25, S-30).
- **Preview:** files on network locations no longer go to Windows preview handlers (S-28).
- **Git status:** a link inside a Trusted Folder no longer makes git run where it points (S-32), and more risky repository settings are refused.
- **Updates as admin** run the winget of the installed App Installer package, not the one found on `PATH` (S-31).
- **Zip and Notes:** entry names with `:` are refused on extraction (S-23); note titles such as `CON` no longer lose the note (S-26).
- **Admin Instance:** ignores inherited `WEBVIEW2_*` variables.
- Built with .NET SDK 10.0.403, which fixes GHSA-p3jp-9v83-76w9.

## 1.7.0 — 2026-10-13

### Added

- **Snap**, Pollux's screenshot tool (off by default; Settings › Snap). `Win+Alt+S` freezes all monitors and opens an overlay with a magnifier showing position and colour: drag an area, click a window, `Enter` for the whole monitor, arrow keys for single pixels, `Space` moves the selection, `C` copies the colour. Snaps are copied and saved as PNG into `Pictures\Snaps` (`snap.autoSave`, `snap.folder`). Not available in the Admin Instance; nothing leaves the PC.
- **Snap Board:** mark up a Snap with arrows, rectangles, ellipses, lines and text (`A R E L T`, colours `1`–`6`, `Shift` for straight lines and squares), crop (`C`), undo and redo; `Ctrl+C` copies, `Ctrl+S` saves over the Snap's file, `Ctrl+Shift+S` saves elsewhere, the grip in the status line drags the file out.
- **Floats:** `F` in the Snap Board, or `snap.afterCapture` = Float, keeps a Snap on screen, always on top. Drag to move, wheel to zoom, `Ctrl`+wheel to fade, `T` to let clicks through (*Snap: Release Floats* undoes it), `Alt`+drag to drag the file out, double-click to open it in the Snap Board.
- Commands *Snap: Area*, *Window*, *Screen*, *Repeat Last Area*, *Area After Delay* (`snap.delaySeconds`), *Open Image from Clipboard*, *Open History* and *Release Floats*; a Snap submenu in the tray menu.
- More Snap Board tools: marker (`M`), numbered steps (`S`), blur (`B`) and pixelate (`P`), burned into the exported pixels, spotlight (`O`), a ruler that snaps to colour edges and shows the size at 100 % for scaled monitors (`U`), and a colour picker (`I`).
- **Text in Snaps:** `X` in the Snap Board reads the text with Windows' own text recognition, on this PC only (`snap.ocrLanguage`); *Snap: Copy Text* copies the text of an area straight away. QR codes in a Snap show a chip to copy their content; links are never opened (jsQR 1.4.0, vendored).
- **Backdrop** (`G`): frame a Snap with one of six gradients or solid colours, or a colour of your own, with padding, rounded corners and a shadow.
- Optional takeovers: `Win+Shift+S` and the Print key start an area Snap, `Alt+Print` a window Snap (`snap.takeOverWinShiftS`, `snap.takeOverPrintKey`; nothing in Windows' settings is changed).
- `snap.keepDays`: Snaps taken longer ago go to the Recycle Bin, checked at start and once a day; other files in the folder are never touched.

## 1.6.1 — 2026-10-13

### Fixed

- While dragging files, pressing or releasing `Shift`, `Ctrl` or `Alt` now changes the drop caption (copy, move, shortcut) and the operation right away, without moving the mouse.

## 1.6.0 — 2026-10-12

### Added

- **Drag & drop like Explorer:** drop onto a folder row, path segment or tab; same-volume drops move, others copy; `Ctrl` copies, `Shift` moves, `Alt` or `Ctrl+Shift` creates shortcuts; right-button drags from other apps show a *Copy here / Move here / Create shortcuts here* menu. Dropping a folder onto itself or into its own subfolder is refused.
- Rubber-band selection with the mouse in Details, Tiles and Large Icons (`Shift` adds, `Ctrl` toggles, auto-scroll at the edges).
- Middle-click on a folder, path segment or sidebar entry opens it in a background Tab.
- Real Windows icons in Details, Tiles and Large Icons.
- **Details columns** can be resized (double-click the edge to reset), reordered and toggled from the header; new settings `files.columnOrder` and `files.columnWidths`. New property columns read from the files on screen: Dimensions, Duration, Authors, Title, File version, Company and Date taken (never on network drives or cloud-only files), with *Sort: By …* commands for each.
- Path bar: `›` after each segment lists its subfolders; typing in the path box suggests folders and files (`Up`/`Down`, `Tab`).
- **Virtual locations:** *Go: This PC*, *Go: Network*, *Go: Libraries* and *Go: Control Panel*, `\\server` listing its shares (with *Sign in…* when access is refused), phones and cameras, and `.zip` files opened like folders (`Enter`; `Ctrl+Enter` opens in the associated app). They are read-only: copy out, open and Properties work; changes are refused. Home has a This PC tile and the sidebar a This PC and Network row.
- **New** submenu in the empty-area context menu and *File: New from Template…* with the file types registered in Windows (Word, Excel, …); the new file is selected and renamed, and undo covers it.
- Office documents, mail and other files with a Windows preview handler show in the Preview pane and Quick Look (`preview.useShellHandlers`, on by default; not for files from the Internet zone, not in the Admin Instance). Handlers run in `prevhost.exe`, never inside Pollux.
- **Per-folder views:** each folder remembers its view mode, sort, grouping and Details columns (`files.rememberFolderViews`, on by default); *View: Reset View for This Folder* and *View: Apply View to Subfolders*.

### Fixed

- *Up* selects the folder you came from after listing again.

## 1.5.6 — 2026-10-12

### Fixed

- A tab whose location is a file (for example a `.zip` restored from the last session) now opens the file's folder with the file selected, instead of showing the system error "The parameter is incorrect".

## 1.5.5 — 2026-10-12

### Fixed

- Releases reach GitHub on the daily schedule again; the scheduled run had failed to find the public repository. No changes to the app itself.

## 1.5.4 — 2026-10-11

### Added

- Pollux is open source under the MIT License (`LICENSE`).

## 1.5.3 — 2026-10-11

### Fixed

- The x64 and ARM64 downloads are built again: the ARM64 release build picked the build machine's architecture and failed, so 1.5.0 to 1.5.2 were published without downloads. No other changes.

## 1.5.2 — 2026-10-11

### Fixed

- The x64 and ARM64 downloads are built again; 1.5.1 was published without them. No other changes.

## 1.5.1 — 2026-10-11

### Fixed

- The Copilot Panel no longer blames your organization's Copilot policy when the Copilot CLI refuses a Permission Mode for another reason (for example Assisted while your Copilot quota is used up). It now says the CLI refused the mode; the policy is only named when the CLI reports it or the managed settings block the mode.

## 1.5.0 — 2026-10-11

### Security

- All findings of the 2026-10-11 security review (SECURITY.md S-01 to S-20) are fixed or documented.
- git runs only in **Trusted Folders** (path bar action *Trust this folder*, `files.trustedFolders`; existing Bookmarks with repos are trusted once); elsewhere the branch is read from `HEAD`. Repos whose config defines filters, drivers or includes are refused, and `.git` files pointing to network paths are ignored.
- External tools (git, winget, VS Code, terminals, helpers) start by absolute path, never from the browsed folder; `;` and `%` in folder names are escaped.
- HTML and SVG previews run without scripts and only see the previewed file; web messages and downloads are restricted on all web views.
- Copilot Guard Rules canonicalise device, admin-share and `::$DATA` paths, protect more credential files, ask for unanalysable shell, DNS, persistence and environment reads, and treat `pollux_navigate` as a read. A Tainted Chat covers network and cloud-synced places and asks before all non-reads. Prompts are refused while the sandbox or mode policy is unconfirmed.
- Copies, moves and extraction keep the Mark-of-the-Web and EFS encryption; extraction asks before a zip bomb and refuses to write through links.
- The Admin Instance ignores command settings and forwarded requests, starts tools only from the system directory or Program Files and warns from user-writable folders; new `install.ps1 -AllUsers` per-machine install.
- Releases include `SHA256SUMS` and build attestations; CI actions are pinned, NuGet restores are locked and the bundled Copilot CLI hash is checked.

### Added

- Optional Details columns (Created, Attributes, Extension): right-click the column header to toggle them (`files.columns`); all sort. *View: Cycle Grouping* (`files.groupBy`) groups the list by Type or Modified date (Today, Yesterday, This week, This month, Earlier).
- *File: Compress to Zip*, *Extract Zip to New Folder* and *Extract Zip Here* (command palette) work in the background with a progress toast and can be cancelled; extraction refuses entries that would escape the target folder (zip-slip) and never overwrites files.
- **View: Calculate Folder Sizes** (`Alt+S`) computes the size of every folder in the listing in the background and shows it in the Size column, so folders can be sorted by size too. It stops when you navigate away. With `files.autoFolderSizes` it runs automatically on local drives.
- *File: Batch Rename Selection…* (`Ctrl+M`) renames 2 or more selected items at once: find/replace (plain or regex), lower/UPPER/Title case and numbering with a template like `{name}_{n:000}{ext}`, with a live old → new preview. Applying is blocked while names collide, already exist or are invalid; swapped names are handled safely.
- Create links: *File: Create Shortcut (.lnk) Here*, *File: Create Symbolic Link (in Other Pane)* and *File: Create Junction (in Other Pane)* for the selection. Shortcuts, symlinks and junctions show their target as a tooltip on the name. Symlinks need Developer Mode or an elevated Pollux.
- **Undo and redo** of file operations (`Ctrl+Z` / `Ctrl+Y` in the file list, *Edit: Undo File Operation* / *Edit: Redo File Operation*): rename, new file or folder, copy, move (F5/F6, cut and paste, drag and drop, also with the Windows engine and Copilot's file tools) and delete to the Recycle Bin, which is restored to the original place. Undo refuses, with the reason in the status message, when the disk changed meanwhile (an entry is gone or was edited, the original place is taken). A permanent delete cannot be undone.
- **View modes** per Tab: *Details* (`Ctrl+Alt+1`), *Tiles* (`Ctrl+Alt+2`) and *Large Icons* (`Ctrl+Alt+3`) with real Windows thumbnails, loaded in the background only for the entries on screen; *View: Cycle View Mode* in the command palette. Tabs remember their mode across restarts; `files.viewMode` sets the default.
- Selection commands: Select None (`Ctrl+Shift+A`), Invert Selection (`Ctrl+I`), and Select / Deselect by Pattern (wildcards like `*.log;*.tmp`, case-insensitive; palette only).
- **Folder Search** (`Ctrl+Shift+F`, *Search: Search in Current Folder and Subfolders*): find files and folders below the current folder by name (substring or `*.ext`), content text, date (`after:7d`, `before:2026-01-31`) and size (`size>1mb`). Results stream into the Pane with paths relative to the folder; `Esc` cancels, then closes, and `Ctrl+Enter` shows a result in its folder. Skips `search.excludeNames`, binaries and files over `search.maxContentFileMegabytes` (10 MB) when looking for text.
- **Compare folders** (`Ctrl+Alt+D`, *Pane: Compare Folders of Both Panes*): marks every row of both Panes as only left/right, newer, older, same or differs (by name, size and modified time; optionally subfolders and same-size file content, see `compare` in settings.json) with a summary in the status bar. *Pane: Select Differences to Other Pane* selects what `F5` would bring over; *Pane: Sync New and Newer Items to Other Pane…* copies it through the Transfer queue after a confirmation and never deletes.
- Drive management in the sidebar's Drives section (right-click) and the command palette: *Drive: Map Network Drive…* (Windows asks for the credentials), *Disconnect* for network drives and *Eject* for removable and optical drives.
- **Recycle Bin** as a location (sidebar, *Go: Recycle Bin*): lists recycled entries with original name, original location, date deleted and size. *Recycle Bin: Restore Selected* puts them back, `Delete` or *Recycle Bin: Delete Selected Permanently…* removes them for good and *Recycle Bin: Empty…* empties the bin (both ask first); other file commands are off there.

### Fixed

- The Copilot Panel works again: its script was blocked by the page's Content Security Policy (no dark mode, Send and Enter did nothing), and sending a message failed silently because the active folder was read off the UI thread. Errors of Chat actions now show in the Chat instead of being lost.
- Batch rename is off for Folder Search results (it built the paths from the search folder and could rename other files); the rest of the batch rename is now one undo step (`Ctrl+Z`).
- Undoing a copy no longer sends a whole copied folder to the Recycle Bin: only the files the copy made go (while unchanged), and the folder only if it is empty then, so files you saved into it since stay.
- Compress to Zip no longer follows junctions and directory symlinks (huge or looping trees) and skips folders it cannot read instead of failing.
- Shortcut (.lnk) tooltips no longer leak a COM object per row, are remembered until the file changes and are not read from network shares.
- Folder sizes and compare marks appear in the rows in place: the list no longer jumps back to the selection while you scroll. A list sorted by size is put in order once all sizes are known.
- Compare by content does not read cloud-only OneDrive files any more (that would download them); size and time decide for those.
- Restore, Delete Permanently and Empty in the Recycle Bin no longer freeze the window.
- Closing a window cancels its running zip job.
- Select None, Invert Selection and Select / Deselect by Pattern work in the Recycle Bin.
- Thumbnails of files on a mapped network drive show the file type icon instead of reading the file over the network.

## 1.4.2 — 2026-10-11

### Fixed

- The x64 and ARM64 downloads are built again; 1.4.1 was published without them. No other changes.

## 1.4.1 — 2026-10-11

### Added

- A Settings button (gear) in the title bar opens the Settings page. Its tooltip shows the current shortcut (`Ctrl+,` by default).
- The title bar shows the running version and short commit hash next to the logo (`1.4.0 · f69a251`). Click it to copy `1.4.0+f69a251`, for example for a bug report.

### Fixed

- Clicking between Panes no longer flashes a white focus frame around the selected entry. The frame still shows when you move focus with the keyboard.

## 1.4.0 — 2026-10-10

### Added

- **Copilot** (opt-in, Settings › Copilot): GitHub Copilot inside Pollux, built on the GitHub Copilot SDK. The bundled Copilot CLI runs as a separate process and is the only part that talks to GitHub; Pollux itself stays offline. It signs in with your existing `copilot login` / `gh auth` credentials, follows your organization's Copilot policies and is not available in the Admin Instance.
- **Copilot Panel** (`Ctrl+Shift+I`, *Copilot: Toggle Panel*): a Chat next to the Panes with streamed Markdown, diffs, approvals, model picker and premium-request quota. Chats are saved and can be resumed.
- **Context**: the active Pane's folder and selection go along as removable chips; add more with `@` mentions or drag and drop. Copilot selection actions are in the command palette.
- **Agent Mode** (Interactive, Plan, Autopilot) and **Permission Mode** (Manual, Assisted, Allow All) per Chat, plus a per-Chat sandbox toggle where supported.
- **Guard Rules** always apply: blocked and always-ask shell commands, protected secrets and Pollux's own data, a Working Folder, and a Tainted Chat marker once untrusted content (Downloads, Inbox, Temp, archives, web) is involved. Every tool call is recorded in the Chat's Action Log with decision and reason.
- Copilot tools for Pollux: read folders and selection, run file operations and manage Bookmarks, behind the Guard Rules.
- Settings for a Copilot-only proxy, extra CA certificates and a custom CLI path.

### Fixed

- The default shortcuts of *Downloads: Show Downloads Stack* (`Ctrl+Shift+O`) and *Notes: New Note* (`Ctrl+Alt+M`) work; they were shown in Settings but never bound.
- Every command run from the command palette moves to the top of its list, including Notes, Inbox, Clipboard and Copilot selection actions.
- Switching Tabs no longer carries the selection of the closed or moved Tab over to the next one.

## 1.3.0 — 2026-10-09

### Added

- **Clipboard History** (opt-in, Settings › Clipboard). Pollux records the text, images and file lists you copy, encrypted with DPAPI on this PC only. Limits (size per Clip, at most 500 Clips or 30 days) are configurable; copies the source app marks as private (as most password managers do) and copies from processes on the exclusion list are not recorded; there is no other password-manager detection.
- **Clipboard Stack** (`Win+Alt+V`, or `--clipboard`, or the command palette): search Clips by text, file name or Kept Clip title (substring or word initials, substring matches first), filter by source app with `@app`, paste with `Enter` or only copy with `Shift+Enter`.
- **Kept Clips**: keep a Clip so it never rotates out, give it a title, and reorder Kept Clips with `Alt+↑/↓`. Clear History keeps them.
- **Win+V takeover** (opt-in): opens the Clipboard Stack instead of Windows' clipboard history. Turning it off, and `uninstall.ps1`, restore Windows' previous setting.
- **Ctrl+V creates a file**: in a folder, Ctrl+V with text or an image (and no files) on the clipboard creates a `.txt` or `.png` (can be turned off).
- Command palette: *Clipboard: Open Clipboard Stack*, *Clipboard: Clear History*, *Clipboard: Pause Capture*, *Clipboard: Resume Capture*.

### Fixed

- Clicking anywhere in a Pane makes it the active Pane (1.2.5).
- The tab bar keeps its height when the active Pane changes (1.2.5).
