using System.Collections.Immutable;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.hosted-record")]
internal sealed record HostedScriptRecord(
    [property: Id(0)] string Name,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string EntryScript,
    [property: Id(4)] string Version,
    [property: Id(5)] string[] AllowedContracts,
    [property: Id(6)] string[] SubscribedSignals,
    [property: Id(7)] string ScriptSource,
    [property: Id(8)] int Status = 0,
    [property: Id(9)] DateTimeOffset? StartedAt = null,
    [property: Id(10)] string? LastError = null)
{
    public SavedScript ToSavedScript() => new(
        Name,
        string.IsNullOrWhiteSpace(Title) ? Name : Title,
        Summary ?? string.Empty,
        ScriptSource ?? string.Empty);
}

[GenerateSerializer, Alias("scripts.host-state")]
internal sealed record ScriptHostState(
    [property: Id(0)] ImmutableDictionary<string, HostedScriptRecord>? Scripts = null,
    [property: Id(1)] HostedScriptRecord[]? Records = null)
{
    public ScriptHostState() : this(null, []) { }
}

/// <summary>
/// Read-only archive neuron backing <see cref="IScriptHost"/> / <see cref="ISavedScripts"/>:
/// retains previously deployed C# script source for export and folds legacy <c>[Id(0)]</c>
/// dictionary state into the <c>[Id(1)]</c> array shape on activation.
/// </summary>
[Neuron("workspace.scripts")]
internal sealed class ScriptHostNeuron : Neuron<ScriptHostState>, ISavedScripts
{
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.Scripts is { Count: > 0 } legacy)
        {
            var merged = new Dictionary<string, HostedScriptRecord>(StringComparer.Ordinal);
            if (State.Records is { Length: > 0 } existing)
            {
                foreach (var record in existing)
                {
                    merged[record.Name] = record;
                }
            }

            foreach (var (key, record) in legacy)
            {
                var name = string.IsNullOrWhiteSpace(record.Name) ? key : record.Name;
                merged.TryAdd(name, record);
            }

            var migrated = merged.Values
                .OrderBy(static r => r.Name, StringComparer.Ordinal)
                .ToArray();

            await Store(State with { Scripts = null, Records = migrated }).ConfigureAwait(true);
        }
    }

    public Task<SavedScript[]> ListAsync(CancellationToken cancellationToken = default)
    {
        var source = State.Records is { Length: > 0 } records
            ? records
            : State.Scripts is { Count: > 0 } legacy
                ? legacy.Values.ToArray()
                : [];

        var views = source
            .OrderBy(static r => r.Name, StringComparer.Ordinal)
            .Select(static r => r.ToSavedScript())
            .ToArray();

        return Task.FromResult(views);
    }
}
