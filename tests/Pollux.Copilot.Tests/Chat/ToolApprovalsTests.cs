using GitHub.Copilot;
using Pollux.Copilot.Chat;

namespace Pollux.Copilot.Tests.Chat;

[TestClass]
public sealed class ToolApprovalsTests
{
    [TestMethod]
    public void FileWriteShowsThePathAndTheDiff()
    {
        var request = ToolApprovals.Describe("t1", new PermissionRequestWrite
        {
            CanOfferSessionApproval = false,
            Diff = "--- a/notes.txt\n+++ b/notes.txt\n-old\n+new",
            FileName = @"C:\work\notes.txt",
            Intention = "Update the notes",
        });

        Assert.AreEqual(new ToolApprovalRequest("t1", "write", "Update the notes", @"C:\work\notes.txt", "--- a/notes.txt\n+++ b/notes.txt\n-old\n+new"), request);
    }

    [TestMethod]
    public void UrlAccessShowsTheUrl()
    {
        var request = ToolApprovals.Describe("t2", new PermissionRequestUrl { Intention = "", Url = "https://example.com/x" });

        Assert.AreEqual(new ToolApprovalRequest("t2", "url", "Open a URL", "https://example.com/x"), request);
    }

    [TestMethod]
    public async Task PromptsAreAnsweredOnceEach()
    {
        var asked = new List<ToolApprovalRequest>();
        var approvals = new ToolApprovals(asked.Add);

        var first = approvals.AskAsync(new ToolApprovalRequest("", "shell", "Run", "dir"));
        var second = approvals.AskAsync(new ToolApprovalRequest("", "shell", "Run", "del x"));

        Assert.AreNotEqual(asked[0].Id, asked[1].Id);
        Assert.IsTrue(approvals.Answer(asked[1].Id, approved: true));
        Assert.IsFalse(approvals.Answer(asked[1].Id, approved: false), "An answered prompt cannot be answered again.");
        Assert.IsFalse(approvals.Answer("unknown", approved: true));
        Assert.IsTrue(await second);
        Assert.IsFalse(first.IsCompleted);
    }

    [TestMethod]
    public void AnIdFromOneChatDoesNotAnswerAPromptOfAnother()
    {
        // S-30: ids are bound to their Chat, so the first prompt of Chat A and of Chat B never share an id.
        var askedA = new List<ToolApprovalRequest>();
        var askedB = new List<ToolApprovalRequest>();
        var chatA = new ToolApprovals(askedA.Add);
        var chatB = new ToolApprovals(askedB.Add);

        _ = chatA.AskAsync(new ToolApprovalRequest("", "shell", "Run", "dir"));
        var b = chatB.AskAsync(new ToolApprovalRequest("", "shell", "Run", "del x"));

        Assert.AreNotEqual(askedA[0].Id, askedB[0].Id);
        Assert.IsFalse(chatB.Answer(askedA[0].Id, approved: true), "Chat B does not know Chat A's prompt.");
        Assert.IsFalse(b.IsCompleted);
        Assert.IsTrue(chatB.Answer(askedB[0].Id, approved: false));
    }
}
