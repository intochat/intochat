using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Agents.Context.Rules;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents.Context;

[GenerateSerializer, Alias("agent-context.state")]
[ExportableState]
internal sealed record AgentContextState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public ContextEntry[] Entries { get; init; } = [];
}

[Neuron("agent-context", State = "agent-context")]
internal sealed class AgentContextNeuron(IServiceProvider services, ILogger<AgentContextNeuron>? logger = null)
    : Neuron<AgentContextState>, IAgentContext
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentContextNeuron>.Instance;
    private string FullKey => $"{Id.Brain.Value}/{Id.Key}";

    public async Task Set(ContextEntry entry)
    {
        ValidateEntry(entry);
        var caller = Context.Caller;
        var trust = ContextTrust.Of(caller);
        await Check("Set", HeldInterrupt(entry.Name, caller), await ByOwner(InterruptByOwner.Raises(entry) || InterruptByOwner.Holds(HeldEntry(entry.Name)), caller));
        var provenance = new EntryProvenance(CallerRules.IsApp(caller, out var app) ? app : CallerRules.ActsFor(caller) ?? "", Context.Time.GetUtcNow(), trust);
        var kept = entry with { Contracts = entry.Contracts.ToArray(), Tags = entry.Tags?.ToArray(), Provenance = provenance };
        var ignored = kept.EffectiveTags.Contains(ContextTags.Interrupt) && trust is not (ContextTrust.User or ContextTrust.Platform);
        var index = Array.FindIndex(State.Entries, item => item.Name == entry.Name);
        ContextEntry[] entries = index < 0 ? [.. State.Entries, kept] : [.. State.Entries[..index], kept, .. State.Entries[(index + 1)..]];
        var revision = State.Revision + 1;
        await Save(State with { Revision = revision, Entries = entries }, new ContextUpdated(FullKey, revision, entry.Name, ignored));
    }

    public async Task Remove(string name)
    {
        var index = Array.FindIndex(State.Entries, item => item.Name == name);
        if (index < 0)
        {
            return;
        }

        await Check("Remove", HeldInterrupt(name, Context.Caller), await ByOwner(InterruptByOwner.Holds(State.Entries[index]), Context.Caller));
        var revision = State.Revision + 1;
        ContextEntry[] entries = [.. State.Entries[..index], .. State.Entries[(index + 1)..]];
        await Save(State with { Revision = revision, Entries = entries }, new ContextRemoved(FullKey, revision, name));
    }

    public async Task<bool> Upsert(ContextEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (new InterruptClearedByTrust(HeldEntry(entry.Name), ContextTrust.App).Broken)
        {
            return false;
        }

        await Set(entry);
        return true;
    }

    public async Task<bool> Withdraw(string name)
    {
        if (new InterruptClearedByTrust(HeldEntry(name), ContextTrust.App).Broken)
        {
            return false;
        }

        await Remove(name);
        return true;
    }

    public Task<ContextSnapshot> Read()
        => Task.FromResult(new ContextSnapshot(State.Revision, State.Entries.ToArray()));

    private static void ValidateEntry(ContextEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 200)
        {
            throw new ArgumentException("A context entry needs a name of at most 200 characters.", nameof(entry));
        }

        if (entry.Text is null || entry.Text.Length > 32000)
        {
            throw new ArgumentException("A context entry holds text of at most 32000 characters.", nameof(entry));
        }

        if (entry.Contracts is null || entry.Contracts.Length > 128 || entry.Contracts.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A context entry names at most 128 non-empty contracts.", nameof(entry));
        }

        var tags = entry.Tags;
        if (tags is not null && (tags.Length > 8 || tags.Any(string.IsNullOrWhiteSpace)))
        {
            throw new ArgumentException("A context entry carries at most 8 non-empty tags.", nameof(entry));
        }
    }

    private ContextEntry? HeldEntry(string name)
        => State.Entries.FirstOrDefault(item => item.Name == name);

    private InterruptClearedByTrust HeldInterrupt(string name, Caller? caller)
        => new(HeldEntry(name), ContextTrust.Of(caller));

    private async Task<InterruptByOwner> ByOwner(bool touchesInterrupt, Caller? caller)
    {
        var trust = ContextTrust.Of(caller);
        var guarded = touchesInterrupt && (Id.Key == SecurityPosture.Key || trust == ContextTrust.User);
        var owner = guarded
            && trust is not ContextTrust.Platform
            && await InterruptByOwner.IsOwner(caller, Id.Brain, services.GetService<IBrainOwners>(), _logger);
        return new(guarded, trust, owner);
    }
}
