using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Authority;

namespace IntoChat.Authority;

public sealed class GrantRulesAgentFacts
{
    private static readonly Actor.Person TestUser = new("test-user", "test-account");

    private static Caller Agent() => IntoChat.Tests.TestEdge.Authority.Agent(TestUser, new BrainId("test-brain"));

    private static Member MemberOf(Caller caller) => new()
    {
        PrincipalId = caller.For!.Principal,
        AccountId = caller.For.Account,
        BrainId = caller.Brain.Value,
        Role = MemberRole.Member,
        DisplayName = "Ino",
    };

    private static CallRequest Req(string target)
        => new() { TargetNeuron = target, Operation = "read" };

    [Fact]
    public void AnAgentIsAnAgentCaller() => Assert.IsType<Actor.Agent>(Agent().Actor);

    [Fact]
    public void AnAgentInOwnWorkspaceIsAdmittedWithoutAppGrants()
    {
        var agent = Agent();
        var decision = BrainAuthorityDecisions.EvaluateGrants(agent, Req("test-brain/apps/files"), MemberOf(agent), []);
        Assert.True(decision.Allowed);
    }

    [Fact]
    public void AnAgentOutsideTheWorkspaceIsDeniedOutsideWorkspace()
    {
        var agent = Agent();
        var decision = BrainAuthorityDecisions.EvaluateGrants(agent, Req("test-brain/apps/files"), null, []);
        Assert.False(decision.Allowed);
        Assert.Equal(CallDenial.OutsideWorkspace, decision.Denial);
    }

    [Fact]
    public async Task AnAgentCannotReachInternalContractsAtAccessGate()
    {
        var agent = Agent();
        var gate = new AccessGate(new FixedCallerAmbient(agent));
        var method = typeof(IInternalProbe).GetMethod(nameof(IInternalProbe.Release))!;
        var descriptor = new IntoChat.Kernel.CallDescriptor(method.Name, method.GetParameters().Length, method.ReturnType, (_, _) => Task.FromResult<object?>(null))
        {
            Contract = typeof(IInternalProbe),
            Method = method,
            Access = OperationAccess.Internal,
        };
        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            gate.Admit(
                new NeuronId(new BrainId("test-brain"), "identity.brain-keys", "keys"),
                descriptor,
                TestContext.Current.CancellationToken).AsTask());
        Assert.Contains("Internal", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StoredCliGrantsControlCliAccess()
    {
        Grant[] stored = [Grant.Tuple("brain:test-brain", "app:" + CallerApps.Cli, "runs/test-brain/runs/index", GrantRelations.Run)];
        var cli = IntoChat.Tests.TestEdge.Authority.App(CallerApps.Cli, TestUser, new BrainId("test-brain"));

        Assert.True(BrainAuthorityDecisions.EvaluateGrants(cli, Req("runs/test-brain/runs/index") with { TargetScope = "test-brain" }, MemberOf(cli), stored).Allowed);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(cli, Req("flows/test-brain/flows/index") with { TargetScope = "test-brain" }, MemberOf(cli), stored).Allowed);
        Assert.False(BrainAuthorityDecisions.EvaluateGrants(cli, Req("runs/test-brain/runs/index") with { TargetScope = "test-brain" }, MemberOf(cli), []).Allowed);
    }

    public interface IInternalProbe
    {
        Task Release();
    }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current => current;
    }
}
