using DigitalBrain.Confirmation;
using DigitalBrain.Tests.Unit.Synapses;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Installs;

[Signal("installs.facts.ticked")]
public sealed record InstallsFactSignal : Signal;

[State("ledger")]
public sealed record LedgerState(int Total)
{
    public LedgerState() : this(0) { }
}

public static class InstallsFactsSynapses
{
    [Synapse(typeof(InstallsFactSignal), "week")]
    public static WeekSpend OnWeek(InstallsFactSignal _, WeekSpend s) => s with { Spent = s.Spent + 1 };

    [Synapse("ledger")]
    public static UI.View ShowLedger(LedgerState _) => new("Ledger", new UI.Text("Ledger"));
}

public sealed class InstallsFacts
{
    private static readonly NeuronId Installs = NeuronId.Parse("b/synapse.installs/default");
    private static readonly Dictionary<string, string> None = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static OS Start() => OS.Local().Register(typeof(InstallsFacts).Assembly);

    private static async Task<InstallRecord?> Answer(OS os, string alias, bool approve)
    {
        var outcome = await os.Get<IInstalls>(Installs).Install(new InstallRequest(alias, None), Ct);
        Assert.Equal(InstallStatus.Pending, outcome.Status);
        var request = Assert.Single(os.Confirmations.Waiting, w => w.PlanId == outcome.Reason);
        if (approve) { await os.Confirmations.Approve(request.PlanId); }
        else { await os.Confirmations.Deny(request.PlanId); }
        await os.Idle();
        return await os.Get<IInstalls>(Installs).Describe(alias, Ct);
    }

    [Fact]
    public async Task InstallAsksWithTheSentenceAndRecordsOnApproval()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var record = await Answer(os, "week", approve: true);
        var needs = os.Catalog.NeedsOf("week");
        var plan = Assert.Single(os.Confirmations.Requested).Plan;
        Assert.Equal(needs.Sentence(), plan.Body);
        Assert.True(plan.RequiresPerson);
        Assert.NotNull(record);
        Assert.Empty(await os.Get<IInstalls>(Installs).Pending(Ct));
        Assert.Equal(needs.Hash(), record.NeedsHash);
        Assert.Contains(os.Journal(Installs.Brain).Signals(Installs), item => item.Signal is Installed { Alias: "week" });
    }

    [Fact]
    public async Task ADeniedInstallRecordsNothing()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        Assert.Null(await Answer(os, "week", approve: false));
        Assert.Empty(await os.Get<IInstalls>(Installs).List(Ct));
        Assert.Empty(await os.Get<IInstalls>(Installs).Pending(Ct));
        Assert.DoesNotContain(os.Journal(Installs.Brain).Signals(Installs), item => item.Signal is Installed);
        Assert.Contains(os.Journal(Installs.Brain).Signals(Installs), item => item.Signal is InstallDenied { Alias: "week", Reason: "ByPerson" });
    }

    [Fact]
    public async Task ADeniedInstallCanBeAskedAgain()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        Assert.Null(await Answer(os, "week", approve: false));
        Assert.NotNull(await Answer(os, "week", approve: true));
        Assert.Equal(2, os.Confirmations.Requested.Count);
    }

    [Fact]
    public async Task ASecondInstallWithTheSameNeedsIsUnchangedAndSilent()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await Answer(os, "week", approve: true);
        var again = await os.Get<IInstalls>(Installs).Install(new InstallRequest("week", None), Ct);
        Assert.Equal(InstallStatus.Unchanged, again.Status);
        Assert.Single(os.Confirmations.Requested);
    }

    [Fact]
    public async Task AChangedSignatureReprompts()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        Assert.NotNull(await Answer(os, "week", approve: true));
        Assert.NotNull(await Answer(os, "ledger", approve: true));
        Assert.Equal(["week", "ledger"], os.Confirmations.Requested.Select(r => r.Plan.TargetLabel));
        Assert.NotEqual(os.Confirmations.Requested[0].PlanId, os.Confirmations.Requested[1].PlanId);
    }

    [Fact]
    public async Task UnknownAliasIsRefused()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await os.Get<IInstalls>(Installs).Install(new InstallRequest("nowhere", None), Ct);
        Assert.Equal(InstallStatus.Refused, outcome.Status);
        Assert.Contains("nowhere", outcome.Reason, StringComparison.Ordinal);
        Assert.Empty(os.Confirmations.Requested);
    }

    [Fact]
    public async Task RetireRemovesRecordAndPublishesRetired()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await Answer(os, "week", approve: true);
        await os.Get<IInstalls>(Installs).Retire("week", Ct);
        Assert.Null(await os.Get<IInstalls>(Installs).Describe("week", Ct));
        Assert.Contains(os.Journal(Installs.Brain).Signals(Installs), item => item.Signal is Retired { Alias: "week" });
    }

    [Fact]
    public async Task RetireDuringAPendingAskCancelsIt()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await os.Get<IInstalls>(Installs).Install(new InstallRequest("week", None), Ct);
        Assert.Equal(InstallStatus.Pending, outcome.Status);

        await os.Get<IInstalls>(Installs).Retire("week", Ct);
        await os.Confirmations.Approve(outcome.Reason!);
        await os.Idle();

        Assert.Null(await os.Get<IInstalls>(Installs).Describe("week", Ct));
        Assert.Empty(await os.Get<IInstalls>(Installs).Pending(Ct));
        Assert.Contains(os.Journal(Installs.Brain).Signals(Installs),
            item => item.Signal is InstallDenied { Alias: "week", Reason: "retired" } denied && denied.PlanId == outcome.Reason);
    }

    [Fact]
    public async Task Uninstall_RemovesInstallRecordAndEmitsRetired()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        await Answer(os, "week", approve: true);
        Assert.NotNull(await os.Get<IInstalls>(Installs).Describe("week", Ct));

        await os.Get<IInstalls>(Installs).Uninstall("week", Ct);
        Assert.Null(await os.Get<IInstalls>(Installs).Describe("week", Ct));
        Assert.Contains(os.Journal(Installs.Brain).Signals(Installs), item => item.Signal is Retired { Alias: "week" });
    }
}
