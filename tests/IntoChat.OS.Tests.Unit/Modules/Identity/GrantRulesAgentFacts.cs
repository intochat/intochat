using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Authority;

public sealed class GrantRulesAgentFacts
{
    private static readonly Actor.Person TestUser = new("test-user", "test-account");

    private static Caller Agent() => IntoChat.OS.Tests.TestEdge.Authority.Agent(TestUser, new BrainId("test-brain"));

    private static Member MemberOf(Caller caller) => new()
    {
        PrincipalId = caller.For!.Principal,
        AccountId = caller.For.Account,
        BrainId = caller.Brain.Value,
        Role = MemberRole.Member,
        DisplayName = "Ino",
    };

    private static CallRequest Req(string target, params string[] types)
        => new() { TargetNeuron = target, Operation = "read", SemanticTypeIds = types };

    [Fact]
    public void AnAgentIsAnAgentCaller() => Assert.IsType<Actor.Agent>(Agent().Actor);

    [Fact]
    public void AnAgentInOwnWorkspaceIsAdmittedWithoutAppGrants()
    {
        var agent = Agent();
        var decision = CapabilityGrantPolicy.Evaluate(agent, Req("test-brain/apps/files"), MemberOf(agent), []);
        Assert.True(decision!.Allowed);
    }

    [Fact]
    public void AnAgentOutsideTheWorkspaceIsDeniedOutsideWorkspace()
    {
        var agent = Agent();
        var decision = CapabilityGrantPolicy.Evaluate(agent, Req("test-brain/apps/files"), null, []);
        Assert.False(decision!.Allowed);
        Assert.Equal(CallDenial.OutsideWorkspace, decision.Denial);
    }

    [Fact]
    public async Task AnAgentCannotReachInternalContractsAtAdmissionStage()
    {
        var agent = Agent();
        var stage = new GrantAccessAdmissionStage(new AllowPolicySource(), new FixedCallerAmbient(agent));
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            stage.AdmitAsync(
                new NeuronId(new BrainId("test-brain"), "identity.brain-keys", "keys"),
                new AccessCall(typeof(IInternalProbe), nameof(IInternalProbe.Release), OperationAccess.Internal, ReadOnly: false),
                TestContext.Current.CancellationToken).AsTask());
        Assert.Contains("Internal contract", error.Message, StringComparison.Ordinal);
    }

    // The command-line host acts as the app "cli" for a person: it reads runs, sends app commands and starts workflows, and never reaches confirmations.
    [Theory]
    [InlineData("runs/test-brain/runs/index", true)]
    [InlineData("flows/test-brain/flows/index", true)]
    [InlineData("app.run/test-brain/commands/ticker/1", true)]
    [InlineData("workflow.run/test-brain/workflows/cli-1", true)]
    [InlineData("flow.code-orchestration/test-brain/code-orchestration/1", true)]
    [InlineData("runtime.confirmations/test-brain/confirmations", false)]
    [InlineData("files.vfs/test-brain/main", false)]
    [InlineData("runs/other-brain/runs/index", false)]
    public void TheCliReachesOnlyItsImplicitTargets(string target, bool allowed)
    {
        var cli = IntoChat.OS.Tests.TestEdge.Authority.App(CallerApps.Cli, TestUser, new BrainId("test-brain"));
        var request = Req(target) with { TargetScope = target.Split('/')[1] };
        var decision = CapabilityGrantPolicy.Evaluate(cli, request, MemberOf(cli), []);
        Assert.True(allowed == decision!.Allowed, decision.Explanation);
    }

    [Fact]
    public void StoredCliGrantsReplaceTheImplicitCliAllowances()
    {
        Grant[] stored = [Grant.Tuple("brain:test-brain", "app:" + CallerApps.Cli, "runs/test-brain/runs/index", GrantRelations.Run)];
        var cli = IntoChat.OS.Tests.TestEdge.Authority.App(CallerApps.Cli, TestUser, new BrainId("test-brain"));

        Assert.True(CapabilityGrantPolicy.Evaluate(cli, Req("runs/test-brain/runs/index") with { TargetScope = "test-brain" }, MemberOf(cli), stored)!.Allowed);
        Assert.False(CapabilityGrantPolicy.Evaluate(cli, Req("flows/test-brain/flows/index") with { TargetScope = "test-brain" }, MemberOf(cli), stored)!.Allowed);
    }

    public interface IInternalProbe
    {
        Task Release();
    }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current => current;
    }

    private sealed class AllowPolicySource : IGrantPolicySource
    {
        public ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult<CallDecision?>(CallDecision.Allow());
    }
}
