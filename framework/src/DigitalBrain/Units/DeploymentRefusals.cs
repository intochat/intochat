using DigitalBrain.Rules;

namespace DigitalBrain.Units;

public static class DeploymentRefusals
{
    public sealed record NothingStaged() : Refusal("deploy.nothing-staged")
    {
        public override string Message => "No new version is waiting.";
    }

    public sealed record NotWaiting(string Alias) : Refusal("deploy.not-waiting")
    {
        public override string Message => $"The new version is not waiting for '{Alias}'.";
    }

    public sealed record NeedsChanged(string Alias, string Staged, string Approved) : Refusal("deploy.needs-changed")
    {
        public override string Message => $"The approval for '{Alias}' was for other needs than the new version declares; it must be asked again.";
    }

    public sealed record PlanMismatch(string Alias, string Asked, string Answered) : Refusal("deploy.plan-mismatch")
    {
        public override string Message => $"The answer for '{Alias}' is for plan {Answered}, but the deployment asked about plan {Asked}.";
    }

    public sealed record AliasOwned(string Alias, string Owner) : Refusal("deploy.alias-owned")
    {
        public override string Message => $"Alias '{Alias}' is already owned by source '{Owner}'.";
    }

    public sealed record InstallRefused(string Alias, string? Reason) : Refusal("deploy.install-refused")
    {
        public override string Message => Reason ?? $"Install of '{Alias}' refused.";
    }

    public sealed record BindingsRefused(string Alias, string Problem) : Refusal("deploy.bindings-refused")
    {
        public override string Message => $"the bindings of '{Alias}' are refused: {Problem}";
    }

    public sealed record Superseded() : Refusal("deploy.superseded")
    {
        public override string Message => "The new version was replaced before it went live.";
    }
}
