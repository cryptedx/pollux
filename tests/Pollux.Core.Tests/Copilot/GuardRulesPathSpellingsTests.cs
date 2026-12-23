using Pollux.Core.Copilot.Guards;

namespace Pollux.Core.Tests.Copilot;

/// <summary>Protected secrets in spellings only some shells read (SECURITY.md S-36).</summary>
[TestClass]
public sealed class GuardRulesPathSpellingsTests
{
    private static readonly GuardContext Context = new(@"C:\repos\app", false, name => name switch
    {
        "USERPROFILE" => @"C:\Users\marko",
        "APPDATA" => @"C:\Users\marko\AppData\Roaming",
        "LOCALAPPDATA" => @"C:\Users\marko\AppData\Local",
        _ => null,
    });

    private static void AssertDecision(GuardDecision expected, string command)
    {
        var verdict = new GuardRules().Evaluate(ToolRequest.Shell(command), Context);
        Assert.AreEqual(expected, verdict.Decision, $"{command}: {verdict.Reason}");
    }

    [TestMethod]
    [DataRow("cat .en\\v")]
    [DataRow("cat sub/.en\\v")]
    [DataRow("cat ~/.s\\sh/config")]
    [DataRow("cat ~/.ss\\h/id_x.pub")]
    [DataRow("cat server.k\\ey")]
    [DataRow("cat id\\_rsa")]
    [DataRow("cat .en$@v")]
    [DataRow("cat .en$*v")]
    [DataRow("cat .en$1v")]
    [DataRow("cat $'.env'")]
    [DataRow("cat $@.env")]
    [DataRow("cat $1.env")]
    [DataRow("cat .[[:alpha:]]nv")]
    [DataRow("cat .{env,x}")]
    [DataRow("cat .e{n,x}v")]
    [DataRow("cat {a,.env}")]
    [DataRow("cat {a,.{x,env}}")]
    [DataRow("cat .en{v..v}")]
    [DataRow("cat ~/.{aws,x}/credentials")]
    [DataRow("cat <.en\\v")]
    [DataRow("echo x >.en\\v")]
    [DataRow("Get-Content a,.env")]
    [DataRow("Get-Content -Path a,.env")]
    [DataRow("bash -c 'cat .en\\v'")]
    [DataRow("bash -c \"cat .{env,x}\"")]
    [DataRow("dd if=.en\\v of=x")]
    [DataRow("gc FileSystem::.env")]
    [DataRow("gc Microsoft.PowerShell.Core\\FileSystem::.env")]
    [DataRow("gc FileSystem::C:\\Users\\marko\\.ssh\\config")]
    [DataRow("gc ‘.env’")]
    [DataRow("gc “.env”")]
    [DataRow("gc –Path:.env")]
    [DataRow("gc —Path:.env")]
    [DataRow("gc 'a b',.env")]
    [DataRow("cat .en$!v")]
    [DataRow("cat .{env,\"x y\"}")]
    [DataRow("cat .{env,x\\ y}")]
    [DataRow("cat .[]e]nv")]
    [DataRow("cat .[!a]nv")]
    [DataRow("cat .[!]a]nv")]
    [DataRow("cat .[[.e.]]nv")]
    [DataRow("cat .[[=e=]]nv")]
    [DataRow("cat ~marko/.ssh/config")]
    [DataRow("cat /c/Users/marko/.ssh/config")]
    [DataRow("cat /mnt/c/Users/marko/.ssh/config")]
    [DataRow("wsl cat /mnt/c/Users/marko/.ssh/config")]
    [DataRow("cat /cygdrive/c/Users/marko/.aws/credentials")]
    [DataRow("type C:.env")]
    public void OtherSpellingsOfSecretsAreBlocked(string command) => AssertDecision(GuardDecision.Deny, command);

    [TestMethod]
    [DataRow("cat .\\env")]
    [DataRow("Write-Host $item.Key")]
    [DataRow("type .en%OS:~0,0%v")]
    [DataRow("cat \\.\\e\\n\\v")]
    [DataRow("cat sub/.\\env")]
    [DataRow("cat $'\\x2eenv'")]
    [DataRow("cat $'\\056env'")]
    [DataRow("cat x{1,2}{1,2}{1,2}{1,2}{1,2}{1,2}{1,2}{1,2}{1,2}")]
    public void WhatMayNameASecretIsAsked(string command) => AssertDecision(GuardDecision.Ask, command);

    [TestMethod]
    [DataRow("Get-Content .\\src\\a.cs")]
    [DataRow("Get-ChildItem .\\*.cs")]
    [DataRow("cat src\\events\\a.cs")]
    [DataRow("cat .\\README.md")]
    [DataRow("cat src/{a,b}.cs")]
    [DataRow("mkdir -p out/{bin,obj}")]
    [DataRow("git commit -m \"handle .env\"")]
    [DataRow("git commit -m \"Support .npmrc, .env and more\"")]
    [DataRow("git commit -m \"Fix id_rsa\"")]
    [DataRow("git commit -m \"Use ~/.ssh\"")]
    [DataRow("echo \"see .env\"")]
    [DataRow("git log --grep \"load .env\"")]
    [DataRow("Get-Content .\\environment.ts")]
    [DataRow("Get-Content .\\env.md")]
    [DataRow("Get-ChildItem .\\environments")]
    [DataRow(".\\env.ps1")]
    [DataRow(".\\env\\Scripts\\activate")]
    [DataRow("python .\\env.py")]
    [DataRow("echo '[{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2},{\"a\":1,\"b\":2}]' > a.json")]
    [DataRow("date +%H:%M:%S")]
    [DataRow("$k = $h.Key")]
    [DataRow("Get-ChildItem | Where-Object { $_.Name -eq 'x' -and $_.Key }")]
    [DataRow("touch f{1..3}.txt")]
    [DataRow("Get-Content a.cs,b.cs")]
    [DataRow("grep \"a\\.b\" src/a.cs")]
    [DataRow("awk '{print $1}' a.txt")]
    [DataRow("git log --format=%h,%s")]
    [DataRow("type docs\\env.md")]
    public void OrdinaryPathsStayAllowed(string command) => AssertDecision(GuardDecision.Allow, command);
}
