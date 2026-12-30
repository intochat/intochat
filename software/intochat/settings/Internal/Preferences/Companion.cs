using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Preferences;

[GrainType("os.companion"), OwnerSurface]
internal sealed partial class Companion(
    [PersistentState("os-companion", "brain-state")] IPersistentState<CompanionConfig> state)
    : Neuron<CompanionConfig>(state), ICompanion
{
    private static readonly HashSet<string> ValidMascotIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "ino", "sizzy", "yasya", "vex", "ember",
        "mochi", "nyx", "pip", "bramble", "kumo",
    };

    public Task<CompanionConfig> Read() => Task.FromResult(State);

    public async Task<CompanionConfig> SetEnabled(bool enabled)
    {
        this.RequireSameBrain();
        var next = State with { Enabled = enabled };
        await Save(next, new CompanionChanged(next));
        return next;
    }

    public async Task<CompanionConfig> SelectMascot(string mascotId)
    {
        this.RequireSameBrain();
        var normalized = string.IsNullOrWhiteSpace(mascotId) ? "ino" : mascotId.Trim().ToLowerInvariant();
        if (!ValidMascotIds.Contains(normalized))
        {
            normalized = "ino";
        }

        var next = State with { MascotId = normalized };
        await Save(next, new CompanionChanged(next));
        return next;
    }

    public async Task<CompanionConfig> Configure(string mascotId, bool enabled)
    {
        this.RequireSameBrain();
        var normalized = string.IsNullOrWhiteSpace(mascotId) ? "ino" : mascotId.Trim().ToLowerInvariant();
        if (!ValidMascotIds.Contains(normalized))
        {
            normalized = "ino";
        }

        var next = State with { MascotId = normalized, Enabled = enabled };
        if (next == State)
        {
            return State;
        }

        await Save(next, new CompanionChanged(next));
        return next;
    }

    public async Task<CompanionConfig> SetMatchThemeFlavor(bool enabled)
    {
        this.RequireSameBrain();
        var next = State with { MatchThemeFlavor = enabled };
        await Save(next, new CompanionChanged(next));
        return next;
    }
}
