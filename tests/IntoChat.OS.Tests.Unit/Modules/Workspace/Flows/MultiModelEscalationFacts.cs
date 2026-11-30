using DigitalBrain;
using DigitalBrain.Flows;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// Frontier escalation is a seat's model: when every seat has ended and a candidate's build is still red, the run reseats that
// candidate once on the keyed frontier model (a FlowStep with phase frontier-escalation). Without a keyed frontier, or with the
// switch off, there is no reseat and the run ends with the red build's reason.
public sealed class MultiModelEscalationFacts : IDisposable
{
    private const string Calculator = "code/Calculator.cs";
    // A catalogued tool-capable Anthropic model: with no provider keyed on this host the seat's turns on it still reach the scripted
    // host client.
    private static readonly string Frontier = KnownModels.All
        .First(static c => c.Provider == AiProvider.Anthropic && (c.Can & (Abilities.Text | Abilities.Tools)) == (Abilities.Text | Abilities.Tools))
        .Id.Value;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "intochat-escalation-" + Guid.NewGuid().ToString("N")[..8]);

    private static readonly string Broken = EngineerSpecialistHost.Calculator("    public static int Divide(int a, int b) => a - b;");

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) { return; }
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Red while the worktree's Divide subtracts.
    private static EngineerSpecialistHost.GreenBuild RedWhileSubtracting() => new()
    {
        Fails = static tree => File.ReadAllText(Path.Combine(tree, "code", "Calculator.cs")).Contains("a - b", StringComparison.Ordinal),
    };

    // The local seat leaves the build red and ends its turn.
    private static EngineerSpecialistScript LocalTurnLeavesItRed(string runKey)
        => new EngineerSpecialistScript(runKey)
            .WriteFile(0, Calculator, Broken).Commit(0, "Added Divide.").Build(0)
            .Done("The build is still red.");

    private IReadOnlyList<FlowStep> Steps(EngineerSpecialistHost host, string flowId)
        => [.. host.Os.Journal(EngineerSpecialistHost.Brain).Signals(NeuronId.Parse(flowId)).Select(static s => s.Signal).OfType<FlowStep>()];

    private static async Task<AgentRun[]> SeatRuns(EngineerSpecialistHost host, string runKey)
        => (await host.Os.Get<IConversation>(new NeuronId(EngineerSpecialistHost.Brain, AgentStepOptions.DefaultConversationType, EngineerSpecialist.SeatKey(runKey, 0))).Read()).Runs;

    [Fact]
    public async Task ACandidateLeftRedIsReseatedOnceOnTheFrontierModelWhichRepairsIt()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "frontier"));
        var script = LocalTurnLeavesItRed("escalate01")
            // The frontier seat's turn: it reads why, fixes Divide and asks for approval.
            .ReplaceInFile(0, Calculator, "a - b", "a / b").Commit(0, "Divide divides.")
            .Build(0).VerifyLive(0).SelfReview(0).RequestApproval(0)
            .Done("Fixed Divide on the frontier model.");
        var frontier = new KeyedFrontier(Frontier);
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, RedWhileSubtracting(), new EngineerSpecialistHost.GreenLive(),
            More: services => services.AddSingleton<IModelRoleClients>(frontier)));

        var flowId = await host.Start("Add Divide to Calculator");
        var waiting = await host.Settled(flowId);

        Assert.True(waiting is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.ApprovalGate }, host.Describe(waiting));
        script.Script.ShouldBeFinished();
        Assert.Equal(1, frontier.Resolved);

        var escalation = Assert.Single(Steps(host, flowId), static s => s.Detail?.StartsWith(EngineerFlow.FrontierEscalationPhase, StringComparison.Ordinal) == true);
        Assert.Equal(EngineerFlow.Work, escalation.Step);
        Assert.Equal($"{EngineerFlow.FrontierEscalationPhase}: candidate 0 reseated on frontier model '{Frontier}'.", escalation.Detail);

        // The same conversation, two runs: the local one left the build red, the reseated one ran on the frontier model.
        var runs = await SeatRuns(host, "escalate01");
        Assert.Equal(2, runs.Length);
        Assert.NotEqual(Frontier, runs[0].Model?.Model);
        Assert.Equal(Frontier, runs[1].Model?.Model);
        Assert.Contains("left this candidate red", runs[1].UserText, StringComparison.Ordinal);
        Assert.Contains("1 test failed", runs[1].UserText, StringComparison.Ordinal);

        var run = await host.Run(flowId);
        Assert.Equal([0], run.EscalatedCandidates);
        var winner = Assert.Single(run.Instances);
        Assert.True(winner.Build?.Succeeded);
        Assert.Equal(1, winner.FailedBuilds);
        Assert.EndsWith(":" + winner.Commit!.Commit.Value, waiting.ConfirmationPlanId, StringComparison.Ordinal);
        await host.Flows.Cancel(flowId, "test cleanup", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AFrontierSeatThatAlsoLeavesItRedIsNotReseatedAgainAndTheRunEndsWithTheBuildFailure()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "twice"));
        var script = LocalTurnLeavesItRed("escalate02")
            .Build(0).Done("Still red on the frontier model.");
        var frontier = new KeyedFrontier(Frontier);
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, RedWhileSubtracting(), new EngineerSpecialistHost.GreenLive(),
            More: services => services.AddSingleton<IModelRoleClients>(frontier)));

        var flowId = await host.Start("Add Divide to Calculator");
        var failed = await host.Settled(flowId);

        Assert.True(failed.Status == FlowStatus.Failed, host.Describe(failed));
        script.Script.ShouldBeFinished();
        Assert.Contains("1 test failed", failed.Detail, StringComparison.Ordinal);
        Assert.Single(Steps(host, flowId), static s => s.Detail?.StartsWith(EngineerFlow.FrontierEscalationPhase, StringComparison.Ordinal) == true);
        Assert.Equal(1, frontier.Resolved);
        Assert.DoesNotContain(EngineerFlow.ApprovalGate, failed.Done);
    }

    [Fact]
    public async Task WithoutAKeyedFrontierModelThereIsNoReseatAndTheRunEndsWithTheRedBuild()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "unkeyed"));
        // The real model roles of a host with no cloud provider keyed.
        var script = LocalTurnLeavesItRed("escalate03");
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, RedWhileSubtracting(), new EngineerSpecialistHost.GreenLive()));

        var flowId = await host.Start("Add Divide to Calculator");
        var failed = await host.Settled(flowId);

        Assert.True(failed.Status == FlowStatus.Failed, host.Describe(failed));
        script.Script.ShouldBeFinished();
        Assert.Contains("1 test failed", failed.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Steps(host, flowId), static s => s.Detail?.Contains(EngineerFlow.FrontierEscalationPhase, StringComparison.Ordinal) == true);
        Assert.Single(await SeatRuns(host, "escalate03"));
        Assert.Empty((await host.Run(flowId)).EscalatedCandidates);
    }

    [Fact]
    public async Task TheEscalationSwitchTurnsTheReseatOff()
    {
        var (_, _, workTree) = EngineerSpecialistHost.Repository(Path.Combine(_root, "off"));
        var script = LocalTurnLeavesItRed("escalate04");
        var frontier = new KeyedFrontier(Frontier);
        await using var host = EngineerSpecialistHost.Start(script, new(workTree, RedWhileSubtracting(), new EngineerSpecialistHost.GreenLive(),
            Settings: new Dictionary<string, string?> { ["IntoChatOS:Coder:EscalateToFrontier"] = "false" },
            More: services => services.AddSingleton<IModelRoleClients>(frontier)));

        var flowId = await host.Start("Add Divide to Calculator");
        var failed = await host.Settled(flowId);

        Assert.True(failed.Status == FlowStatus.Failed, host.Describe(failed));
        script.Script.ShouldBeFinished();
        Assert.Equal(0, frontier.Resolved);
        Assert.DoesNotContain(Steps(host, flowId), static s => s.Detail?.Contains(EngineerFlow.FrontierEscalationPhase, StringComparison.Ordinal) == true);
        Assert.Single(await SeatRuns(host, "escalate04"));
    }

    [Fact]
    public void TheSwitchIsReadFromConfigurationAndIsOnByDefault()
    {
        Assert.True(EngineerSpecialistOptions.Bind(null).EscalateToFrontierOnRepeatedFailure);
        Assert.False(EngineerSpecialistOptions.Bind(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IntoChatOS:Coder:EscalateToFrontier"] = "false" })
            .Build()).EscalateToFrontierOnRepeatedFailure);
        Assert.Equal(Frontier, EngineerSpecialist.For("r1", 0, 1, new ModelSelection(Frontier)).Model?.Model);
        Assert.Null(EngineerSpecialist.For("r1", 0, 1).Model);
    }

    // A host with a keyed frontier model: the run asks for it by role and reseats the seat on the model it names. The seat's own
    // turns still go to the scripted host client, since no provider is configured to serve that model in this fact.
    private sealed class KeyedFrontier(string model) : IModelRoleClients
    {
        private int _resolved;

        public int Resolved => Volatile.Read(ref _resolved);

        public Task<IModelRoleClient> ResolveAsync(BrainId? brain, ModelRole role, ModelRoleClientRequest? request = null, CancellationToken ct = default)
            => throw new NotSupportedException("The run asks only for its frontier model.");

        public Task<IModelRoleClient?> ResolveFrontierAsync(BrainId? brain, ModelRole role, bool requiresTools = false, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _resolved);
            Assert.Equal(ModelRole.Think, role);
            Assert.True(requiresTools);
            return Task.FromResult<IModelRoleClient?>(new FrontierClient(model));
        }

        public Task<ModelSelection?> DecideAsync(BrainId? brain, ModelRole role, CancellationToken ct = default) => Task.FromResult<ModelSelection?>(null);

        private sealed class FrontierClient(string model) : IModelRoleClient
        {
            public IChatClient Client => throw new NotSupportedException();

            public ResolvedModel Model { get; } = new(AiProvider.Anthropic, model, null, null, "frontier", Abilities.Text | Abilities.Tools, null, null);

            public ModelDescriptor Descriptor => throw new NotSupportedException();

            public ModelSelection? Selection => new(model);

            public Task<InferenceResult> GenerateAsync(InferenceRequest request, CancellationToken ct = default) => throw new NotSupportedException();

            public void Dispose() { }
        }
    }
}
