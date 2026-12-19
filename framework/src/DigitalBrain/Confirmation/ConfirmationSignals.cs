namespace DigitalBrain.Confirmation;

[Signal("confirmation.requested")]
public sealed record ConfirmationRequested(string PlanId, ConfirmationPlan Plan, ConfirmationPrincipal Requester, ConfirmationPolicy Policy, DateTimeOffset ExpiresAt) : Signal;

[Signal("confirmation.resolved")]
public sealed record ConfirmationResolved(
    string PlanId,
    ConfirmationAction Action,
    string TargetLabel,
    ConfirmationPrincipal Requester,
    ConfirmationPrincipal? Approver,
    ConfirmationPolicy Policy,
    ConfirmationOutcome Outcome,
    ConfirmationDenyReason Reason,
    bool Skipped,
    DateTimeOffset At,
    int? SelectedOptionIndex = null,
    string? SelectedOption = null) : Signal;
