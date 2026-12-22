using DigitalBrain.Access;

namespace DigitalBrain.Confirmation;

public sealed record Answerer
{
    private Answerer(ConfirmationPrincipal principal, bool isPerson)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (isPerson && !principal.IsHuman)
        {
            throw new ArgumentException("Only a human principal may answer as a person.", nameof(isPerson));
        }

        Principal = principal;
        IsPerson = isPerson;
    }

    public ConfirmationPrincipal Principal { get; }

    public bool IsPerson { get; }

    public static Answerer Of(Caller? caller, BrainId brain)
    {
        if (caller is null)
        {
            throw new UnauthorizedAccessException("A confirmation is answered only by a stamped caller.");
        }
        if (caller.Brain != brain)
        {
            throw new UnauthorizedAccessException("This confirmation belongs to another brain.");
        }

        return new Answerer(PrincipalOf(caller), caller.IsPersonInPerson(brain));
    }

    public static Answerer Person(string id) => new(ConfirmationPrincipal.Person(id), isPerson: true);

    public static Answerer RelayedPerson(string id) => new(ConfirmationPrincipal.Person(id), isPerson: false);

    public static Answerer App(string id) => new(ConfirmationPrincipal.App(id), isPerson: false);

    public static Answerer Agent(string id) => new(ConfirmationPrincipal.Agent(id), isPerson: false);

    public static Answerer From(ConfirmationPrincipal principal, bool direct = false)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return new Answerer(principal, isPerson: direct && principal.IsHuman);
    }

    internal static ConfirmationPrincipal PrincipalOf(Caller caller) => caller.Actor switch
    {
        Actor.Person p => ConfirmationPrincipal.Person(p.Principal),
        Actor.App a => ConfirmationPrincipal.App(string.IsNullOrEmpty(a.Key) ? a.For.Principal : a.Key),
        Actor.Agent ag => ConfirmationPrincipal.Agent(ag.For.Principal),
        _ => ConfirmationPrincipal.Agent("unknown"),
    };
}
