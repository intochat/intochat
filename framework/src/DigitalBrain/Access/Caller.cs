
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
        Agency = platform ? new Agency.Platform() : agency ?? Agency.Of(actor, via, inside);
    }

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

    /// <summary>The brain's owner, present, in person or through a declared owner surface.</summary>
    public bool IsOwnerPresent => HumanPresent && Standing == Standing.Owner && Agency is Agency.Direct or Agency.OwnerSurface;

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
    public static string EdgeSurface(string appKey) => "edge:" + appKey;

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

    // Standing is relative to the brain: in another brain it is unproven until that brain's edge proves it.
    internal Caller ActingIn(BrainId brain)
        => new(Actor, brain, Conversation, Via, Inside, Component, standing: brain == Brain ? Standing : Standing.None, agency: Agency);

    internal Caller Through(string appKey)
        => Actor is Actor.Person or Actor.App ? new(new Actor.App(appKey, For!), Brain, Conversation, Via, Inside, Component, standing: Standing, agency: new Agency.App(appKey)) : this;

    // A hop sent by neuron `from` (of class `fromClass` when this process loaded it) keeps standing and downgrades agency: through a
    // declared owner surface of this brain a present person stays present, through anything else they are delegated.
    internal Caller Hop(NeuronId? via, bool inside, ComponentId? component = null, NeuronId? from = null, Type? fromClass = null)
        => new(Actor, Brain, Conversation, via, inside, component ?? Component, remoteVerified: false, Standing,
            from is null ? Agency : Agency.Hop(Agency, Brain, from, fromClass, IsOwnerPresent));

    internal Caller WithoutComponent()
        => Component is null ? this : new(Actor, Brain, Conversation, Via, Inside, component: null, remoteVerified: RemoteVerified, standing: Standing, agency: Agency);

    internal Caller WithAuthority(Standing standing, Agency agency)
        => new(Actor, Brain, Conversation, Via, Inside, Component, RemoteVerified, standing, agency);
}
