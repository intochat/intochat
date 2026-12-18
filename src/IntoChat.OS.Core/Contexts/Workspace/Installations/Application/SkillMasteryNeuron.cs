using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("apps.skill-overlay-record")]
internal sealed record SkillOverlayRecord(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string OverlayAnchor,
    [property: Id(2)] string Sha256,
    [property: Id(3)] string[] KnotIds,
    [property: Id(4)] string[] RuleIds,
    [property: Id(5)] string[] ScriptIds,
    [property: Id(6)] string[] HeadDomains,
    [property: Id(7)] string[] PersonalPreservedDomains,
    [property: Id(8)] bool Inhibited,
    [property: Id(9)] DateTimeOffset MasteredAt,
    [property: Id(10)] string[]? ScreenAppKeys = null)
{
    public SkillOverlayRecord()
        : this("", "", "", [], [], [], [], [], false, DateTimeOffset.UnixEpoch, null) { }
}

[GenerateSerializer, Alias("apps.skill-mastery-state")]
internal sealed record SkillMasteryState
{
    [Id(0)] public SkillOverlayRecord[] Overlays { get; init; } = [];
}

/// <summary>
/// Zero-shot skill overlay installer and inhibitor (<c>[Neuron("apps.skill-mastery")]</c>, #1050):
/// verifies Ed25519 signature + <see cref="BundlePrivacyAndSafetyScanner"/> + <see cref="PeMetadataSafetyVerifier"/>,
/// binds required <c>[EntityContract]</c>s via <see cref="ICapabilitySatisfaction"/>, validates/aligns
/// <see cref="VectorTag"/> spaces via <see cref="ProcrustesCompassAligner"/>, dry-runs <c>.feature</c> specs,
/// and mounts a non-destructive <c>skill:{publisher}/{slug}</c> overlay with 1-turn <c>-1.0f</c> inhibition
/// and zero-residual uninstall.
/// </summary>
[Neuron("apps.skill-mastery")]
[OwnerSurface]
internal sealed partial class SkillMasteryNeuron(
    IServiceProvider? services = null,
    ICapabilityCas? cas = null,
    ICapabilitySatisfaction? satisfaction = null,
    IInstallationStore? ledger = null,
    IRoslynSandboxBridge? roslynBridge = null,
    TimeProvider? clock = null,
    ILogger<SkillMasteryNeuron>? logger = null) : Neuron<SkillMasteryState>, ISkillMastery
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<SkillMasteryNeuron>.Instance;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        var normalized = NormalizeOverlays(State.Overlays, out var changed);
        if (changed)
        {
            await Store(State with { Overlays = normalized }).ConfigureAwait(true);
        }
    }

    [On]
    public async Task On(InstallationChanged changed)
    {
        if (changed is null || (changed.Kind != CapabilityKind.Skill && changed.Kind != CapabilityKind.Experience) || changed.Installed)
        {
            return;
        }

        var canonicalRef = SkillIdentityMigration.NormalizeRef(changed.Id);
        var overlays = NormalizeOverlays(State.Overlays, out _);
        var existing = overlays.FirstOrDefault(o =>
            string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase));

        if (Context.ClassOf("ai.decision-gate") is not null)
        {
            var gate = Brain.Get<IDecisionGate>(IDecisionGate.DefaultKey);
            await gate.RemoveSkillHeadAsync(canonicalRef.Key, CancellationToken.None).ConfigureAwait(true);
        }

        if (existing is null)
        {
            return;
        }

        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            foreach (var scriptId in existing.ScriptIds)
            {
                if (!string.IsNullOrWhiteSpace(scriptId))
                {
                    _ = await host.Unmount(scriptId, CancellationToken.None).ConfigureAwait(true);
                }
            }
        }

        var remaining = overlays
            .Where(o => !string.Equals(SkillIdentityMigration.NormalizeId(o.SkillId), canonicalRef.Key, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        await Store(State with { Overlays = remaining }).ConfigureAwait(true);
    }

}
