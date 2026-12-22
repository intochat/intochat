using DigitalBrain.Rules;

namespace DigitalBrain.Operations;

public static class OperationStages
{
    public sealed record NotStarted;

    public sealed record Running(bool Approved);

    public sealed record Cancelling;

    public sealed record AwaitingApproval(string PlanId);

    public sealed record Done(OperationResult Result);
}

public union OperationStage(
    OperationStages.NotStarted,
    OperationStages.Running,
    OperationStages.Cancelling,
    OperationStages.AwaitingApproval,
    OperationStages.Done);

public static class OperationRefusals
{
    public sealed record NotStarted() : Refusal("operation.not-started")
    {
        public override string Message => "The operation has not begun.";
    }

    public sealed record AlreadyDone() : Refusal("operation.already-done")
    {
        public override string Message => "The operation has already ended.";
    }

    public sealed record CancelPending() : Refusal("operation.cancel-pending")
    {
        public override string Message => "The operation is being cancelled.";
    }

    public sealed record ApprovalAsked() : Refusal("operation.approval-asked")
    {
        public override string Message => "The operation already asked for approval.";
    }

    public sealed record AwaitingApproval() : Refusal("operation.awaiting-approval")
    {
        public override string Message => "The operation is waiting for approval.";
    }

    public sealed record NotAwaitingApproval() : Refusal("operation.not-awaiting-approval")
    {
        public override string Message => "The operation is not waiting for approval.";
    }

    public sealed record PlanMismatch(string Asked, string Answered) : Refusal("operation.plan-mismatch")
    {
        public override string Message => $"The answer is for plan {Answered}, but the operation asked about plan {Asked}.";
    }
}
