using DigitalBrain.Confirmation;
using DigitalBrain.Operations;
using DigitalBrain.Rules;
using Xunit;

namespace DigitalBrain.Tests.Unit.Operations;

public sealed class OperationStateFacts
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = T0.AddSeconds(10);
    private static readonly DateTimeOffset T2 = T0.AddSeconds(20);

    private static Transition<OperationState> Moved(Outcome<OperationState> outcome) => Assert.IsType<Transition<OperationState>>(outcome.Value);

    private static OperationState Initial(string id = "op-1") =>
        new(id, "b1", "caller", "TestPlan", "{}", null, null, OperationPhase.Running, false, 0d, null, T0, T0);

    [Fact]
    public void AwaitApprovalAndAnswer_EnforcePhaseGuardsAndResolveApprovedDeniedExpiredAndSelfApproval()
    {
        var state = Initial();
        var awaitingT = Moved(state.AwaitApproval("plan-1", "guard-abc", T1));
        Assert.Equal((OperationPhase.AwaitingApproval, "plan-1", "guard-abc"), (awaitingT.Next.Phase, awaitingT.Next.ApprovalPlanId, awaitingT.Next.Guard));
        Assert.Equal("plan-1", Assert.IsType<OperationAwaitingApproval>(Assert.Single(awaitingT.Signals)).PlanId);

        var awaiting = awaitingT.Next;
        Assert.IsType<OperationRefusals.ApprovalAsked>(awaiting.AwaitApproval("plan-2", null, T2).Value);
        Assert.IsType<OperationRefusals.CancelPending>((state with { CancelRequested = true }).AwaitApproval("plan-1", null, T1).Value);
        Assert.IsType<OperationRefusals.AlreadyDone>((state with { Phase = OperationPhase.Done }).AwaitApproval("plan-1", null, T1).Value);

        Assert.IsType<OperationRefusals.PlanMismatch>(awaiting.Answer(new ConfirmationResult("plan-wrong", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, false), T2).Value);
        Assert.IsType<OperationRefusals.NotAwaitingApproval>(state.Answer(new ConfirmationResult("plan-1", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, false), T2).Value);

        var resumed = Moved(awaiting.Answer(new ConfirmationResult("plan-1", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, false), T2));
        Assert.Equal((OperationPhase.Running, T2), (resumed.Next.Phase, resumed.Next.Resumed));
        Assert.Equal(0d, Assert.IsType<OperationProgress>(Assert.Single(resumed.Signals)).Fraction);

        var denied = Moved(awaiting.Answer(new ConfirmationResult("plan-1", ConfirmationOutcome.Denied, ConfirmationDenyReason.ByPerson, false), T2));
        Assert.Equal("declined", Assert.IsType<OperationResult.Failed>(denied.Next.Result).Code);

        var expired = Moved(awaiting.Answer(new ConfirmationResult("plan-1", ConfirmationOutcome.Expired, ConfirmationDenyReason.Expired, false), T2));
        Assert.Equal("expired", Assert.IsType<OperationResult.Failed>(expired.Next.Result).Code);

        var selfApproved = Moved(awaiting.Answer(new ConfirmationResult("plan-1", ConfirmationOutcome.Denied, ConfirmationDenyReason.SelfApproval, false), T2));
        var selfFailed = Assert.IsType<OperationResult.Failed>(selfApproved.Next.Result);
        Assert.Equal(("declined", "Only a person can approve this."), (selfFailed.Code, selfFailed.Message));
    }

    [Fact]
    public void RequestCancelCompleteAndProgress_EnforceClampingCancellationAndTerminalRefusals()
    {
        var state = Initial();
        var cancelDeferred = Moved(state.RequestCancel(handlerRuns: true, T1));
        Assert.True(cancelDeferred.Next.CancelRequested);
        Assert.Equal(OperationPhase.Running, cancelDeferred.Next.Phase);

        var cancelImmediate = Moved(state.RequestCancel(handlerRuns: false, T1));
        Assert.Equal(OperationPhase.Done, cancelImmediate.Next.Phase);
        Assert.IsType<OperationResult.Cancelled>(cancelImmediate.Next.Result);

        var awaiting = Moved(state.AwaitApproval("plan-1", null, T1)).Next;
        var cancelAwaiting = Moved(awaiting.RequestCancel(handlerRuns: true, T2));
        Assert.IsType<OperationResult.Cancelled>(cancelAwaiting.Next.Result);

        var completed = Moved((state with { Fraction = 0.5 }).Complete(new OperationResult.Succeeded(), T1));
        Assert.Equal((OperationPhase.Done, 1d), (completed.Next.Phase, completed.Next.Fraction));
        Assert.IsType<OperationRefusals.AlreadyDone>(completed.Next.Complete(new OperationResult.Succeeded(), T1).Value);
        Assert.IsType<OperationRefusals.NotStarted>(new OperationState().Complete(new OperationResult.Succeeded(), T1).Value);

        Assert.Equal(0.75, Moved(state.Progress(0.75, T1)).Next.Fraction);
        Assert.Equal(1d, Moved(state.Progress(1.5, T1)).Next.Fraction);
        Assert.Equal(0d, Moved(state.Progress(-0.5, T1)).Next.Fraction);

        Assert.IsType<OperationRefusals.CancelPending>((state with { CancelRequested = true }).Progress(0.5, T1).Value);
        Assert.IsType<OperationRefusals.AwaitingApproval>(awaiting.Progress(0.5, T2).Value);
        Assert.IsType<OperationRefusals.AlreadyDone>(completed.Next.Progress(0.5, T1).Value);
    }
}
