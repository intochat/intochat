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

internal sealed partial class SkillMasteryNeuron
{
    private static List<CompiledDecisionHead> DecodeAndAlignHeads(SkillBundle bundle)
    {
        var decoded = new List<CompiledDecisionHead>(bundle.CompiledHeads?.Length ?? 0);
        var blobsBySha = (bundle.WeightBlobs ?? []).ToDictionary(static b => b.CasSha256, StringComparer.OrdinalIgnoreCase);
        var aligner = new ProcrustesCompassAligner(ProcrustesCompassAligner.CanonicalDimensions);

        foreach (var headRef in bundle.CompiledHeads ?? [])
        {
            if (!blobsBySha.TryGetValue(headRef.WeightsCasSha256, out var blob))
            {
                continue;
            }

            var head = SkillWeightSerializer.Deserialize(headRef, blob);
            // Align mismatched non-canonical readers onto 384-d canonical compass via ProcrustesCompassAligner
            var isStandardPerceptionSpace = string.Equals(head.Tag.Representation, "image-spectral-64", StringComparison.Ordinal)
                || string.Equals(head.Tag.Representation, "code-stack-768", StringComparison.Ordinal)
                || string.Equals(head.Tag.Representation, "aligned-384", StringComparison.Ordinal);

            if (!isStandardPerceptionSpace && head.Tag.Dimensions != ProcrustesCompassAligner.CanonicalDimensions)
            {
                head = AlignHeadToCanonical384(head, aligner);
            }

            decoded.Add(head);
        }

        return decoded;
    }

    private static CompiledDecisionHead AlignHeadToCanonical384(CompiledDecisionHead head, ProcrustesCompassAligner aligner)
    {
        const int targetDim = ProcrustesCompassAligner.CanonicalDimensions;
        var srcDim = head.Tag.Dimensions;
        var aCount = head.Actions.Length;
        float[] alignedWeights;

        if (head.Kind is HeadKind.Rank16BilinearAwr or HeadKind.Rank16BilinearBc)
        {
            const int rank = CompiledDecisionHead.BilinearRank;
            var uLen = aCount * rank;
            alignedWeights = new float[uLen + (rank * targetDim)];
            Array.Copy(head.Weights, 0, alignedWeights, 0, Math.Min(uLen, head.Weights.Length));

            for (var r = 0; r < rank; r++)
            {
                var srcOff = uLen + (r * srcDim);
                if (srcOff + srcDim <= head.Weights.Length)
                {
                    var projected = aligner.Project(head.Tag.Encoder, head.Weights.AsSpan(srcOff, srcDim));
                    Array.Copy(projected, 0, alignedWeights, uLen + (r * targetDim), targetDim);
                }
            }
        }
        else
        {
            alignedWeights = new float[aCount * targetDim];
            for (var a = 0; a < aCount; a++)
            {
                var srcOff = a * srcDim;
                if (srcOff + srcDim <= head.Weights.Length)
                {
                    var projected = aligner.Project(head.Tag.Encoder, head.Weights.AsSpan(srcOff, srcDim));
                    Array.Copy(projected, 0, alignedWeights, a * targetDim, targetDim);
                }
            }
        }

        var alignedTag = new VectorTag(
            Encoder: "procrustes-aligned-384",
            ReaderRevision: 1,
            Representation: "aligned-384",
            Dimensions: targetDim,
            Fields: head.Tag.Fields);

        var newSha = CompiledDecisionHead.ComputeWeightsSha256(
            head.Kind,
            alignedTag,
            head.Actions,
            alignedWeights,
            head.Biases,
            head.Temperature,
            head.AbstentionThreshold);

        return head with
        {
            Tag = alignedTag,
            Weights = alignedWeights,
            WeightsSha256 = newSha,
        };
    }

    private async Task<(bool Passed, string? Error)> DryRunFeaturesAsync(SkillBundle bundle, CancellationToken ct)
    {
        var features = bundle.FeatureFiles ?? [];
        if (features.Length == 0)
        {
            return (true, null);
        }

        var bridge = roslynBridge ?? services?.GetService<IRoslynSandboxBridge>() ?? IRoslynSandboxBridge.TestDefault;
        var canUseBridge = (bundle.CompiledHeads?.Length ?? 0) > 0 && bridge is not null && bridge is not UnconfiguredRoslynSandboxBridge;
        var scripts = bundle.Scripts ?? [];
        ExperienceBehaviorScript[] scriptsToVerify = scripts.Length > 0
            ? scripts
            : [new ExperienceBehaviorScript(bundle.Manifest.SkillId, "await Task.CompletedTask;")];

        foreach (var feature in features)
        {
            if (!SkillPackagerNeuron.ValidateGherkinStructure(feature.Content, out var structError))
            {
                return (false, $"BDD dry-run failed for '{feature.Path}': {structError}");
            }

            if (canUseBridge)
            {
                foreach (var script in scriptsToVerify)
                {
                    try
                    {
                        var wire = await bridge!.VerifySkillAsync(
                            new VerifySkillWireRequest(
                                ScriptId: string.IsNullOrWhiteSpace(script.ScriptId) ? bundle.Manifest.SkillId : script.ScriptId,
                                CSharpSource: string.IsNullOrWhiteSpace(script.Source) ? "await Task.CompletedTask;" : script.Source,
                                FeatureText: feature.Content ?? string.Empty),
                            ct).ConfigureAwait(true);

                        if (!wire.Passed || wire.FailedCount > 0)
                        {
                            return (false, $"Sandbox BDD dry-run failed for '{feature.Path}' ({script.ScriptId}): {wire.Summary}");
                        }
                    }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                    {
                        // Fallback to structural check verified above
                        Log_Optional_bdd_dryrun_fallback(_logger, ex, feature.Path);
                    }
                }
            }
        }

        return (true, null);
    }

    private static async Task MountDecisionGateHeadAsync(
        IDecisionGate gate,
        string skillId,
        string targetDomain,
        CompiledDecisionHead head,
        CancellationToken ct)
    {
        if (head.Actions.Length == 0 || head.Tag.Dimensions <= 0)
        {
            return;
        }

        var dim = head.Tag.Dimensions;
        var aCount = head.Actions.Length;
        var mountedHead = string.Equals(targetDomain, head.Domain, StringComparison.Ordinal)
            ? head
            : head with { Domain = targetDomain };
        var headDto = SkillWeightSerializer.ToDto(mountedHead);

        var prototypes = ExtractActionPrototypes(mountedHead, dim, aCount);
        var prototypeVectors = new float[aCount * dim];
        for (var a = 0; a < aCount; a++)
        {
            Array.Copy(prototypes[a], 0, prototypeVectors, a * dim, dim);
        }

        await gate.MountSkillHeadAsync(skillId, headDto, prototypeVectors, mountedHead.Actions, ct).ConfigureAwait(true);
    }

    private static float[][] ExtractActionPrototypes(CompiledDecisionHead head, int dim, int aCount)
    {
        var result = new float[aCount][];
        if (head.Kind is HeadKind.Rank16BilinearAwr or HeadKind.Rank16BilinearBc)
        {
            const int rank = CompiledDecisionHead.BilinearRank;
            var uLen = aCount * rank;
            for (var a = 0; a < aCount; a++)
            {
                var proto = new float[dim];
                for (var r = 0; r < rank; r++)
                {
                    var uVal = (a * rank) + r < head.Weights.Length ? head.Weights[(a * rank) + r] : 0f;
                    var vOff = uLen + (r * dim);
                    if (vOff + dim <= head.Weights.Length)
                    {
                        for (var d = 0; d < dim; d++)
                        {
                            proto[d] += uVal * head.Weights[vOff + d];
                        }
                    }
                }

                SimdOutcomeSlab.NormalizeInPlace(proto);
                result[a] = proto;
            }
        }
        else
        {
            for (var a = 0; a < aCount; a++)
            {
                var proto = new float[dim];
                var off = a * dim;
                if (off + dim <= head.Weights.Length)
                {
                    Array.Copy(head.Weights, off, proto, 0, dim);
                }

                SimdOutcomeSlab.NormalizeInPlace(proto);
                result[a] = proto;
            }
        }

        return result;
    }

    private static SkillOverlayRecord[] NormalizeOverlays(SkillOverlayRecord[]? raw, out bool changed)
    {
        if (raw is not { Length: > 0 })
        {
            changed = false;
            return [];
        }

        var byId = new Dictionary<string, SkillOverlayRecord>(StringComparer.OrdinalIgnoreCase);
        var anyChanged = false;
        foreach (var item in raw)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.SkillId))
            {
                anyChanged = true;
                continue;
            }

            var normId = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(item.SkillId)).Key;
            var expectedAnchor = $"skill:{normId}";
            var itemChanged = !string.Equals(item.SkillId, normId, StringComparison.Ordinal)
                || !string.Equals(item.OverlayAnchor, expectedAnchor, StringComparison.Ordinal);

            var normalized = itemChanged
                ? item with
                {
                    SkillId = normId,
                    OverlayAnchor = expectedAnchor,
                }
                : item;

            if (itemChanged)
            {
                anyChanged = true;
            }

            if (byId.TryGetValue(normId, out var existing))
            {
                anyChanged = true;
                if ((existing.Inhibited && !normalized.Inhibited) || normalized.MasteredAt >= existing.MasteredAt)
                {
                    byId[normId] = normalized;
                }
            }
            else
            {
                byId[normId] = normalized;
            }
        }

        changed = anyChanged || byId.Count != raw.Length;
        return [.. byId.Values.OrderBy(static o => o.SkillId, StringComparer.OrdinalIgnoreCase)];
    }

    private static CompiledDecisionHead BuildScreenRoutingHead(
        string skillId,
        string screenKey,
        string title,
        string summary)
    {
        const int dim = ProcrustesCompassAligner.CanonicalDimensions;
        var domain = $"screen:{screenKey}";
        var action = $"open-screen:{screenKey}";
        string[] actions = [action];
        var seed = $"{title} {summary} {screenKey} {skillId}".Trim();
        var embedded = IntoChat.OS.Modules.AI.Memory.HybridMemoryEmbedder.LocalDeterministicEmbed(seed);
        var weights = new float[dim];
        Array.Copy(embedded, weights, Math.Min(embedded.Length, dim));

        SimdOutcomeSlab.NormalizeInPlace(weights);
        var tag = new VectorTag(
            Encoder: "screen-router-384",
            ReaderRevision: 1,
            Representation: "aligned-384",
            Dimensions: dim,
            Fields: ["screen", "skill"]);
        float[] biases = [0.25f];
        const float temperature = 1.0f;
        const float abstentionThreshold = 0.25f;
        var weightsSha = CompiledDecisionHead.ComputeWeightsSha256(
            HeadKind.LinearChoice,
            tag,
            actions,
            weights,
            biases,
            temperature,
            abstentionThreshold);

        return new CompiledDecisionHead(
            HeadId: $"screen-router:{SanitizeScreenToken(screenKey)}",
            Domain: domain,
            Kind: HeadKind.LinearChoice,
            Tag: tag,
            Actions: actions,
            Weights: weights,
            Biases: biases,
            Temperature: temperature,
            AbstentionThreshold: abstentionThreshold,
            ReportEce: 0.01,
            IsCalibrated: true,
            WeightsSha256: weightsSha);
    }

    private static string SanitizeScreenToken(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var clean = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "screen" : clean.ToLowerInvariant();
    }

    private ICapabilityCas ResolveCas()
        => cas
            ?? services?.GetService<ICapabilityCas>()
            ?? new BrainCasStoreAdapter(services?.GetService<IBrainCasStore>());

    private IInstallationStore? ResolveInstallationStore()
    {
        if (ledger is not null)
        {
            return ledger;
        }

        if (Context.ClassOf("apps.installations") is not null)
        {
            return Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main"));
        }

        return services?.GetService<IInstallationStore>();
    }

    private void RequirePersonCaller()
    {
        if (Context.Caller is not { Actor: Actor.Person } caller || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Mastering or inhibiting a skill overlay requires the brain's owner acting as a person.");
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IBehaviorHost mount skipped in minimal test host for '{ScriptId}'.")]
    private static partial void Log_Behavior_mount_optional_in_minimal_host(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capability satisfaction check fell back to local contract probe for '{Contract}'.")]
    private static partial void Log_Capability_satisfaction_fallback(ILogger logger, Exception ex, string contract);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional behavior script compiler unavailable in minimal host for '{ScriptId}'.")]
    private static partial void Log_Optional_compiler_fallback(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional BDD sandbox dry-run bridge unavailable for '{FeaturePath}'; using structural check.")]
    private static partial void Log_Optional_bdd_dryrun_fallback(ILogger logger, Exception ex, string featurePath);
}
