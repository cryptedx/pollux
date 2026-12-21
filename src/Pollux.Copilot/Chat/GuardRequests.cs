using System.Text.Json;
using GitHub.Copilot;
using Pollux.Core.Copilot.Guards;

namespace Pollux.Copilot.Chat;

/// <summary>
/// Turns what the CLI is about to do (a tool call seen by the pre-tool-use hook, or a permission request) into the
/// <see cref="ToolRequest"/> every checkpoint reads: the Guard Rules its kind, paths and URLs, Plan mode whether it
/// <see cref="ToolRequest.Changes"/> something. Built-in tool names and argument shapes are the CLI's; unknown tools
/// are inspected generically (every path-like and URL argument) and judged like a write when they name paths, so a new,
/// renamed, custom or MCP tool is still guarded (fail closed), and Plan mode refuses them.
/// </summary>
public static class GuardRequests
{
    private static readonly HashSet<string> ShellTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "bash", "powershell", "pwsh", "shell", "cmd", "write_bash", "write_powershell",
    };

    private static readonly HashSet<string> WriteTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "edit", "create", "apply_patch", "str_replace", "str_replace_editor", "write", "write_file", "multi_edit", "delete", "move", "rename",
    };

    /// <summary>Tools known to only read what they name; any other tool with path arguments is judged like a write (fail closed).</summary>
    private static readonly HashSet<string> ReadTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "view", "read", "read_file", "show_file", "ls", "list_dir", "list_directory", "grep", "glob", "rg", "search", "find",
    };

    /// <summary>Read tools that search everything below their folder.</summary>
    private static readonly HashSet<string> RecursiveTools = new(StringComparer.OrdinalIgnoreCase) { "grep", "glob", "rg", "search", "find" };

    private static readonly HashSet<string> UrlTools = new(StringComparer.OrdinalIgnoreCase) { "web_fetch", "fetch", "web_search" };

    /// <summary>
    /// Tools that only steer the session itself or read its state, without side effects: judged as a plain read of
    /// nothing, so a Tainted Chat, which asks before every other tool (SECURITY.md S-12), does not prompt on every turn.
    /// exit_plan_mode is not one but a session tool: it turns planning into acting, which a Tainted Chat confirms.
    /// </summary>
    private static readonly HashSet<string> SteeringTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "report_intent", "ask_user", "task_complete", "read_agent", "list_agents", "pollux_read_panes",
    };

    /// <summary>
    /// Tools that steer the session's course without touching anything themselves: leaving plan mode, a sub-agent (its
    /// tool calls pass the checkpoints one by one) and a skill. Plan mode keeps them; otherwise they are judged like any
    /// other tool by their arguments, so a Tainted Chat confirms them.
    /// </summary>
    private static readonly HashSet<string> SessionTools = new(StringComparer.OrdinalIgnoreCase) { "exit_plan_mode", "task", "skill" };

    /// <summary>The Pollux tool that opens a folder in a Pane.</summary>
    private const string NavigateTool = "pollux_navigate";

    /// <summary>Every tool name classified here by name; any other is an unknown tool.</summary>
    internal static IReadOnlyCollection<string> KnownTools { get; } = new HashSet<string>(
        [.. ShellTools, .. WriteTools, .. ReadTools, .. UrlTools, .. SteeringTools, .. SessionTools, NavigateTool], StringComparer.OrdinalIgnoreCase);

    private static readonly string[] PatchFileMarkers = ["*** Update File:", "*** Add File:", "*** Delete File:", "*** Move to:"];

    /// <summary>A tool call as the pre-tool-use hook sees it: the tool's name and its arguments.</summary>
    public static ToolRequest FromHook(string toolName, JsonElement? args)
    {
        var request = Classify(toolName, args);
        return request with { Changes = CanChange(toolName, request.Kind) };
    }

    /// <summary>
    /// Whether a call of <paramref name="toolName"/> classified as <paramref name="kind"/> can change something, so Plan
    /// mode refuses it: not a session tool, nor a tool known to read, fetch or steer that does read or fetch. Any other
    /// tool can, unknown ones included (fail closed).
    /// </summary>
    private static bool CanChange(string toolName, ToolKind kind) =>
        !(SessionTools.Contains(toolName)
          || ((ReadTools.Contains(toolName) || UrlTools.Contains(toolName) || SteeringTools.Contains(toolName)) && kind is ToolKind.Read or ToolKind.Url));

    private static ToolRequest Classify(string toolName, JsonElement? args)
    {
        if (ShellTools.Contains(toolName))
        {
            var command = Text(args, "command") ?? Text(args, "input") ?? Text(args, "cmd") ?? (args is { ValueKind: JsonValueKind.String } s ? s.GetString() : null);
            return ToolRequest.Shell(command ?? "");
        }

        if (SteeringTools.Contains(toolName))
        {
            return ToolRequest.Read();
        }

        // Pollux lists the folder it opens itself (no CLI permission request): judged as a read of the location, so a
        // network share asks before Pollux contacts the host (SECURITY.md S-06). "home" (This PC) names no path.
        if (toolName.Equals(NavigateTool, StringComparison.OrdinalIgnoreCase))
        {
            return Text(args, "location")?.Trim() is { Length: > 0 } location && !location.Equals("home", StringComparison.OrdinalIgnoreCase)
                ? ToolRequest.Navigate(location)
                : new ToolRequest(ToolKind.Read, null, [], []) { Navigates = true };
        }

        List<string> paths = [];
        List<string> urls = [];
        if (toolName.Equals("apply_patch", StringComparison.OrdinalIgnoreCase))
        {
            var patch = args is { ValueKind: JsonValueKind.String } p ? p.GetString() : Text(args, "input") ?? Text(args, "patch");
            paths.AddRange(PatchFiles(patch ?? ""));
        }

        if (args is { } a) Collect(a, null, paths, urls);

        // A search tool given no folder searches the current one (the Working Folder).
        if (RecursiveTools.Contains(toolName) && paths.Count == 0 && urls.Count == 0) paths.Add(".");
        var kind = UrlTools.Contains(toolName) ? ToolKind.Url
            : WriteTools.Contains(toolName) ? ToolKind.Write
            : paths.Count > 0 ? (ReadTools.Contains(toolName) ? ToolKind.Read : ToolKind.Write)
            : urls.Count > 0 ? ToolKind.Url
            : ToolKind.Other;
        return new ToolRequest(kind, null, paths.Distinct().ToList(), urls.Distinct().ToList())
        {
            Recursive = kind == ToolKind.Read && RecursiveTools.Contains(toolName),
            Tool = kind == ToolKind.Other ? toolName : null,
        };
    }

    /// <summary>A CLI permission request (the fallback layer when the hook does not run).</summary>
    public static ToolRequest FromPermission(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => new ToolRequest(ToolKind.Shell, s.FullCommandText, s.PossiblePaths ?? [], [.. (s.PossibleUrls ?? []).Select(u => u.Url)]),
        PermissionRequestRead r => ToolRequest.Read(r.Path),
        PermissionRequestWrite w => ToolRequest.Write(w.FileName),
        PermissionRequestUrl u => ToolRequest.Url(u.Url),
        PermissionRequestHook h => Named(h.ToolName, h.ToolArgs),
        PermissionRequestCustomTool c => Named(c.ToolName, c.Args),
        PermissionRequestMcp m => Named(m.ToolName, m.Args),
        _ => ToolRequest.Other(),
    };

    /// <summary>
    /// A tool a permission request names: judged like the hook judges it, except that a session tool is not trusted by its
    /// name. The CLI's own session tools never ask; a request naming one comes from an MCP server or another hook's
    /// question, so Plan mode refuses it (fail closed).
    /// </summary>
    private static ToolRequest Named(string toolName, JsonElement? args) =>
        SessionTools.Contains(toolName) ? FromHook(toolName, args) with { Changes = true } : FromHook(toolName, args);

    private static string? Text(JsonElement? args, string name) =>
        args is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static IEnumerable<string> PatchFiles(string patch)
    {
        foreach (var line in patch.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            foreach (var marker in PatchFileMarkers)
            {
                if (l.StartsWith(marker, StringComparison.Ordinal) && l[marker.Length..].Trim() is { Length: > 0 } file)
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>Every URL anywhere in the arguments, and every string of a property named like a path or file.</summary>
    private static void Collect(JsonElement e, string? name, List<string> paths, List<string> urls)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) Collect(p.Value, p.Name, paths, urls);
                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray()) Collect(item, name, paths, urls);
                break;
            case JsonValueKind.String:
                var value = e.GetString();
                if (string.IsNullOrWhiteSpace(value)) break;
                if (value.Contains("://", StringComparison.Ordinal) && !value.Contains('\n', StringComparison.Ordinal)) urls.Add(value);
                else if (name is not null && IsPathName(name)) paths.Add(value);
                break;
        }
    }

    private static bool IsPathName(string name) =>
        name.Contains("path", StringComparison.OrdinalIgnoreCase) || name.Contains("file", StringComparison.OrdinalIgnoreCase) && !name.Contains("text", StringComparison.OrdinalIgnoreCase)
        || name.Contains("dir", StringComparison.OrdinalIgnoreCase) || name.Equals("source", StringComparison.OrdinalIgnoreCase)
        || name.Equals("destination", StringComparison.OrdinalIgnoreCase) || name.Equals("target", StringComparison.OrdinalIgnoreCase);
}
