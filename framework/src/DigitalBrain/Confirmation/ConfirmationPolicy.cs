using DigitalBrain.Units;

namespace DigitalBrain.Confirmation;

public enum ConfirmationPolicy
{
    DestructiveOnly = 0,

    Always = 1,

    Never = 2,
}

public enum ConfirmationOutcome
{
    Approved,

    Denied,

    Expired,
}

public enum ConfirmationDenyReason
{
    None,

    ByPerson,

    SelfApproval,

    Expired,

    PlanInvalid,
}

public enum PrincipalKind
{
    Person,

    App,

    Agent,
}

public sealed record ConfirmationPrincipal(string Id, PrincipalKind Kind)
{
    public bool IsHuman => Kind == PrincipalKind.Person;

    public static ConfirmationPrincipal Person(string id) => new(Named(id), PrincipalKind.Person);

    public static ConfirmationPrincipal App(string id) => new(Named(id), PrincipalKind.App);

    public static ConfirmationPrincipal Agent(string id) => new(Named(id), PrincipalKind.Agent);

    private static string Named(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return id;
    }
}

public static class ConfirmationRules
{
    public static TimeSpan DefaultExpiry { get; } = TimeSpan.FromMinutes(5);

    public static bool Asks(ConfirmationPolicy policy, ConfirmationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return policy != ConfirmationPolicy.Never
            && (plan.RequiresPerson || plan.Destructive || policy == ConfirmationPolicy.Always);
    }
}
