using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.System;


[GrainType("os.companion"), OwnerSurface]
internal sealed partial class CompanionNeuron(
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
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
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
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
        return next;
    }

    public async Task<CompanionConfig> SetMatchThemeFlavor(bool enabled)
    {
        this.RequireSameBrain();
        var next = State with { MatchThemeFlavor = enabled };
        await Save(next, new CompanionChanged(next)).ConfigureAwait(true);
        return next;
    }
}