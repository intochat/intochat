
using DigitalBrain.Capabilities;
using DigitalBrain.Components;

namespace DigitalBrain.Access;

/// <summary>
/// The caller of the current call. No public constructor, no init accessor, not serializable.
/// </summary>
public sealed record Caller
{
    internal Caller(Actor actor, BrainId brain, string? conversation = null, NeuronId? via = null, bool inside = false, ComponentId? component = null, bool remoteVerified = false,
        Standing standing = Standing.None, Agency? agency = null)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Actor = actor;
        Brain = brain;
        Conversation = conversation;
        Via = via;
        Inside = inside;
        Component = component;
        RemoteVerified = remoteVerified;
        // The kernel, the scheduler and a module act for nobody: no standing, platform agency, whatever was passed.
        var platform = actor is Actor.Kernel or Actor.Scheduler or Actor.Module;
        Standing = platform ? Standing.None : standing;
        Agency = platform ? new Agency.Platform() : Consistent(agency ?? Agency.Of(actor, via, inside), via, inside);
    }

    // Agency never claims more than the caller's position shows, whoever built it (an edge mint, a hop, a wire read after the edge
    // filter set Inside, a reaction): Direct only outside the cluster with no intermediary neuron, OwnerSurface only through that
    // surface (or, for an edge app, at the edge). Anything else is delegated, with no owner-present origin.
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

    /// <summary>Who is behind this call.</summary>
    public Actor Actor { get; }

    /// <summary>The brain the caller acts in, decided at the edge after the membership check.</summary>
    public BrainId Brain { get; }

    /// <summary>The model conversation the call runs for.</summary>
    public string? Conversation { get; }

    /// <summary>The neuron whose proxy made this call.</summary>
    public NeuronId? Via { get; }

    /// <summary>Whether the sender is a grain of this cluster.</summary>
    public bool Inside { get; }

    /// <summary>The component that owns the neuron making this call, if any.</summary>
    public ComponentId? Component { get; }

    /// <summary>True only when this caller was minted after cryptographically verifying a remote sealed brain envelope.</summary>
    public bool RemoteVerified { get; }

    /// <summary>The standing of the human behind the call in <see cref="Brain"/>, proven at the edge (see <see cref="Access.Standing"/>).</summary>
    public Standing Standing { get; }

    /// <summary>How the human behind the call is acting (see <see cref="Access.Agency"/>).</summary>
    public Agency Agency { get; }

    /// <summary>
    /// The human behind the call is present: a person, or an edge app the edge proved them present on (an app whose agency is
    /// the owner surface <c>edge:{key}</c>, which only <see cref="EdgeAuthority.Stand"/> mints). An agent never is. The one
    /// place to audit what counts as presence.
    /// </summary>
    public bool HumanPresent => Actor switch
    {
        Actor.Person => true,
        Actor.App app => Agency is Agency.OwnerSurface { Surface: var surface } && string.Equals(surface, EdgeSurface(app.Key), StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>
    /// A person, in person, in <paramref name="brain"/>: a signed-in person (not an app principal) whose stamped agency is
    /// <see cref="Agency.Direct"/>, calling outside any model conversation, acting in <paramref name="brain"/> itself. Stricter than
    /// <see cref="HumanPresent"/>: no owner surface, no edge app, no relay, and never a person of another brain (a person the
    /// cross-cloud relay verified, or one acting in a brain other than the one the gate guards). It says nothing about standing:
    /// an owner-only gate also reads <see cref="IsOwnerPresent"/>. The one place to audit what counts as a person acting for themselves.
    /// </summary>
    public bool IsPersonInPerson(BrainId brain) => Brain == brain && !RemoteVerified
        && Actor is Actor.Person { Principal: { Length: > 0 } principal }
        && !AppPrincipal.IsApp(principal) && Agency is Agency.Direct && Conversation is null;

    /// <summary>The brain's owner, present, in person or through a declared owner surface.</summary>
    public bool IsOwnerPresent => HumanPresent && Standing == Standing.Owner && Agency is Agency.Direct or Agency.OwnerSurface;

    /// <summary>
    /// Whether this caller satisfies a <c>[PersonOnly]</c> gate targeting <paramref name="targetBrain"/>:
    /// either the kernel itself, or a non-remote human present in <paramref name="targetBrain"/> outside any model conversation
    /// (in person, via an owner surface, or as a present owner).
    /// </summary>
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

    /// <summary>
    /// The brain's owner doing <paramref name="act"/>: present (<see cref="IsOwnerPresent"/>), or through a declared
    /// <see cref="OwnerDelegateAttribute"/> that lists <paramref name="act"/> and was started by an owner-present act.
    /// </summary>
    public bool IsOwnerAct(string act)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(act);
        return IsOwnerPresent
            || (Standing == Standing.Owner && Agency is Agency.Delegated { OwnerPresentOrigin: true, Acts: var acts } && acts.Contains(act, StringComparer.Ordinal));
    }

    /// <summary>The owner-surface name an edge app gets when the edge proved its person present (for example <c>edge:cli</c>).</summary>
    public static string EdgeSurface(string appKey) => EdgeSurfacePrefix + appKey;

    /// <summary>A human directly: not routed through an intermediary neuron and not sent by a cluster grain.</summary>
    public bool Direct => Via is null && !Inside;

    /// <summary>The human person on whose behalf the call runs, if any.</summary>
    public Actor.Person? For => Actor switch
    {
        Actor.Person person => person,
        Actor.Agent agent => agent.For,
        Actor.App app => app.For,
        _ => null
    };

    internal static Caller OfKernel(BrainId brain, NeuronId? via = null) => new(new Actor.Kernel(), brain, null, via, inside: true);

    internal static Caller OfScheduler(BrainId brain) => new(new Actor.Scheduler(), brain, inside: true);

    // The same caller acting in another brain: actor, position, agency and provenance (RemoteVerified) carry over, never upgraded.
    // Standing is relative to the brain: in another brain it is unproven until that brain's edge proves it.
    internal Caller ActingIn(BrainId brain)
        => new(Actor, brain, Conversation, Via, Inside, Component, RemoteVerified, standing: brain == Brain ? Standing : Standing.None, agency: Agency);

    internal Caller Through(string appKey)
        => Actor is Actor.Person or Actor.App ? new(new Actor.App(appKey, For!), Brain, Conversation, Via, Inside, Component, standing: Standing, agency: new Agency.App(appKey)) : this;

    // A hop sent by neuron `from` (of class `fromClass` when this process loaded it) keeps standing and downgrades agency: through a
    // declared owner surface of this brain a present person stays present, through anything else they are delegated.
    internal Caller Hop(NeuronId? via, bool inside, ComponentId? component = null, NeuronId? from = null, Type? fromClass = null)
        => new(Actor, Brain, Conversation, via, inside, component ?? Component, remoteVerified: false, Standing,
            from is null ? Agency : Agency.Hop(Agency, Brain, from, fromClass, IsOwnerPresent));

    internal Caller WithoutComponent()
        => Component is null ? this : new(Actor, Brain, Conversation, Via, Inside, component: null, remoteVerified: RemoteVerified, standing: Standing, agency: Agency);

    // A reaction is the brain's own work run for the caller that carried the delivery: never the person in person. A present person
    // becomes delegated to the reaction (an owner-present origin); delegated, app and platform agency stay as they are.
    internal Caller AsReaction()
        => Agency is Agency.Direct or Agency.OwnerSurface
            ? new(Actor, Brain, Conversation, Via, Inside, Component, RemoteVerified, Standing, Agency.Delegated.Undeclared(ReactionDelegate, IsOwnerPresent))
            : this;

    private const string ReactionDelegate = "reaction";

    internal Caller WithAuthority(Standing standing, Agency agency)
        => new(Actor, Brain, Conversation, Via, Inside, Component, RemoteVerified, standing, agency);
}
