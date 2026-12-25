using Microsoft.Agents.AI;

namespace IntoChat.Assistant;

public sealed class ResonanceContextProvider : AIContextProvider
{
    private readonly CognitivePreflightResult? _preflight;
    private readonly CapabilityGapAdvisory? _advisory;
    private readonly string? _staticInstructions;

    public ResonanceContextProvider(string? staticInstructions)
        => _staticInstructions = string.IsNullOrWhiteSpace(staticInstructions) ? null : staticInstructions;

    public ResonanceContextProvider(
        CognitivePreflightResult preflight,
        CapabilityGapAdvisory? advisory = null)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _advisory = advisory;
    }

    public string? BuildInstructions()
    {
        if (_preflight is null)
        {
            return _staticInstructions;
        }

        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(_preflight.PlaybookInstructions))
        {
            parts.Add("Resonant Knowledge:\n" + _preflight.PlaybookInstructions);
        }

        if (_preflight.MemorySnippets.Length > 0)
        {
            parts.Add("Relevant Memory:\n- " + string.Join("\n- ", _preflight.MemorySnippets));
        }

        if (_advisory is { HasGap: true, Guidance: not null })
        {
            parts.Add("Capability Advisory:\n" + _advisory.Guidance);
        }

        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(new AIContext { Instructions = BuildInstructions() });
}
