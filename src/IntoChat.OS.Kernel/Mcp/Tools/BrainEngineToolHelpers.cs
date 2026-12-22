using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Engine;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal static class BrainEngineToolHelpers
{
    public static BrainId ParseBrainId(string brainId)
        => brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId);

    public static NeuronTarget BuildTarget(BrainId brain, string type, string? key)
        => string.IsNullOrWhiteSpace(type) || type == "*"
            ? NeuronTarget.All
            : string.IsNullOrWhiteSpace(key)
                ? NeuronTarget.OfType(type)
                : new NeuronId(brain, type, key);

    public static string? ResolveSignalType(string? signalType)
        => signalType?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "entry" => SignalName.Of<BrainEntrySignal>(),
            "training" => SignalName.Of<BrainTrainingSignal>(),
            "transformed" => SignalName.Of<BrainTransformedSignal>(),
            "reply" => SignalName.Of<BrainReplySignal>(),
            _ => signalType.Trim(),
        };

    public static WeightedSynapse BuildSynapse(
        string id, NeuronTarget source, NeuronTarget target, string mode,
        float baseWeight, float personalDelta, bool isPlastic, string? signalType, string? knowledgeId)
    {
        var sid = new SynapseId(id);
        var kid = string.IsNullOrWhiteSpace(knowledgeId) ? (KnowledgeId?)null : new KnowledgeId(knowledgeId);
        var resolvedSignal = ResolveSignalType(signalType);
        return mode.Trim().ToLowerInvariant() switch
        {
            "pin" => new WeightedSynapse(sid, source, target, 1f, 0f, false, resolvedSignal, kid),
            "plastic" => new WeightedSynapse(sid, source, target, baseWeight, personalDelta, true, resolvedSignal, kid),
            "inhibit" => new WeightedSynapse(sid, source, target, -MathF.Abs(baseWeight == 0f ? 0.9f : baseWeight), 0f, isPlastic, resolvedSignal, kid),
            _ => new WeightedSynapse(sid, source, target, baseWeight, personalDelta, isPlastic, resolvedSignal, kid),
        };
    }

    public static Signal BuildSignal(string signalKind, string channel, string payload, string? tag)
        => string.Equals(signalKind, "transformed", StringComparison.OrdinalIgnoreCase)
            ? new BrainTransformedSignal(channel, payload, tag ?? "mcp")
            : string.Equals(signalKind, "entry", StringComparison.OrdinalIgnoreCase)
                ? new BrainEntrySignal(channel, payload)
                : new BrainTrainingSignal(channel, payload);

    public static BrainImpulseDto ToImpulseDto(Impulse<Signal> impulse)
    {
        string? ch = null;
        string? pl;
        string? tg = null;
        switch (impulse.Signal)
        {
            case BrainEntrySignal e:
                ch = e.Channel;
                pl = e.Payload;
                tg = "entry";
                break;
            case BrainTrainingSignal t:
                ch = t.Channel;
                pl = t.Payload;
                tg = $"step-{t.Step}";
                break;
            case BrainTransformedSignal tr:
                ch = tr.Channel;
                pl = tr.Payload;
                tg = tr.Tag;
                break;
            case BrainReplySignal r:
                ch = r.Channel;
                pl = r.Result;
                tg = "reply";
                break;
            default:
                pl = impulse.Signal.ToString();
                break;
        }

        return new(impulse.Cause.ToString(), impulse.Source?.ToString() ?? string.Empty, impulse.Signal.GetType().Name, ch, pl, tg);
    }

    public static BrainSynapseDto ToDto(WeightedSynapse w)
        => new(w.Id.Value, w.Source.ToString(), w.Target.ToString(), w.BaseWeight, w.PersonalDelta, w.EffectiveWeight, w.IsPlastic, w.SignalType, w.Knowledge?.Value);

    public static BrainSynapseDto[] ToDtos(IReadOnlyList<ISynapse> synapses, string? knowledgeId = null)
        => [.. synapses.OfType<WeightedSynapse>()
            .Where(w => string.IsNullOrWhiteSpace(knowledgeId) || string.Equals(w.Knowledge?.Value, knowledgeId, StringComparison.Ordinal))
            .Select(ToDto)];

    public static async Task<BrainMergeResult> ExecuteMergeOperationAsync(
        IBrain brain, BrainId bid, string knowledgeId, IReadOnlyList<ISynapse> current,
        string? synapsesJson, string policy, string operation, CancellationToken ct)
    {
        var kid = new KnowledgeId(knowledgeId);
        if (string.Equals(operation, "extract_diff", StringComparison.OrdinalIgnoreCase))
        {
            var diff = KnowledgeMerger.ExtractDiff(current, kid);
            return new(bid.Value, "extract_diff", 0, 0, 0, 0, 0, [.. diff.Select(ToDto)]);
        }

        if (string.Equals(operation, "uninstall", StringComparison.OrdinalIgnoreCase))
        {
            var toRemove = KnowledgeMerger.SelectForRemoval(current, kid);
            foreach (var id in toRemove) { await brain.DisconnectAsync(id, ct); }
            return new(bid.Value, "uninstall", 0, 0, 0, 0, toRemove.Count, ToDtos(await brain.GetSynapsesAsync(ct)));
        }

        var inputs = string.IsNullOrWhiteSpace(synapsesJson)
            ? []
            : JsonSerializer.Deserialize(synapsesJson, KernelMcpJsonContext.Default.BrainSynapseInputDtoArray) ?? [];
        var incoming = inputs.Select(i => new WeightedSynapse(
            new SynapseId(i.Id), BuildTarget(bid, i.SourceType, i.SourceKey), BuildTarget(bid, i.TargetType, i.TargetKey),
            i.BaseWeight, i.PersonalDelta, i.IsPlastic, ResolveSignalType(i.SignalType),
            string.IsNullOrWhiteSpace(i.KnowledgeId) ? kid : new KnowledgeId(i.KnowledgeId))).ToArray();
        var parsedPolicy = Enum.TryParse<MergeResolutionPolicy>(policy, ignoreCase: true, out var p) ? p : MergeResolutionPolicy.PreferPersonalDelta;
        var report = KnowledgeMerger.Merge(current, incoming, policy: parsedPolicy);
        foreach (var s in report.MergedSynapses) { await brain.ConnectAsync(s, ct); }
        return new(bid.Value, "merge", report.Added.Count, report.Rebased.Count, report.Conflicts.Count, report.UnsatisfiedTargets.Count, 0, ToDtos(await brain.GetSynapsesAsync(ct)));
    }
}
