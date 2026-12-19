using DigitalBrain.Confirmation;
using DigitalBrain.Rules;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationStateFacts
{
    internal static readonly DateTimeOffset T0 = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    internal static readonly DateTimeOffset T1 = T0.AddMinutes(1);
    internal static readonly ConfirmationPrincipal Requester = ConfirmationPrincipal.App("app-1");

    internal static ConfirmationPlan Plan(string id = "plan-1", bool destructive = true, TimeSpan? expiry = null) =>
        new(id, ConfirmationAction.Delete, destructive, "Title", "Body", "Yes", "No", "Target")
        {
            Expiry = expiry ?? TimeSpan.FromMinutes(2),
        };

    internal static ConfirmationRequested[] Pending(ConfirmationState s) =>
        s.Entries.Where(e => e.Result is null).Select(e => e.Request).ToArray();

    internal static Transition<ConfirmationState> Moved(Outcome<ConfirmationState> outcome) => Assert.IsType<Transition<ConfirmationState>>(outcome.Value);

    [Fact]
    public void RequestAddsPendingEntryWhenConfirmationRequired()
    {
        var state = new ConfirmationState();
        var plan = Plan("cf-1");

        var transition = Moved(state.Request(plan, Requester, "caller-1", ConfirmationPolicy.DestructiveOnly, T0));
        Assert.Null(transition.Next.Known(plan.Id));

        var requested = Assert.IsType<ConfirmationRequested>(Assert.Single(transition.Signals));
        Assert.Equal("cf-1", requested.PlanId);

        var pending = Pending(transition.Next);
        Assert.Single(pending);
        Assert.Equal("cf-1", pending[0].Plan.Id);
    }

    [Fact]
    public void RequestAutoApprovesWhenPolicyNever()
    {
        var state = new ConfirmationState();
        var plan = Plan("cf-auto");

        var transition = Moved(state.Request(plan, Requester, "caller-1", ConfirmationPolicy.Never, T0));
        Assert.NotNull(transition.Next.Known(plan.Id));
        Assert.Equal(ConfirmationOutcome.Approved, transition.Next.Known(plan.Id)!.Outcome);
        Assert.True(transition.Next.Known(plan.Id)!.Skipped);

        var resolved = Assert.IsType<ConfirmationResolved>(Assert.Single(transition.Signals));
        Assert.Equal(ConfirmationOutcome.Approved, resolved.Outcome);
        Assert.True(resolved.Skipped);
        Assert.Empty(Pending(transition.Next));
    }

    [Fact]
    public void RequestEnforces20PendingLimit()
    {
        var state = new ConfirmationState();
        for (var i = 0; i < 20; i++)
        {
            state = Moved(state.Request(Plan($"cf-{i}"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;
        }

        Assert.Equal(20, Pending(state).Length);
        Assert.IsType<ConfirmationRefusals.TooManyWaiting>(
            state.Request(Plan("cf-21"), Requester, "caller-1", ConfirmationPolicy.Always, T0).Value);
    }

    [Fact]
    public void RequestEnforces128MaxIdLength()
    {
        var state = new ConfirmationState();
        Assert.Throws<ArgumentException>(() => state.Request(Plan(new string('x', 129)), Requester, "caller-1", ConfirmationPolicy.Always, T0));
    }

    [Fact]
    public void RequestCapsExpiryAt5Minutes()
    {
        var state = new ConfirmationState();
        var transition = Moved(state.Request(Plan("cf-long-expiry", expiry: TimeSpan.FromHours(1)), Requester, "caller-1", ConfirmationPolicy.Always, T0));
        Assert.Equal(T0.AddMinutes(5), Pending(transition.Next)[0].ExpiresAt);
    }

    [Fact]
    public void RequestIsIdempotentForSameCaller()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-idemp"), Requester, "caller-same", ConfirmationPolicy.Always, T0)).Next;
        Assert.IsType<ConfirmationRefusals.AlreadyAsked>(
            state.Request(Plan("cf-idemp"), Requester, "caller-same", ConfirmationPolicy.Always, T0).Value);
    }

    [Fact]
    public void RequestRejectsSameIdFromDifferentCaller()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-diff"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(
            state.Request(Plan("cf-diff"), Requester, "caller-2", ConfirmationPolicy.Always, T0).Value);
    }

    [Fact]
    public void RequestPreserves48HourExpiryForRequiresPersonAndCapsAt7Days()
    {
        var state = new ConfirmationState();
        var plan48h = Plan("cf-48h", expiry: TimeSpan.FromHours(48)) with { RequiresPerson = true };

        var t48 = Moved(state.Request(plan48h, Requester, "flow-1", ConfirmationPolicy.Always, T0));
        var entry48 = Pending(t48.Next)[0];
        Assert.Equal((TimeSpan.FromHours(48), T0.AddHours(48)), (entry48.Plan.Expiry, entry48.ExpiresAt));

        var plan14d = Plan("cf-14d", expiry: TimeSpan.FromDays(14)) with { RequiresPerson = true };
        var t14 = Moved(t48.Next.Request(plan14d, Requester, "flow-1", ConfirmationPolicy.Always, T0));
        var entry14 = Pending(t14.Next).Single(e => e.PlanId == "cf-14d");
        Assert.Equal((TimeSpan.FromDays(7), T0.AddDays(7)), (entry14.Plan.Expiry, entry14.ExpiresAt));
    }

    [Fact]
    public void RequestRejectsSameIdWithMismatchedShapeFromSameCaller()
    {
        var original = Plan("cf-squat") with { RequiresPerson = false, Kind = "benign", Subject = "item-1" };
        var state = Moved(new ConfirmationState().Request(original, Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(
            state.Request(original with { RequiresPerson = true }, Requester, "caller-1", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(
            state.Request(original with { Kind = "pr-merge" }, Requester, "caller-1", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(
            state.Request(original with { Subject = "item-2" }, Requester, "caller-1", ConfirmationPolicy.Always, T0).Value);
    }

    [Fact]
    public void RequestCapsPendingPerRaiserAt20AndAllowsDistinctRaisers()
    {
        var state = new ConfirmationState();
        var raiserOne = ConfirmationPrincipal.App("app-1");
        var raiserTwo = ConfirmationPrincipal.App("app-2");

        for (var i = 0; i < ConfirmationState.PendingLimit; i++)
        {
            state = Moved(state.Request(Plan($"r1-{i}"), raiserOne, "raiser-1", ConfirmationPolicy.Always, T0)).Next;
        }

        Assert.IsType<ConfirmationRefusals.TooManyWaiting>(
            state.Request(Plan("r1-over"), raiserOne, "raiser-1", ConfirmationPolicy.Always, T0).Value);

        var secondRaiser = Moved(state.Request(Plan("r2-0"), raiserTwo, "raiser-2", ConfirmationPolicy.Always, T0));
        Assert.Equal(ConfirmationState.PendingLimit + 1, Pending(secondRaiser.Next).Length);
    }
}
