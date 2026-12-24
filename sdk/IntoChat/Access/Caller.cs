
using IntoChat.Capabilities;
using IntoChat.Capabilities.Identity;
using IntoChat.Software;

namespace IntoChat.Access;

public sealed record Caller
{
    internal Caller(Actor actor, BrainId brain, string? conversation = null, NeuronId? via = null, bool inside = false, SoftwareId? software = null, bool remoteVerified = false,
        Standing standing = Standing.None, Agency? agency = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Actor = actor;
        Brain = brain;
        Conversation = conversation;
        Via = via;
        Inside = inside;
        Software = software;
        RemoteVerified = remoteVerified;
        var platform = actor.IsPlatform;
        Standing = platform ? Standing.None : standing;
        Agency = platform ? new Agency.Platform() : Consistent(agency ?? Agency.Of(actor, via, inside), via, inside);
    }

    private static Agency Consistent(Agency agency, NeuronId? via, bool inside)
    {
        var holds = agency switch
        {
            Agency.Direct => via is null && !inside,
            Agency.OwnerSurface { Surface: var surface } => via is { } neuron
                ? string.Equals(neuron.Type, surface, StringComparison.Ordinal)
                : !inside && surface.StartsWith(EdgeSurfacePrefix, StringComparison.Ordinal),
            _ => true,
        };
        return holds ? agency : Agency.Delegated.Undeclared(via?.Type ?? InsideDelegate);
    }

    private const string InsideDelegate = "inside";
    private const string EdgeSurfacePrefix = "edge:";

    public Actor Actor { get; }

    public BrainId Brain { get; }

    public string? Conversation { get; }

    public NeuronId? Via { get; }

    public bool Inside { get; }

    public SoftwareId? Software { get; }

    public bool RemoteVerified { get; }

    public Standing Standing { get; }

    public Agency Agency { get; }

    public bool HumanPresent => Actor switch
    {
        Actor.Person => true,
        Actor.App app => Agency is Agency.OwnerSurface { Surface: var surface } && string.Equals(surface, EdgeSurface(app.Key), StringComparison.Ordinal),
        _ => false,
    };

    public bool IsPersonInPerson(BrainId brain) => Brain == brain && !RemoteVerified
        && Actor is Actor.Person { Principal: { Length: > 0 } principal }
        && !AppPrincipal.IsApp(principal) && Agency is Agency.Direct && Conversation is null;

    public bool IsOwnerPresent => HumanPresent && Standing == Standing.Owner && Agency is Agency.Direct or Agency.OwnerSurface;

    public bool CanInvokePersonOnly(BrainId targetBrain)
    {
        if (Actor is Actor.Kernel)
        {
            return true;
        }

        var effectiveBrain = targetBrain.IsSystem ? Brain : targetBrain;
        if (RemoteVerified || Brain != effectiveBrain || Conversation is not null)
        {
            return false;
        }

        if (IsOwnerPresent && !AppPrincipal.IsApp(For?.Principal))
        {
            return true;
        }

        if (IsPersonInPerson(effectiveBrain))
        {
            return true;
        }

        return Actor is Actor.Person { Principal: { Length: > 0 } principal }
            && !AppPrincipal.IsApp(principal)
            && Agency is Agency.OwnerSurface;
    }

    public bool IsOwnerAct(string act)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(act);
        return IsOwnerPresent
            || (Standing == Standing.Owner && Agency is Agency.Delegated { OwnerPresentOrigin: true, Acts: var acts } && acts.Contains(act, StringComparer.Ordinal));
    }

    public static string EdgeSurface(string appKey) => EdgeSurfacePrefix + appKey;

    public bool Direct => Via is null && !Inside;

    public Actor.Person? For => Actor.ResolvePerson();

    public bool IsApp => Actor is Actor.App
        || (Actor is Actor.Person person && AppPrincipal.IsApp(person.Principal));

    public string? AppKey => Actor switch
    {
        Actor.App app => app.Key,
        Actor.Agent => CallerApps.Assistant,
        _ => null,
    };

    public static Caller OfPerson(BrainId brain, string handle)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        return new(new Actor.Person(handle, handle), brain, standing: Standing.Owner);
    }

    internal static Caller OfKernel(BrainId brain, NeuronId? via = null) => new(new Actor.Kernel(), brain, null, via, inside: true);

    internal static Caller OfScheduler(BrainId brain) => new(new Actor.Scheduler(), brain, inside: true);

    internal Caller ActingIn(BrainId brain)
        => new(Actor, brain, Conversation, Via, Inside, Software, RemoteVerified, standing: brain == Brain ? Standing : Standing.None, agency: Agency);

    internal Caller Through(string appKey)
        => Actor is Actor.Person or Actor.App ? new(new Actor.App(appKey, For!), Brain, Conversation, Via, Inside, Software, standing: Standing, agency: new Agency.App(appKey)) : this;

    internal Caller Hop(NeuronId? via, bool inside, SoftwareId? software = null, NeuronId? from = null, Type? fromClass = null)
        => new(Actor, Brain, Conversation, via, inside, software ?? Software, remoteVerified: false, Standing,
            from is null ? Agency : Agency.Hop(Agency, Brain, from, fromClass, IsOwnerPresent));

    internal Caller WithoutSoftware()
        => Software is null ? this : new(Actor, Brain, Conversation, Via, Inside, software: null, remoteVerified: RemoteVerified, standing: Standing, agency: Agency);

    internal Caller AsReaction()
        => Agency is Agency.Direct or Agency.OwnerSurface
            ? new(Actor, Brain, Conversation, Via, Inside, Software, RemoteVerified, Standing, Agency.Delegated.Undeclared(ReactionDelegate, IsOwnerPresent))
            : this;

    private const string ReactionDelegate = "reaction";

    internal Caller WithAuthority(Standing standing, Agency agency)
        => new(Actor, Brain, Conversation, Via, Inside, Software, RemoteVerified, standing, agency);
}
