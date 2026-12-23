using IntoChat.Rules;

namespace IntoChat.Confirmation;

public static class ConfirmationRefusals
{
    public sealed record AlreadyAsked(string PlanId) : Refusal("confirmation.already-asked")
    {
        public override string Message => "This question was already asked.";
    }

    public sealed record AlreadyRequested(string PlanId) : Refusal("confirmation.already-requested")
    {
        public override string Message => "This confirmation plan was already requested.";
    }

    public sealed record TooManyWaiting() : Refusal("confirmation.too-many-waiting")
    {
        public override string Message => $"This raiser already has {ConfirmationState.PendingLimit} confirmations waiting.";
    }

    public sealed record PersonOnly(string PlanId) : Refusal("confirmation.person-only")
    {
        public override string Message => "Only a person answers this question.";
    }

    public sealed record NotOpen(string PlanId) : Refusal("confirmation.not-open")
    {
        public override string Message => "This question is no longer waiting for an answer.";
    }

    public sealed record InvalidOption(string PlanId, int OptionIndex) : Refusal("confirmation.invalid-option")
    {
        public override string Message => $"Option index {OptionIndex} is not valid for this question.";
    }

    public sealed record NotRaiser(string PlanId) : Refusal("confirmation.not-raiser")
    {
        public override string Message => "Only who raised this question withdraws it.";
    }
}
