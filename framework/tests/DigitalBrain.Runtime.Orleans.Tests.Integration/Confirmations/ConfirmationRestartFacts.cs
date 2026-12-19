using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Runtime.Orleans.Tests.Integration.Hosting;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Orleans.Tests.Integration.Confirmations;

public sealed class ConfirmationRestartFacts(StatefulSilo silo) : IClassFixture<StatefulSilo>
{
    [Fact]
    public async Task PendingConfirmationExpiresViaDurableReminderAfterSiloRestart()
    {
        using var platform = TestStamp.Kernel();
        var ct = TestContext.Current.CancellationToken;
        var brain = new BrainId("cf-restart");
        var id = IConfirmationRequests.Of(brain);
        var plan = CreateExpiringPlan();

        Assert.Null(await NeuronHosting.Get<IConfirmationRequests>(silo.Services, id).Request(plan));
        Assert.Null(await NeuronHosting.Get<IConfirmationRequests>(silo.Services, id).Outcome(plan.Id));

        await silo.Restart(ct);

        var expired = await WaitExpiredSignalAsync(brain, id, plan.Id, ct);
        Assert.Equal(ConfirmationOutcome.Expired, expired.Outcome);
        Assert.Equal(ConfirmationDenyReason.Expired, expired.Reason);
        var postRestartOutcome = await NeuronHosting.Get<IConfirmationRequests>(silo.Services, id).Outcome(plan.Id);
        Assert.NotNull(postRestartOutcome);
        Assert.Equal(ConfirmationOutcome.Expired, postRestartOutcome.Outcome);
    }

    private static ConfirmationPlan CreateExpiringPlan()
        => new("cf-restart-exp", ConfirmationAction.Delete, Destructive: true, "Delete item?", "Permanent delete", "Delete", "Keep", "item.txt")
        {
            Expiry = TimeSpan.FromSeconds(3),
        };

    private async Task<ConfirmationResolved> WaitExpiredSignalAsync(BrainId brain, NeuronId id, string planId, CancellationToken ct)
        => (await AsyncWait.ForValueAsync(
            async () => (await silo.History(brain.Value).Read(id, 0, 20, ct)).Signals.Select(entry => entry.Signal)
                .OfType<ConfirmationResolved>().FirstOrDefault(signal => signal.PlanId == planId),
            signal => signal is not null,
            TimeSpan.FromSeconds(60),
            ct: ct))!;
}
