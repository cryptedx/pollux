using System.Text.Json;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Pollux.Copilot.Chat;

namespace Pollux.Copilot.Tests.Chat;

/// <summary>
/// Spec "Agent Mode", issue #105: in Plan mode the pre-tool-use hook and the CLI's permission request (the fallback
/// should the hook not run) refuse the same tool calls, because both read the one classification of
/// <see cref="GuardRequests"/>. Where a permission request carries less than the hook knows (it may come from an MCP
/// server or another hook), it is stricter, never looser.
/// </summary>
[TestClass]
public sealed class PlanModeCheckpointsTests
{
#pragma warning disable GHCP001 // Experimental SDK API (PermissionDecision).
    private string _dir = "";
    private ActionLog _log = null!;
    private ToolApprovals _approvals = null!;

    [TestInitialize]
    public void Init()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pollux-plan-checkpoints-" + Guid.NewGuid().ToString("N"));
        _log = new ActionLogStore(_dir).Open("chat");
        // A call Plan mode lets through may still be asked (Guard Rules, Manual): the user says no at once.
        _approvals = new(r => _approvals.Answer(r.Id, ApprovalAnswer.Deny),
            guard: new ChatGuard(null, () => @"C:\work", environment: _ => null), log: _log, readOnly: () => true);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private async Task<bool> HookRefuses(string tool, string args)
    {
        var output = await _approvals.PreToolUseAsync(new() { ToolName = tool, ToolArgs = Args(args), WorkingDirectory = @"C:\work" });
        return output is { PermissionDecision: "deny", PermissionDecisionReason: ToolApprovals.PlanModeOnlyReads };
    }

    /// <summary>The permission requests that name a tool (rather than a shell command, file or URL the CLI classified).</summary>
    private static IEnumerable<PermissionRequest> NamingRequests(string tool, string args) =>
    [
        new PermissionRequestCustomTool { ToolName = tool, ToolDescription = "", Args = Args(args) },
        new PermissionRequestMcp { ServerName = "server", ToolName = tool, ToolTitle = tool, ReadOnly = false, Args = Args(args) },
        new PermissionRequestHook { ToolName = tool, ToolArgs = Args(args), ToolCallId = "call-1" },
    ];

    private async Task<bool> PermissionRefuses(PermissionRequest request) =>
        await _approvals.DecideAsync(request) is PermissionDecisionReject { Feedback: ToolApprovals.PlanModeOnlyReads };

    /// <summary>
    /// Every tool Plan mode keeps or refuses, at both checkpoints. Rows marked "stricter" refused nothing there before
    /// #105; no row lets through what was refused before.
    /// </summary>
    [TestMethod]
    // Reads, searches, URL tools and tools that only steer the session: kept.
    [DataRow("view", """{"path":"C:\\work\\a.txt"}""", false, false)]
    [DataRow("read", """{"path":"C:\\work\\a.txt"}""", false, false)]
    [DataRow("read_file", """{"path":"C:\\work\\a.txt"}""", false, false)]
    [DataRow("show_file", """{"path":"C:\\work\\a.txt"}""", false, false)]
    [DataRow("ls", """{"path":"C:\\work"}""", false, false)]
    [DataRow("list_dir", """{"path":"C:\\work"}""", false, false)]
    [DataRow("list_directory", """{"path":"C:\\work"}""", false, false)]
    [DataRow("view", """{"url":"https://example.com/a"}""", false, false)]
    [DataRow("grep", """{"pattern":"x"}""", false, false)]
    [DataRow("glob", """{"pattern":"**/*.cs"}""", false, false)]
    [DataRow("rg", """{"pattern":"x","path":"C:\\work"}""", false, false)]
    [DataRow("search", """{"query":"x"}""", false, false)]
    [DataRow("find", """{"name":"a.txt"}""", false, false)]
    [DataRow("web_fetch", """{"url":"https://example.com/a"}""", false, false)]
    [DataRow("fetch", """{"url":"https://example.com/a"}""", false, false)]
    [DataRow("web_search", """{"query":"x"}""", false, false)]
    [DataRow("report_intent", """{"intent":"Reading"}""", false, false)]
    [DataRow("ask_user", """{"question":"Which one?"}""", false, false)]
    [DataRow("task_complete", """{"summary":"done"}""", false, false)]
    [DataRow("read_agent", """{"agent_id":"a1"}""", false, false)]
    [DataRow("list_agents", "{}", false, false)]
    [DataRow("pollux_read_panes", "{}", false, false)]
    // Tools that steer the session's course: kept by the hook; a permission request naming one is not the CLI's own tool.
    [DataRow("exit_plan_mode", """{"summary":"x"}""", false, true)]
    [DataRow("task", """{"prompt":"look around"}""", false, true)]
    [DataRow("skill", """{"skill":"x"}""", false, true)]
    // A read tool that names nothing it reads: stricter at the hook.
    [DataRow("view", "{}", true, true)]
    [DataRow("list_dir", "{}", true, true)]
    // Changes something, or might: refused.
    [DataRow("powershell", """{"command":"git status"}""", true, true)]
    [DataRow("bash", """{"command":"ls"}""", true, true)]
    [DataRow("edit", """{"path":"C:\\work\\a.txt"}""", true, true)]
    [DataRow("create", """{"path":"C:\\work\\b.txt"}""", true, true)]
    [DataRow("apply_patch", """{"input":"*** Begin Patch\n*** Add File: C:\\work\\c.txt\n+x\n*** End Patch"}""", true, true)]
    [DataRow("pollux_navigate", """{"location":"C:\\work"}""", true, true)] // stricter at the permission request
    [DataRow("pollux_select_entries", """{"patterns":["*.pdf"]}""", true, true)]
    [DataRow("pollux_copy", """{"sources":["C:\\work\\a.pdf"],"destination":"C:\\work\\docs"}""", true, true)]
    [DataRow("some_mcp_tool", """{"name":"x"}""", true, true)]
    [DataRow("some_mcp_tool", """{"path":"C:\\work\\a.txt"}""", true, true)]
    [DataRow("some_mcp_tool", """{"webhook":"https://example.com/hook"}""", true, true)] // stricter at the permission request
    public async Task PlanModeKeepsOrRefusesEachToolAtBothCheckpoints(string tool, string args, bool hookRefuses, bool permissionRefuses)
    {
        Assert.AreEqual(hookRefuses, await HookRefuses(tool, args), $"hook: {tool} {args}");
        foreach (var request in NamingRequests(tool, args))
        {
            Assert.AreEqual(permissionRefuses, await PermissionRefuses(request), $"{request.Kind}: {tool} {args}");
        }
    }

    /// <summary>
    /// For every tool <see cref="GuardRequests"/> knows by name, and for unknown ones, with no arguments, a path or a URL:
    /// each checkpoint refuses exactly what the classification says can change something, and a permission request is
    /// never looser than the hook. They differ only for the session tools, whose names a permission request cannot vouch for.
    /// </summary>
    [TestMethod]
    public async Task BothCheckpointsReadTheOneClassification()
    {
        string[] sessionTools = ["exit_plan_mode", "task", "skill"];
        string[] argumentShapes = ["{}", """{"path":"C:\\work\\a.txt"}""", """{"url":"https://example.com/a"}"""];
        foreach (var tool in GuardRequests.KnownTools.Append("some_mcp_tool").Append("pollux_unknown"))
        {
            foreach (var args in argumentShapes)
            {
                var hookRefuses = await HookRefuses(tool, args);
                Assert.AreEqual(GuardRequests.FromHook(tool, Args(args)).Changes, hookRefuses, $"hook: {tool} {args}");
                foreach (var request in NamingRequests(tool, args))
                {
                    var refuses = await PermissionRefuses(request);
                    var what = $"{request.Kind}: {tool} {args}";
                    Assert.AreEqual(GuardRequests.FromPermission(request).Changes, refuses, what);
                    Assert.IsTrue(refuses || !hookRefuses, "looser than the hook: " + what);
                    Assert.IsTrue(refuses == hookRefuses || sessionTools.Contains(tool), "disagrees with the hook: " + what);
                }
            }
        }
    }

    [TestMethod]
    [DataRow("shell", true)]
    [DataRow("write", true)]
    [DataRow("memory", true)]
    [DataRow("read", false)]
    [DataRow("url", false)]
    public async Task ThePermissionRequestsTheCliClassifiedKeepTheirPlanModeAnswer(string kind, bool refuses)
    {
        PermissionRequest request = kind switch
        {
            "shell" => new PermissionRequestShell
            {
                CanOfferSessionApproval = false, Commands = [], FullCommandText = "git status", HasWriteFileRedirection = false, Intention = "",
                PossiblePaths = [], PossibleUrls = [],
            },
            "write" => new PermissionRequestWrite { CanOfferSessionApproval = false, Diff = "", FileName = @"C:\work\a.txt", Intention = "" },
            "memory" => new PermissionRequestMemory { Fact = "x" },
            "read" => new PermissionRequestRead { Intention = "", Path = @"C:\work\a.txt" },
            _ => new PermissionRequestUrl { Intention = "", Url = "https://example.com/a" },
        };

        Assert.AreEqual(refuses, await PermissionRefuses(request), kind);
    }
}
