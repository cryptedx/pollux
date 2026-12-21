using System.Text.Json;
using GitHub.Copilot;
using Pollux.Copilot.Chat;

namespace Pollux.Copilot.Tests.Chat;

/// <summary>
/// Audit lead copilot-guard:allow-for-chat-key-shared-by-all-other-kind-tools: "Allow for this Chat" promises the same
/// request again, but requests of kind Other (no path or URL in the arguments) all share one key.
/// </summary>
[TestClass]
public sealed class AllowForChatKeyTests
{
#pragma warning disable GHCP001 // Experimental SDK API (PermissionRequest).
    private static PermissionRequestCustomTool Tool(string name, string argsJson) => new()
    {
        ToolName = name, ToolDescription = "", Args = JsonDocument.Parse(argsJson).RootElement.Clone(),
    };

    [TestMethod]
    public async Task AllowForThisChatOnOneToolDoesNotApproveADifferentToolWithoutAPath()
    {
        var asked = new List<ToolApprovalRequest>();
        ToolApprovals approvals = null!;
        approvals = new ToolApprovals(r =>
        {
            asked.Add(r);
            approvals.Answer(r.Id, ApprovalAnswer.AllowForChat);
        });

        await approvals.DecideAsync(Tool("demo_tool_a", """{"x":1}"""));
        Assert.AreEqual(1, asked.Count, "the first call is asked");
        Assert.IsTrue(asked[0].CanAllowForChat, "and may be allowed for the Chat");

        await approvals.DecideAsync(Tool("demo_tool_b", """{"y":"z"}"""));

        Assert.AreEqual(2, asked.Count, "a different tool with different arguments is a different request and is asked again");
    }

    [TestMethod]
    public async Task AllowForThisChatStillCoversTheSameToolCallAgain()
    {
        var asked = new List<ToolApprovalRequest>();
        ToolApprovals approvals = null!;
        approvals = new ToolApprovals(r =>
        {
            asked.Add(r);
            approvals.Answer(r.Id, ApprovalAnswer.AllowForChat);
        });

        await approvals.DecideAsync(Tool("demo_tool_a", """{"x":1}"""));
        await approvals.DecideAsync(Tool("demo_tool_a", """{"x":1}"""));

        Assert.AreEqual(1, asked.Count, "the identical request is not asked twice");
    }
#pragma warning restore GHCP001
}
