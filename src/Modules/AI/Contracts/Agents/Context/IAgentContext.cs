using DigitalBrain;
using DigitalBrain.Contracts;
using IntoChat.OS;

namespace IntoChat.OS.Modules.AI.Agents.Context;

// What an agent should know before it answers, as named slices each producer owns. The agent reads
// the latest snapshot at turn time; behaviors subscribe to the signals.
[NeuronAlias("agent-context"), DefaultNeuronType("agent-context")]
public interface IAgentContext
{
    // A person's entry tagged interrupt (one that stops the turn) is refused, on Set and on Remove of a held one, unless the
    // person owns the brain, acting directly or through a screen SecurityPosture.OwnerSurfaces lists (#809). The platform
    // always may; a model's or an app's interrupt is stored but never stops a turn, except in the security posture, which
    // refuses every caller but the owner and the platform.
    Task Set(ContextEntry entry);
    Task Remove(string name);
    // An entry a producer owns (an app's capabilities): set, or removed, unless a user's or the platform's interrupt holds
    // the name, whatever the caller's trust. Checked inside the neuron's turn, so an interrupt written just before is never
    // displaced. False when an interrupt held the name and nothing changed.
    Task<bool> Upsert(ContextEntry entry);
    Task<bool> Withdraw(string name);
    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves] Task<ContextSnapshot> Read();
}

// Who wrote an entry and how far to trust it; the neuron stamps this from the capability caller, never from the payload.
public sealed record EntryProvenance(string Writer, DateTimeOffset At, string Trust);

// Text is what the model should know; Contracts are full type names of neuron contracts it may need for it.
// Tags route the entry to consumers; null means untagged (state persisted before tags existed).
public sealed record ContextEntry(string Name, string Text, string[] Contracts, string[]? Tags = null, EntryProvenance? Provenance = null)
{
    public string[] EffectiveTags => Tags ?? [];
}

public sealed record ContextSnapshot(long Revision, ContextEntry[] Entries);

public static class ContextTags
{
    public const string Inference = "inference", Interrupt = "interrupt", UiFocus = "ui.focus";
}

public static class ContextTrust
{
    public const string User = "user", App = "app", Model = "model", Platform = "platform";

    public static string Of(DigitalBrain.Access.Caller? caller) => caller?.Actor switch
    {
        DigitalBrain.Access.Actor.Person => User,
        DigitalBrain.Access.Actor.Agent => Model,
        DigitalBrain.Access.Actor.Kernel or DigitalBrain.Access.Actor.Scheduler or DigitalBrain.Access.Actor.Module => Platform,
        _ => App,
    };
}

public static class ContextKeys
{
    public static string Of(string brain, string name) => $"{brain}/context/{name}";
}

// The brain's security posture: its interrupt stops the agents, so only the brain's owner or the platform raises, overwrites
// or clears it. The owner acts directly or through one of these shipped screens of the brain (Settings, whose Danger zone
// lives in settings.general, and the assistant's screen); the same screens carry the owner's interrupt in every other agent context.
public static class SecurityPosture
{
    public const string Key = "context/security.posture";

    // The entry Settings' stop writes, and the tag that also cancels the assistant's running flows (for good: Resume does not restart them).
    public const string StopEntry = "stop", CancelFlowsTag = "cancel-flows";

    // The reason Settings' stop writes; a view that shows the stop says something more useful in its place.
    public const string StopText = "Stopped from Settings.";

    // The owner's stop: the posture's stop entry, an interrupt the owner wrote (user trust; only the owner may, see #656).
    public static bool IsOwnerStop(ContextEntry? entry)
        => entry is { Name: StopEntry } && entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust == ContextTrust.User;

    public static readonly string[] OwnerSurfaces = ["app.settings", "settings.general", "chat.workspace"];
}
