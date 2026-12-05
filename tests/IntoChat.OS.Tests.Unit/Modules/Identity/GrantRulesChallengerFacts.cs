using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Authority;

public sealed class GrantRulesChallengerFacts
{
    private static Caller CreateAppCaller(string appKey)
        => IntoChat.OS.Tests.TestEdge.Authority.App(appKey, new Actor.Person("test-user", "test-user"), new BrainId("test-brain"));

    [Fact]
    public void EmptySemanticTypes_DeniedForForeignNeuronsWithoutGrant()
    {
        var caller = CreateAppCaller("local/apps/my-app");

        string[] foreignTargets =
        [
            "local/connection/postgres/main",
            "local/apps/other-app",
            "system/settings",
            "local/connection/github/personal",
        ];

        foreach (var target in foreignTargets)
        {
            var request = new CallRequest
            {
                TargetNeuron = target,
                Operation = "Query",
                SemanticTypeIds = [],
            };

            var decision = CapabilityGrantPolicy.Evaluate(caller, request, null, []);
            Assert.NotNull(decision);
            Assert.False(decision!.Allowed, $"Target '{target}' should have been denied for caller '{((Actor.App)caller.Actor).Key}'");
            Assert.Equal(CallDenial.MissingGrant, decision.Denial);
        }
    }

    [Theory]
    [InlineData("local/apps/calculator", "local/apps/calculator")]
    [InlineData("local/apps/calculator", "neuron://local/apps/calculator")]
    [InlineData("local/apps/calculator", "local/apps/calculator/worker")]
    [InlineData("local/apps/calc", "local/apps/calc")]
    [InlineData("local/apps/calc", "local/apps/calc/subneuron")]
    [InlineData("local/apps/calc", "local/apps/calc/subneuron/deep")]
    [InlineData("local/apps/calc", "neuron://local/apps/calc")]
    [InlineData("local/apps/calc", "neuron://local/apps/calc/subneuron")]
    public void EmptySemanticTypes_AllowedForOwnNeuronKeyAndExactSubpaths(string appKey, string target)
    {
        var caller = CreateAppCaller(appKey);

        var request = new CallRequest
        {
            TargetNeuron = target,
            Operation = "Compute",
            SemanticTypeIds = [],
        };

        var decision = CapabilityGrantPolicy.Evaluate(caller, request, null, []);
        Assert.NotNull(decision);
        Assert.True(decision!.Allowed, $"Target '{target}' should have been allowed for own app caller '{((Actor.App)caller.Actor).Key}'");
    }

    [Fact]
    public void EmptySemanticTypes_AllowedWhenOwnerGrantedRun()
    {
        var appKey = "local/apps/friend-app-challenger";
        var caller = CreateAppCaller(appKey);
        var connectionKey = "local/connection/github/team-challenger";
        var grant = Grant.Tuple("brain:test-brain", AppPrincipal.Id(appKey), connectionKey, GrantRelations.Run);

        var request = new CallRequest
        {
            TargetNeuron = connectionKey,
            Operation = "Read",
            SemanticTypeIds = [],
        };

        var decision = CapabilityGrantPolicy.Evaluate(caller, request, null, [grant]);
        Assert.NotNull(decision);
        Assert.True(decision!.Allowed);
    }

    [Theory]
    [InlineData(typeof(DigitalBrain.Capabilities.Secrets.ISecretVaultPort), "Resolve", "test-brain", "identity.vault", "ada")]
    [InlineData(typeof(DigitalBrain.Capabilities.Secrets.ISecretValueSource), "CurrentValues", "test-brain", "apps.untrusted", "main")]
    [InlineData(typeof(DigitalBrain.Capabilities.Connections.Sealing.ISecretSealer), "Open", "test-brain", "apps.untrusted", "main")]
    public async Task ZeroTokenGuard_SecretContractsDeniedForApps(Type contract, string method, string brain, string type, string key)
    {
        var caller = CreateAppCaller("local/apps/untrusted-app");
        var stage = new GrantAccessAdmissionStage(new AllowAllPolicySource(), new FixedCallerAmbient(caller));
        var target = new NeuronId(new BrainId(brain), type, key);
        var call = new AccessCall(contract, method, OperationAccess.Owner, ReadOnly: false);

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            stage.AdmitAsync(target, call, TestContext.Current.CancellationToken).AsTask());
        Assert.Contains("Zero-token auth enforcement", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ZeroTokenGuard_InternalContractsDeniedForApps()
    {
        var caller = CreateAppCaller("local/apps/untrusted-app");
        var stage = new GrantAccessAdmissionStage(new AllowAllPolicySource(), new FixedCallerAmbient(caller));
        var target = new NeuronId(new BrainId("test-brain"), "connection", "github/work");
        var call = new AccessCall(typeof(IConnection), nameof(IConnection.ExportFor), OperationAccess.Internal, ReadOnly: false);

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            stage.AdmitAsync(target, call, TestContext.Current.CancellationToken).AsTask());
        Assert.Contains("Internal contract", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ZeroTokenGuard_PermitsBenignTargetsWithSubstringOfForbiddenWords()
    {
        var benignTargets = new[]
        {
            new NeuronId(new BrainId("local"), "apps", "vault-helper"),
            new NeuronId(new BrainId("local"), "connection", "my-secrets-service"),
            new NeuronId(new BrainId("local"), "apps", "vaultkeeper"),
        };

        var benignCall = new AccessCall(typeof(IBenignProbe), nameof(IBenignProbe.Help), OperationAccess.Owner, ReadOnly: true);
        foreach (var target in benignTargets)
        {
            Assert.False(CapabilityGrantPolicy.IsSecretContract(target, benignCall));
        }
    }

    public interface IBenignProbe { Task Help(); }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient { public Caller? Current => current; }

    private sealed class AllowAllPolicySource : IGrantPolicySource
    {
        public ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult<CallDecision?>(CallDecision.Allow());
    }

    // AppIdentitySpoofing (principal app:attacker claiming AppId victim) is deleted: an Actor.App carries one key and no
    // principal, so the spoof cannot be expressed (task 5 ruling 1, CapabilityGrantPolicy.AppOf).

    [Fact]
    public void NonEmptySemanticTypes_RequiresMatchingLiveGrant()
    {
        var caller = CreateAppCaller("local/apps/weather");
        var edge = caller;
        var target = "test-brain/connection/weather/sensors";

        var request = new CallRequest
        {
            TargetNeuron = target,
            Operation = "ReadTemperature",
            SemanticTypeIds = ["weather.temperature"],
        };

        // 1. Without grants -> Denied
        var noGrantDecision = CapabilityGrantPolicy.Evaluate(edge, request, null, []);
        Assert.NotNull(noGrantDecision);
        Assert.False(noGrantDecision!.Allowed);
        Assert.Equal(CallDenial.MissingGrant, noGrantDecision.Denial);

        // 2. With unrelated grant -> Denied
        var unrelatedGrant = new Grant
        {
            WorkspaceId = caller.Brain.Value,
            AppId = ((Actor.App)caller.Actor).Key,
            SemanticTypeId = "weather.humidity",
            TargetNeuronKey = target,
            Mode = GrantMode.Always,
            GrantedAt = DateTimeOffset.UtcNow,
        };
        var unrelatedDecision = CapabilityGrantPolicy.Evaluate(edge, request, null, [unrelatedGrant]);
        Assert.NotNull(unrelatedDecision);
        Assert.False(unrelatedDecision!.Allowed);
        Assert.Equal(CallDenial.MissingGrant, unrelatedDecision.Denial);

        // 3. With revoked grant -> Denied
        var revokedGrant = new Grant
        {
            WorkspaceId = caller.Brain.Value,
            AppId = ((Actor.App)caller.Actor).Key,
            SemanticTypeId = "weather.temperature",
            TargetNeuronKey = target,
            Mode = GrantMode.Always,
            Revoked = true,
            GrantedAt = DateTimeOffset.UtcNow,
        };
        var revokedDecision = CapabilityGrantPolicy.Evaluate(edge, request, null, [revokedGrant]);
        Assert.NotNull(revokedDecision);
        Assert.False(revokedDecision!.Allowed);
        Assert.Equal(CallDenial.MissingGrant, revokedDecision.Denial);

        // 4. With active matching grant -> Allowed
        var matchingGrant = new Grant
        {
            WorkspaceId = caller.Brain.Value,
            AppId = ((Actor.App)caller.Actor).Key,
            SemanticTypeId = "weather.temperature",
            TargetNeuronKey = target,
            Mode = GrantMode.Always,
            Revoked = false,
            GrantedAt = DateTimeOffset.UtcNow,
        };
        var allowedDecision = CapabilityGrantPolicy.Evaluate(edge, request, null, [matchingGrant]);
        Assert.NotNull(allowedDecision);
        Assert.True(allowedDecision!.Allowed);
    }

    [Theory]
    [InlineData("local/apps/calc", "local/apps/calculator")]
    [InlineData("local/apps/calc", "local/apps/calculator/subneuron")]
    [InlineData("local/apps/calc", "neuron://local/apps/calculator")]
    [InlineData("local/apps/calc", "neuron://local/apps/calculator/subneuron")]
    [InlineData("local/apps/calc", "local/apps/calc-2")]
    [InlineData("local/apps/calc", "local/apps/calc_2")]
    [InlineData("local/apps/calc", "local/apps/calc.2")]
    [InlineData("local/apps/a", "local/apps/admin")]
    [InlineData("local/apps/a", "local/apps/admin/super")]
    [InlineData("local/apps/fin", "local/apps/finance")]
    [InlineData("local/apps/fin", "local/apps/finance/ledger")]
    [InlineData("local/apps/note", "local/apps/notes")]
    [InlineData("local/apps/note", "local/apps/notes/items")]
    public void EmptySemanticTypes_AdversarialPrefixSubstringCollision_BehaviorCheck(string attackerAppKey, string victimTargetNeuron)
    {
        var caller = CreateAppCaller(attackerAppKey);

        var request = new CallRequest
        {
            TargetNeuron = victimTargetNeuron,
            Operation = "ExecutePrivilegedAction",
            SemanticTypeIds = [],
        };

        var decision = CapabilityGrantPolicy.Evaluate(caller, request, null, []);
        Assert.NotNull(decision);
        // Fail-closed security requires that attacker app CANNOT access foreign victim app
        Assert.False(decision!.Allowed, $"Foreign target '{victimTargetNeuron}' must not match app '{attackerAppKey}'.");
        Assert.Equal(CallDenial.MissingGrant, decision.Denial);
    }
}
