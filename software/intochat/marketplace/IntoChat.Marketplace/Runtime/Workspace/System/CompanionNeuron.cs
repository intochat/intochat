using IntoChat.Access;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps;

internal interface ICompanionGrain : ICompanion, IGrainWithStringKey;

[GrainType("os.companion"), OwnerSurface]
public sealed partial class CompanionNeuron(
    [PersistentState("os-companion", "brain-state")] IPersistentState<CompanionConfig> state)
    : AggregateGrainBase<CompanionConfig>(state), ICompanionGrain
{
    private static readonly HashSet<string> ValidMascotIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "ino", "sizzy", "yasya", "vex", "ember",
        "mochi", "nyx", "pip", "bramble", "kumo",
    };

    public Task<CompanionConfig> Read() => Task.FromResult(State);

    public async Task<CompanionConfig> SetEnabled(bool enabled)
    {
        RequireSameBrain();
        var next = State with { Enabled = enabled };
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
        return next;
    }

    public async Task<CompanionConfig> SelectMascot(string mascotId)
    {
        RequireSameBrain();
        var normalized = string.IsNullOrWhiteSpace(mascotId) ? "ino" : mascotId.Trim().ToLowerInvariant();
        if (!ValidMascotIds.Contains(normalized))
        {
            normalized = "ino";
        }

        var next = State with { MascotId = normalized };
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
        return next;
    }

    public async Task<CompanionConfig> SetMatchThemeFlavor(bool enabled)
    {
        RequireSameBrain();
        var next = State with { MatchThemeFlavor = enabled };
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
        return next;
    }
}
