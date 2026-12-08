using DigitalBrain.Rules;
using DigitalBrain.Units;
using Xunit;

namespace DigitalBrain.Tests.Unit.Units;

public sealed class DeploymentStateFacts
{
    private static StoredBuild MakeBuild(string sourceKey = "Me.Test", string hash = "h1", IReadOnlyList<string>? aliases = null, IReadOnlyDictionary<string, string>? needs = null)
    {
        aliases ??= ["test.alias"];
        needs ??= aliases.ToDictionary(a => a, _ => "needs1", StringComparer.Ordinal);
        var image = new BuildImage(new BuildRef(sourceKey, hash), "TestAssembly", [1, 2, 3], [4, 5, 6]);
        return new StoredBuild(image, new Dictionary<string, string> { ["Test.cs"] = "// code" }, null, aliases, needs);
    }

    private static DeploymentState Moved(Outcome<DeploymentState> outcome) => Assert.IsType<Transition<DeploymentState>>(outcome.Value).Next;

    [Fact]
    public void ProposeAskedApproveAndDeny_EnforceNeedsHashPlanIdsAndReadiness()
    {
        var ready = new DeploymentState().Propose(MakeBuild(), []);
        Assert.Empty(ready.Staged!.Waiting);
        Assert.True(ready.ReadyToPromote);

        var waiting = new DeploymentState().Propose(MakeBuild(aliases: ["a1", "a2"]), ["a1", "a2"]);
        Assert.Equal(2, waiting.Staged!.Waiting.Count);
        Assert.False(waiting.ReadyToPromote);

        // Supersede by new propose
        var supersededByNew = waiting.Propose(MakeBuild(hash: "h2"), []);
        Assert.Equal("h2", supersededByNew.Staged!.Build.Ref.Hash);
        Assert.True(supersededByNew.ReadyToPromote);

        // Asked ignores unrelated aliases
        var asked = waiting.Asked(new Dictionary<string, string> { ["a1"] = "p1", ["a2"] = "p2", ["unrelated"] = "p3" });
        Assert.Equal(("p1", "p2"), (asked.Staged!.Waiting["a1"], asked.Staged.Waiting["a2"]));
        Assert.False(asked.Staged.Waiting.ContainsKey("unrelated"));

        // Wrong needs hash refused
        var wrongHash = Assert.IsType<DeploymentRefusals.NeedsChanged>(asked.Approve("a1", "wrong-hash").Value);
        Assert.Equal(("a1", "wrong-hash", "deploy.needs-changed"), (wrongHash.Alias, wrongHash.Approved, wrongHash.Code));

        // Partial then final approval
        var afterA1 = Moved(asked.Approve("a1", "needs1"));
        Assert.False(afterA1.ReadyToPromote);
        var afterA2 = Moved(afterA1.Approve("a2", "needs1"));
        Assert.True(afterA2.ReadyToPromote);

        // Deny checks plan ID and alias
        Assert.Equal(new DeploymentRefusals.PlanMismatch("a1", "p1", "bad-plan"), asked.Deny("a1", "bad-plan").Value);
        Assert.Equal(new DeploymentRefusals.NotWaiting("other"), asked.Deny("other", "p1").Value);
        var denied = Moved(asked.Deny("a1", "p1"));
        Assert.Null(denied.Staged);
    }

    [Fact]
    public void PromoteSupersedeRefuseRetireAndRef_TransitionLiveAndStagedSlotsCleanly()
    {
        Assert.IsType<DeploymentRefusals.NothingStaged>(new DeploymentState().Promote(DateTimeOffset.UtcNow).Value);
        Assert.Null(new DeploymentState().Propose(MakeBuild(), ["test.alias"]).Supersede().Staged);

        var build1 = MakeBuild(hash: "live");
        var now = DateTimeOffset.UtcNow;
        var promoted = Moved(new DeploymentState().Propose(build1, []).Promote(now));
        Assert.Null(promoted.Staged);
        Assert.Same(build1.Image, promoted.Live!.Image);
        Assert.Equal(now, promoted.At);

        var refusedLive = promoted.Refuse("live", "banned api");
        Assert.Equal("banned api", refusedLive.Live!.RebuildReason);

        var withStaged = promoted.Propose(MakeBuild(hash: "prop"), ["test.alias"]);
        Assert.Equal(("live", "prop"), (withStaged.Ref(UnitView.Live)!.Value.Hash, withStaged.Ref(UnitView.Proposed)!.Value.Hash));
        Assert.Null(withStaged.Refuse("prop", "banned api").Staged);

        var retired = withStaged.Retire();
        Assert.Null(retired.Live);
        Assert.Null(retired.Staged);
    }
}
