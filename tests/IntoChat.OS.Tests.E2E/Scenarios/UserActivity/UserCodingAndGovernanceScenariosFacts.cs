using System.Text.Json;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Passenger;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.UserActivity;

[Collection(LiveMcpScenariosCollection.Name)]
public sealed class UserCodingAndGovernanceScenariosFacts(LiveOsMcpFixture fixture)
{
    [Fact]
    public async Task S19_PassengerIdeOpensAndSearchesWorkspaceSymbols()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var openDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client,
            typeof(IPassengerIde).FullName!,
            $"{fixture.Scope}/{IPassengerIde.DefaultKey}",
            nameof(IPassengerIde.Open),
            new { },
            ct);
        Assert.True(openDoc.RootElement.GetProperty("connected").GetBoolean(), openDoc.RootElement.GetRawText());
        Assert.True(openDoc.RootElement.GetProperty("toolCount").GetInt32() > 0);
    }

    [Fact]
    public async Task S20_PassengerIdeListsSemanticAndBuildTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var toolsDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client,
            typeof(IPassengerIde).FullName!,
            $"{fixture.Scope}/{IPassengerIde.DefaultKey}",
            nameof(IPassengerIde.ListTools),
            new { },
            ct);
        Assert.Equal(JsonValueKind.Array, toolsDoc.RootElement.ValueKind);
        var names = toolsDoc.RootElement.EnumerateArray().Select(static e => e.GetProperty("name").GetString()).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("workspace", names);
        Assert.Contains("find_symbol", names);
        Assert.Contains("diagnostics", names);
    }

    [Fact]
    public async Task S21_CodebaseSessionOpensAndListsTasks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var viewDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "codebase_view", null, ct);
        Assert.True(viewDoc.RootElement.ValueKind == JsonValueKind.Object);

        using var tasksDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "codebase_tasks", null, ct);
        Assert.True(tasksDoc.RootElement.ValueKind == JsonValueKind.Array);
    }

    [Fact]
    public void S22_HardGuardBlocksProtectedSecretAndTraversalWrites()
    {
        var envBlock = ToolApprovalGuards.EvaluatePathHardGuard(".env");
        var sshBlock = ToolApprovalGuards.EvaluatePathHardGuard("~/.ssh/id_ed25519");
        var traversalBlock = ToolApprovalGuards.EvaluatePathHardGuard("../../outside/secrets.txt");
        var destructiveBlock = ToolApprovalGuards.EvaluateHardGuard("os_shell_run", "git reset --hard HEAD~1", null);
        var safeWrite = ToolApprovalGuards.EvaluatePathHardGuard("src/Feature/Widget.cs");

        Assert.NotNull(envBlock);
        Assert.NotNull(sshBlock);
        Assert.NotNull(traversalBlock);
        Assert.NotNull(destructiveBlock);
        Assert.Null(safeWrite);
    }

    [Fact]
    public void S23_PipedReadOnlyCliCommandsPassZeroFrictionApproval()
    {
        Assert.True(ToolApprovalGuards.IsReadOnlyShellCommand("ilspycmd Foo.dll | Select-String Bar"));
        Assert.True(ToolApprovalGuards.IsReadOnlyShellCommand("git status | Select-Object -First 5"));
        Assert.True(ToolApprovalGuards.IsReadOnlyShellCommand("git log -n 5 | grep fix"));

        Assert.False(ToolApprovalGuards.IsReadOnlyShellCommand("git status > out.txt"));
        Assert.False(ToolApprovalGuards.IsReadOnlyShellCommand("Get-ChildItem | Out-File list.txt"));
        Assert.False(ToolApprovalGuards.IsReadOnlyShellCommand("git reset --hard"));
    }

    [Fact]
    public async Task S24_BehaviorHostInspectsReactiveCSharpScriptCapabilities()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        const string scriptId = "reactive-budget-watcher";
        const string source = """
            using IntoChat.OS.Modules.AI.Memory;

            var memory = Brain.Get<IMemory>();
            await memory.CaptureEpisode("reactive-budget-watcher", "verified-capability-ast", importance: 2);
            """;

        using var inspectDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client,
            typeof(IBehaviorHost).FullName!,
            $"{fixture.Scope}/{IBehaviorHost.DefaultKey}",
            nameof(IBehaviorHost.InspectCapabilities),
            new { scriptId, csharpSource = source },
            ct);

        Assert.True(inspectDoc.RootElement.GetProperty("isValid").GetBoolean(), inspectDoc.RootElement.GetRawText());
        Assert.False(string.IsNullOrWhiteSpace(inspectDoc.RootElement.GetProperty("sha256").GetString()));
    }
}
