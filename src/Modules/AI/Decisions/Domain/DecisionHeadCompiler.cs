using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Perception;

namespace IntoChat.OS.Modules.AI.Decisions;

internal sealed record CompiledSkillOverlay(
    string SkillId,
    CompiledDecisionHead Head,
    SimdOutcomeSlab? CentroidSlab,
    float OodFloor);

internal static class DecisionHeadCompiler
{
    public static (CompiledDecisionHeadDto Dto, DecisionOutcomeRecord[] PrunedIgnored) BuildCompiledDto(
        string normalizedDomain,
        int compileVersion,
        string? matchingSkillId,
        DecisionOutcomeRecord[] domainOutcomes,
        SkillMountedHead[] matchingSkills)
    {
        var (refRep, refDim) = ResolveRefSignature(domainOutcomes, matchingSkills);
        var encoder = string.Equals(refRep, DecisionGateScorer.DefaultRepresentation, StringComparison.Ordinal) ? DecisionGateScorer.DefaultEncoder : refRep;
        var tag = new VectorTag(Encoder: encoder, ReaderRevision: 1, Representation: refRep, Dimensions: refDim, Fields: ["context"]);
        var compatible = domainOutcomes.Where(o => o.Vector.Length == refDim && string.Equals(o.Representation, refRep, StringComparison.Ordinal)).ToArray();
        var negatives = compatible.Where(static o => o.OutcomeScore < 0.0).ToArray();
        var positiveCases = CollectActivePositives(compatible, tag);
        AppendSkillCases(matchingSkills, refRep, refDim, tag, negatives, positiveCases);
        var caseList = BuildTrainingCases(compatible, positiveCases, tag);
        if (caseList.Count == 0)
        {
            throw new InvalidOperationException($"No compatible training cases exist for domain '{normalizedDomain}' ({refRep}, dim={refDim}).");
        }

        var distinctActions = caseList.Select(static c => c.Action).Distinct(StringComparer.Ordinal).Count();
        var kind = caseList.Count >= 16 && distinctActions >= 2 ? HeadKind.Rank16BilinearAwr : HeadKind.CosineAbstention;
        var abstention = kind == HeadKind.CosineAbstention ? (refDim <= 64 ? 0.50f : 0.25f) : 0.55f;
        if (matchingSkills.Length > 0 && kind == HeadKind.CosineAbstention && positiveCases.Count > 0 && caseList.Count < 24)
        {
            var copy = caseList.ToArray();
            caseList.AddRange(copy);
            caseList.AddRange(copy);
        }

        var compiled = VennHeadCompiler.Compile($"{normalizedDomain}:compiled:v{compileVersion}", normalizedDomain, kind, tag, caseList, abstention);
        return (ToDto(compiled) with { OwnerSkillId = matchingSkillId }, []);
    }

    public static (SimdOutcomeSlab? CentroidSlab, float OodFloor) BuildSkillPrototypeOverlay(
        CompiledDecisionHead head,
        float[] prototypeVectors,
        string[] prototypeActions)
    {
        var d = head.Tag.Dimensions;
        var defaultFloor = d <= 64 ? 0.50f : 0.16f;
        if (d <= 0 || prototypeActions.Length == 0 || prototypeVectors.Length != prototypeActions.Length * d)
        {
            return (null, defaultFloor);
        }

        var grouped = GroupPrototypeIndices(prototypeActions);
        if (grouped.Count == 0)
        {
            return (null, defaultFloor);
        }

        var centroidSlab = BuildCentroidSlabFromGroups(head.Tag, prototypeVectors, d, grouped);
        var baseFloor = d <= 64 ? 0.45f : 0.14f;
        if (prototypeActions.Length <= grouped.Count)
        {
            return (centroidSlab, baseFloor);
        }

        var minProtoSim = ComputeMinIntraClusterSim(centroidSlab, prototypeVectors, d, grouped);
        var oodFloor = minProtoSim < float.MaxValue ? Math.Clamp(MathF.Max(baseFloor, minProtoSim * 0.55f), 0.12f, 0.72f) : baseFloor;
        return (centroidSlab, oodFloor);
    }

    public static CompiledDecisionHeadDto ToDto(CompiledDecisionHead head) => new(
        HeadId: head.HeadId,
        Domain: head.Domain,
        HeadKind: head.Kind.ToString(),
        VectorTagProfile: head.Tag.Encoder,
        ReaderRevision: head.Tag.ReaderRevision,
        Representation: head.Tag.Representation,
        Dimensions: head.Tag.Dimensions,
        Actions: head.Actions,
        Weights: head.Weights,
        Biases: head.Biases,
        Temperature: head.Temperature,
        AbstentionThreshold: head.AbstentionThreshold,
        ReportEce: head.ReportEce,
        IsCalibrated: head.IsCalibrated,
        WeightsSha256: head.WeightsSha256);

    public static CompiledDecisionHead FromDto(CompiledDecisionHeadDto dto)
    {
        var kind = Enum.TryParse<HeadKind>(dto.HeadKind, ignoreCase: true, out var parsed) ? parsed : HeadKind.CosineAbstention;
        var tag = new VectorTag(Encoder: dto.VectorTagProfile, ReaderRevision: Math.Max(1, dto.ReaderRevision), Representation: dto.Representation, Dimensions: Math.Max(1, dto.Dimensions), Fields: ["context"]);
        return new CompiledDecisionHead(dto.HeadId, dto.Domain, kind, tag, dto.Actions ?? [], dto.Weights ?? [], dto.Biases ?? [], dto.Temperature, dto.AbstentionThreshold, dto.ReportEce, dto.IsCalibrated, dto.WeightsSha256);
    }

    private static (string Rep, int Dim) ResolveRefSignature(DecisionOutcomeRecord[] outcomes, SkillMountedHead[] skills)
    {
        if (outcomes.Length > 0)
        {
            var latest = outcomes[^1];
            return (latest.Representation, latest.Vector.Length);
        }

        var first = skills[0].Head;
        return (first.Representation, first.Dimensions);
    }

    private static List<DecisionTrainingCase> CollectActivePositives(DecisionOutcomeRecord[] compatible, VectorTag tag)
    {
        var positives = new List<DecisionTrainingCase>();
        for (var idx = 0; idx < compatible.Length; idx++)
        {
            var o = compatible[idx];
            if (o.OutcomeScore <= 0.0) { continue; }
            var overridden = false;
            for (var j = idx + 1; j < compatible.Length; j++)
            {
                var later = compatible[j];
                if (later.OutcomeScore < 0.0 && string.Equals(later.Action, o.Action, StringComparison.OrdinalIgnoreCase) && SimdOutcomeSlab.Dot(o.Vector, later.Vector) > 0.65f) { overridden = true; break; }
            }
            if (!overridden) { positives.Add(new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag)); }
        }
        return positives;
    }
    private static void AppendSkillCases(
        SkillMountedHead[] skills,
        string refRep,
        int refDim,
        VectorTag tag,
        DecisionOutcomeRecord[] negatives,
        List<DecisionTrainingCase> cases)
    {
        foreach (var skill in skills)
        {
            if (skill.Head.Dimensions != refDim || !string.Equals(skill.Head.Representation, refRep, StringComparison.Ordinal)
                || skill.PrototypeActions.Length == 0 || skill.PrototypeVectors.Length != skill.PrototypeActions.Length * refDim)
            {
                continue;
            }

            AddUnSuppressedPrototypes(skill, refDim, tag, negatives, cases);
        }
    }

    private static void AddUnSuppressedPrototypes(
        SkillMountedHead skill,
        int refDim,
        VectorTag tag,
        DecisionOutcomeRecord[] negatives,
        List<DecisionTrainingCase> cases)
    {
        var skillHead = FromDto(skill.Head);
        for (var i = 0; i < skill.PrototypeActions.Length; i++)
        {
            var action = skill.PrototypeActions[i];
            if (string.IsNullOrWhiteSpace(action)) { continue; }
            var vec = skill.PrototypeVectors.AsSpan(i * refDim, refDim).ToArray();
            EntityPerceptionService.NormalizeUnitL2(vec);
            var suppressed = negatives.Any(n => string.Equals(n.Action, action, StringComparison.OrdinalIgnoreCase) && (SimdOutcomeSlab.Dot(vec, n.Vector) > 0.65f || (n.Vector.Length == skillHead.Tag.Dimensions && string.Equals(skillHead.Evaluate(n.Vector).ChosenAction, action, StringComparison.OrdinalIgnoreCase))));
            if (!suppressed)
            {
                cases.Add(new DecisionTrainingCase(action, vec, 1.0, tag));
            }
        }
    }

    private static List<DecisionTrainingCase> BuildTrainingCases(
        DecisionOutcomeRecord[] compatible,
        List<DecisionTrainingCase> positiveSkillCases,
        VectorTag tag)
    {
        if (positiveSkillCases.Count > 0)
        {
            return positiveSkillCases;
        }

        return [.. compatible.Select(o => new DecisionTrainingCase(o.Action, o.Vector, o.OutcomeScore, tag))];
    }

    private static Dictionary<string, List<int>> GroupPrototypeIndices(string[] actions)
    {
        var grouped = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            if (string.IsNullOrWhiteSpace(action)) { continue; }
            if (!grouped.TryGetValue(action, out var list)) { list = []; grouped[action] = list; }
            list.Add(i);
        }

        return grouped;
    }

    private static SimdOutcomeSlab BuildCentroidSlabFromGroups(VectorTag tag, float[] vectors, int dim, Dictionary<string, List<int>> grouped)
    {
        var slab = new SimdOutcomeSlab(tag, Math.Max(4, grouped.Count));
        foreach (var (action, indices) in grouped)
        {
            var centroid = new float[dim];
            foreach (var rowIdx in indices)
            {
                var row = vectors.AsSpan(rowIdx * dim, dim);
                for (var j = 0; j < dim; j++) { centroid[j] += row[j]; }
            }

            EntityPerceptionService.NormalizeUnitL2(centroid);
            slab.Add(centroid, action, 1.0, tag);
        }

        return slab;
    }

    private static float ComputeMinIntraClusterSim(SimdOutcomeSlab centroidSlab, float[] vectors, int dim, Dictionary<string, List<int>> grouped)
    {
        var minSim = float.MaxValue;
        foreach (var (_, indices) in grouped)
        {
            if (indices.Count <= 1) { continue; }
            foreach (var i in indices)
            {
                var hits = centroidSlab.ScoreTopK(vectors.AsSpan(i * dim, dim), topK: 1);
                if (hits.Length > 0 && hits[0].Similarity < minSim) { minSim = hits[0].Similarity; }
            }
        }

        return minSim;
    }
}
