using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Agents;

[GenerateSerializer, Alias("assistant.agent-directory-state")]
internal sealed class AgentDirectoryState
{
    [Id(0)] public Dictionary<string, AgentDefinition> Agents { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

[GrainType(IAgentDirectory.TypeName)]
internal sealed class AgentDirectory(
    [PersistentState("agent-directory", "brain-state")] IPersistentState<AgentDirectoryState> state)
    : Neuron<AgentDirectoryState>(state), IAgentDirectory
{
    private static AgentDefinition CreateDefaultPrimary() => new()
    {
        Handle = IAgentDirectory.PrimaryAgentHandle,
        DisplayName = "Ino",
        Description = "Personal AI assistant in IntoChat.",
        Tone = "warm, clear, and concise",
        IncludeComponentOperations = true,
    };

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        var dirty = false;
        if (!State.Agents.TryGetValue(IAgentDirectory.PrimaryAgentHandle, out var primary) || primary is null)
        {
            State.Agents[IAgentDirectory.PrimaryAgentHandle] = CreateDefaultPrimary();
            dirty = true;
        }
        else if (string.IsNullOrWhiteSpace(primary.DisplayName)
                 || string.Equals(primary.DisplayName.Trim(), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase))
        {
            State.Agents[IAgentDirectory.PrimaryAgentHandle] = primary with
            {
                Handle = IAgentDirectory.PrimaryAgentHandle,
                DisplayName = "Ino",
                Tone = string.IsNullOrWhiteSpace(primary.Tone) ? "warm, clear, and concise" : primary.Tone.Trim(),
            };
            dirty = true;
        }

        if (dirty)
        {
            await Store(State);
        }
    }

    public Task<AgentDefinition> GetPrimaryAsync(CancellationToken ct = default)
        => Task.FromResult(State.Agents[IAgentDirectory.PrimaryAgentHandle]);

    public Task<AgentDefinition?> GetAsync(string handle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handle)
            || string.Equals(handle.Trim(), ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<AgentDefinition?>(State.Agents[IAgentDirectory.PrimaryAgentHandle]);
        }

        return Task.FromResult(State.Agents.TryGetValue(handle.Trim(), out var def) ? def : null);
    }

    public Task<AgentDefinition[]> ListAsync(CancellationToken ct = default)
        => Task.FromResult(State.Agents.Values.OrderBy(static a => a.Handle, StringComparer.OrdinalIgnoreCase).ToArray());

    public async Task<AgentDefinition> UpsertAsync(AgentDefinition definition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var normalized = AgentDefinitionRules.Normalize(definition);
        var handle = string.IsNullOrWhiteSpace(normalized.Handle)
            ? DeriveHandle(normalized.DisplayName)
            : normalized.Handle.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized.DisplayName))
        {
            throw new ArgumentException("Agent DisplayName cannot be empty.", nameof(definition));
        }

        normalized = normalized with
        {
            Handle = handle,
            DisplayName = normalized.DisplayName.Trim(),
            Tone = string.IsNullOrWhiteSpace(normalized.Tone) ? "warm, clear, and concise" : normalized.Tone.Trim(),
        };
        AgentDefinitionRules.Validate(normalized);

        var existed = State.Agents.TryGetValue(handle, out var previous);
        State.Agents[handle] = normalized;
        await Save(State, new AgentDirectoryChanged(
            Id.Brain.Value,
            handle,
            previous?.DisplayName ?? string.Empty,
            normalized.DisplayName,
            existed ? "updated" : "created"));
        return normalized;
    }

    public async Task<AgentDefinition> RenamePrimaryAsync(
        string displayName,
        string? tone = null,
        string? instructions = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var trimmed = displayName.Trim();
        var current = State.Agents[IAgentDirectory.PrimaryAgentHandle];
        var next = current with
        {
            Handle = IAgentDirectory.PrimaryAgentHandle,
            DisplayName = trimmed,
            Tone = string.IsNullOrWhiteSpace(tone) ? current.Tone : tone.Trim(),
            Instructions = instructions ?? current.Instructions,
        };
        State.Agents[IAgentDirectory.PrimaryAgentHandle] = next;
        await Save(State, new AgentDirectoryChanged(
            Id.Brain.Value,
            IAgentDirectory.PrimaryAgentHandle,
            current.DisplayName,
            next.DisplayName,
            "updated"));
        return next;
    }

    public async Task<bool> DeleteAsync(string handle, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        var norm = handle.Trim();
        if (string.Equals(norm, IAgentDirectory.PrimaryAgentHandle, StringComparison.OrdinalIgnoreCase)
            || string.Equals(norm, ChatDefaults.DefaultAgentId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Cannot delete the primary assistant definition.");
        }

        if (!State.Agents.Remove(norm, out var removed))
        {
            return false;
        }

        await Save(State, new AgentDirectoryChanged(
            Id.Brain.Value,
            norm,
            removed.DisplayName,
            string.Empty,
            "removed"));
        return true;
    }

    private static string DeriveHandle(string displayName)
    {
        var chars = displayName.Trim().ToLowerInvariant()
            .Select(static c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? $"agent-{Guid.NewGuid():N}"[..14] : slug;
    }
}
