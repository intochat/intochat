using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Modules;
using DigitalBrain.Rules;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Policies;

[Module("charges.test")]
public sealed class ChargesTestModule : Module
{
    public static readonly ActionDescriptor Charges = new("charges.charge", "charges", "USD");
    public static readonly ActionDescriptor Drafts = new("gmail.draft.create", "create a mail draft", null);

    public static ModuleManifest Manifest { get; } = new([], [], [], [], [])
    {
        Actions = [Charges, Drafts],
    };
}

public sealed class PoliciesFacts
{
    private static readonly NeuronId Policies = NeuronId.Parse(IPolicies.Key("b"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OS Start(DateTimeOffset? start = null)
        => OS.Local(o => o.Start = start).Register(typeof(ChargesTestModule).Assembly);

    private static PolicyRule WeeklyThreeHundred(TimeProvider clock)
        => PolicyGrammar.Parse("r1", "charges.charge", "Sum", "Week", 300m, null, null, null, ChargesTestModule.Charges, clock);

    private static Task<PolicyRule> Adopt(OS os, PolicyRule rule) => os.AdoptPolicy("b", rule, Ct);

    [Fact]
    public async Task ProposeAdoptDenyRetireAndGrammarRefusalsEnforceHumanConfirmationAndDeclaredActions()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var policies = os.Get<IPolicies>(Policies);

        await AssertMalformedProposalsRefusedAsync(os, policies);

        var deniedProp = await policies.Propose(WeeklyThreeHundred(os.Clock), Ct);
        await os.Confirmations.Deny(deniedProp.PlanId!);
        await os.Idle();
        Assert.Empty(await policies.List(Ct));

        var outcome = await policies.Propose(WeeklyThreeHundred(os.Clock), Ct);
        Assert.Equal((ProposalStatus.Pending, "Allow at most 300 USD of charges per week"), (outcome.Status, outcome.Text));
        var waiting = Assert.Single(os.Confirmations.Waiting);
        Assert.True(waiting.Plan.RequiresPerson);
        await os.Confirmations.Approve(waiting.PlanId);
        await os.Idle();

        var adopted = Assert.Single(await policies.List(Ct));
        Assert.Equal("r1", adopted.Id);
        await AssertAdoptedPolicyQuotaAndRetireAsync(policies, adopted.Text);
    }

    private static async Task AssertMalformedProposalsRefusedAsync(OS os, IPolicies policies)
    {
        var undeclared = await policies.Propose(new PolicyRule("r-bad", "payments.send", PolicyMeasure.Count, new PolicyWindow(PolicyWindowKind.Day, null), 1m, null, "Send all", os.Clock.GetUtcNow()), Ct);
        Assert.Equal(ProposalStatus.Refused, undeclared.Status);
        Assert.Empty(os.Confirmations.Waiting);

        foreach (var malformed in new[]
        {
            new PolicyRule("r1", "charges.charge", PolicyMeasure.Sum, new PolicyWindow(PolicyWindowKind.Week, null), -5m, null, "Allow anything", os.Clock.GetUtcNow()),
            new PolicyRule("r2", "charges.charge", PolicyMeasure.Sum, new PolicyWindow(PolicyWindowKind.Rolling, null), 5m, null, "Allow anything", os.Clock.GetUtcNow()),
            new PolicyRule(" ", "charges.charge", PolicyMeasure.Sum, new PolicyWindow(PolicyWindowKind.Week, null), 5m, null, "Allow anything", os.Clock.GetUtcNow()),
        })
        {
            var res = await policies.Propose(malformed, Ct);
            Assert.Equal(ProposalStatus.Refused, res.Status);
            Assert.DoesNotContain("Allow anything", res.Text, StringComparison.Ordinal);
        }
    }

    private static async Task AssertAdoptedPolicyQuotaAndRetireAsync(IPolicies policies, string reasonText)
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => policies.Allow("charges.charge", -1000m, null, Ct));
        Assert.True((await policies.Allow("charges.charge", 120m, null, Ct)).Allowed);
        Assert.True((await policies.Allow("charges.charge", 100m, null, Ct)).Allowed);
        Assert.True((await policies.Allow("charges.charge", 70m, null, Ct)).Allowed);
        var fourth = await policies.Allow("charges.charge", 20m, null, Ct);
        Assert.False(fourth.Allowed);
        Assert.Equal(("r1", reasonText), (fourth.RuleId, fourth.Reason));
        Assert.Throws<RuleViolationException>(() => PolicyGuard.Require(fourth));

        await policies.Retire("r1", Ct);
        Assert.Empty(await policies.List(Ct));
        Assert.True((await policies.Allow("charges.charge", 300m, null, Ct)).Allowed);
    }

    [Fact]
    public async Task ConcurrencyReleaseGuardConditionsWindowsAndPruningEnforceQuotas()
    {
        using var platform = TestStamp.Kernel();
        await AssertConcurrencyReleaseAndGuardAsync();
        await AssertWeekWindowPruningAsync();
        await AssertRollingWindowAsync();
    }

    private static async Task AssertConcurrencyReleaseAndGuardAsync()
    {
        await using var os = Start();
        var policies = os.Get<IPolicies>(Policies);
        _ = await Adopt(os, PolicyGrammar.Parse("r1", "charges.charge", "Sum", "Week", 100m, null, null, null, ChargesTestModule.Charges, os.Clock));
        var decisions = await Task.WhenAll(policies.Allow("charges.charge", 80m, null, Ct), policies.Allow("charges.charge", 80m, null, Ct));
        Assert.Equal(1, decisions.Count(d => d.Allowed));
        await policies.Release(decisions.Single(d => d.Allowed).DecisionId, Ct);
        Assert.True((await policies.Allow("charges.charge", 100m, null, Ct)).Allowed);

        _ = await Adopt(os, PolicyGrammar.Parse("r2", "gmail.draft.create", "Count", "Day", 1m, "To", "EndsWith", "@corp.com", ChargesTestModule.Drafts, os.Clock));
        Assert.True((await policies.Allow("gmail.draft.create", 1m, new Dictionary<string, string> { ["To"] = "alice@other.org" }, Ct)).Allowed);
        Assert.True((await policies.Allow("gmail.draft.create", 1m, new Dictionary<string, string> { ["To"] = "boss@corp.com" }, Ct)).Allowed);
        Assert.False((await policies.Allow("gmail.draft.create", 1m, new Dictionary<string, string> { ["To"] = "team@corp.com" }, Ct)).Allowed);
        Assert.False((await policies.Allow("gmail.draft.create", 1m, null, Ct)).Allowed);

        _ = await Adopt(os, PolicyGrammar.Parse("r3", "gmail.draft.create", "Count", "Day", 1m, null, null, null, ChargesTestModule.Drafts, os.Clock));
        await policies.Retire("r2", Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => policies.Guard("gmail.draft.create", 1m, null, _ => throw new InvalidOperationException("boom"), Ct));
        Assert.Equal(42, await policies.Guard("gmail.draft.create", 1m, null, _ => Task.FromResult(42), Ct));
        await Assert.ThrowsAsync<RuleViolationException>(() => policies.Guard("gmail.draft.create", 1m, null, _ => Task.FromResult(0), Ct));
    }

    private static async Task AssertWeekWindowPruningAsync()
    {
        await using var os = Start(new DateTimeOffset(2026, 11, 8, 23, 59, 0, TimeSpan.Zero));
        var policies = os.Get<IPolicies>(Policies);
        _ = await Adopt(os, WeeklyThreeHundredRow(os.Clock));
        _ = await Adopt(os, PolicyGrammar.Parse("r2", "gmail.draft.create", "Count", "None", 1m, null, null, null, ChargesTestModule.Drafts, os.Clock));

        Assert.True((await policies.Allow("charges.charge", 300m, null, Ct)).Allowed);
        Assert.True((await policies.Allow("gmail.draft.create", 1m, null, Ct)).Allowed);
        Assert.Equal(1, await ReservationCount(os));
        Assert.False((await policies.Allow("charges.charge", 10m, null, Ct)).Allowed);

        os.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True((await policies.Allow("charges.charge", 300m, null, Ct)).Allowed);
        Assert.Equal(1, await ReservationCount(os));
    }

    private static async Task AssertRollingWindowAsync()
    {
        await using var os = Start();
        var policies = os.Get<IPolicies>(Policies);
        _ = await Adopt(os, PolicyGrammar.Parse("r1", "charges.charge", "Sum", "Rolling:02:00:00", 100m, null, null, null, ChargesTestModule.Charges, os.Clock));
        Assert.True((await policies.Allow("charges.charge", 80m, null, Ct)).Allowed);
        os.Clock.Advance(TimeSpan.FromHours(1));
        Assert.False((await policies.Allow("charges.charge", 50m, null, Ct)).Allowed);
        os.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True((await policies.Allow("charges.charge", 50m, null, Ct)).Allowed);
    }

    private static PolicyRule WeeklyThreeHundredRow(TimeProvider clock) => WeeklyThreeHundred(clock);

    private static async Task<int> ReservationCount(OS os)
    {
        var state = await ((DigitalBrain.Kernel.IBrainObserver)os).State(Policies, Ct);
        return state is { } json && json.TryGetProperty("reservations", out var reservations) ? reservations.GetArrayLength() : -1;
    }
}
