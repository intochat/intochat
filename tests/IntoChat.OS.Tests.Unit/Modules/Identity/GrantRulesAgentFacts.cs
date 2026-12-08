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
    public async Task AgentAndCliGrantRulesEnforceWorkspaceInternalContractsAndImplicitOrStoredCliAllowances()
    {
        var agent = Agent();
        Assert.IsType<Actor.Agent>(agent.Actor);
        Assert.True(CapabilityGrantPolicy.Evaluate(agent, Req("test-brain/apps/files"), MemberOf(agent), [])!.Allowed);

        var outside = CapabilityGrantPolicy.Evaluate(agent, Req("test-brain/apps/files"), null, [])!;
        Assert.Equal((false, CallDenial.OutsideWorkspace), (outside.Allowed, outside.Denial));

        var stage = new GrantAccessAdmissionStage(new AllowPolicySource(), new FixedCallerAmbient(agent));
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            stage.AdmitAsync(new NeuronId(new BrainId("test-brain"), "identity.brain-keys", "keys"),
                new AccessCall(typeof(IInternalProbe), nameof(IInternalProbe.Release), OperationAccess.Internal, ReadOnly: false),
                TestContext.Current.CancellationToken).AsTask());
        Assert.Contains("Internal contract", error.Message, StringComparison.Ordinal);

        var cli = IntoChat.OS.Tests.TestEdge.Authority.App(CallerApps.Cli, TestUser, new BrainId("test-brain"));
        foreach (var (target, allowed) in new[]
        {
            ("runs/test-brain/runs/index", true),
            ("flows/test-brain/flows/index", true),
            ("app.run/test-brain/commands/ticker/1", true),
            ("workflow.run/test-brain/workflows/cli-1", true),
            ("flow.code-orchestration/test-brain/code-orchestration/1", true),
            ("runtime.confirmations/test-brain/confirmations", false),
            ("files.vfs/test-brain/main", false),
            ("runs/other-brain/runs/index", false),
        })
        {
            var req = Req(target) with { TargetScope = target.Split('/')[1] };
            Assert.Equal(allowed, CapabilityGrantPolicy.Evaluate(cli, req, MemberOf(cli), [])!.Allowed);
        }

        Grant[] stored = [Grant.Tuple("brain:test-brain", "app:" + CallerApps.Cli, "runs/test-brain/runs/index", GrantRelations.Run)];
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
