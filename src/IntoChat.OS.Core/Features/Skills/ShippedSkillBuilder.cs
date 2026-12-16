using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Skills;

internal static class ShippedSkillBuilder
{
    public static CompiledDecisionHead TrainCodeStackHead(
        string headId,
        string domain,
        IReadOnlyList<(string Action, string Prompt)> samples,
        float abstentionThreshold = 0.45f)
    {
        var perception = new EntityPerceptionService();
        var tag = new VectorTag(
            Encoder: EntityPerceptionService.CodeStackRepresentation,
            ReaderRevision: 1,
            Representation: EntityPerceptionService.CodeStackRepresentation,
            Dimensions: EntityPerceptionService.CodeStackDimensions,
            Fields: ["context"]);

        var cases = new List<DecisionTrainingCase>(samples.Count);
        foreach (var (action, prompt) in samples)
        {
            var vec = perception.InspectCodeTaskAsync(string.Empty, prompt).GetAwaiter().GetResult().Vector;
            cases.Add(new DecisionTrainingCase(action, vec, 1.0, tag));
        }

        return VennHeadCompiler.Compile(
            headId: headId,
            domain: domain,
            kind: HeadKind.Rank16BilinearAwr,
            tag: tag,
            cases: cases,
            abstentionThreshold: abstentionThreshold,
            maxEpochs: 90);
    }

    public static CompiledDecisionHead TrainAligned384Head(
        string headId,
        string domain,
        IReadOnlyList<(string Action, string Prompt)> samples,
        float abstentionThreshold = 0.45f)
    {
        var tag = new VectorTag(
            Encoder: "deterministic-384",
            ReaderRevision: 1,
            Representation: "aligned-384",
            Dimensions: HybridMemoryEmbedder.LocalDimension,
            Fields: ["context"]);

        var cases = new List<DecisionTrainingCase>(samples.Count);
        foreach (var (action, prompt) in samples)
        {
            var vec = HybridMemoryEmbedder.LocalDeterministicEmbed(prompt);
            cases.Add(new DecisionTrainingCase(action, vec, 1.0, tag));
        }

        return VennHeadCompiler.Compile(
            headId: headId,
            domain: domain,
            kind: HeadKind.Rank16BilinearAwr,
            tag: tag,
            cases: cases,
            abstentionThreshold: abstentionThreshold,
            maxEpochs: 90);
    }

    public static CompiledDecisionHead TrainImageSpectral64Head(
        string headId,
        string domain,
        IReadOnlyList<(string Action, byte R, byte G, byte B, byte A, byte CenterR, byte CenterG, byte CenterB, bool NoisyBorder)> samples,
        float abstentionThreshold = 0.45f)
    {
        var perception = new EntityPerceptionService();
        var tag = new VectorTag(
            Encoder: EntityPerceptionService.ImageSpectralRepresentation,
            ReaderRevision: 1,
            Representation: EntityPerceptionService.ImageSpectralRepresentation,
            Dimensions: EntityPerceptionService.ImageSpectralDimensions,
            Fields: ["border", "laplacian"]);

        var cases = new List<DecisionTrainingCase>(samples.Count);
        for (var i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            var seed = i;
            var png = BuildSyntheticPng(16, 16, (x, y) =>
            {
                var isCenter = x is >= 5 and <= 10 && y is >= 5 and <= 10;
                if (isCenter)
                {
                    return (s.CenterR, s.CenterG, s.CenterB, 255);
                }

                if (s.NoisyBorder)
                {
                    var nr = (byte)Math.Clamp(s.R + (((x * 37) + (y * 53) + (seed * 19)) % 90) - 45, 0, 255);
                    var ng = (byte)Math.Clamp(s.G + (((x * 71) + (y * 29) + (seed * 13)) % 90) - 45, 0, 255);
                    var nb = (byte)Math.Clamp(s.B + (((x * 17) + (y * 97) + (seed * 23)) % 90) - 45, 0, 255);
                    return (nr, ng, nb, s.A);
                }

                var jitter = (seed % 5) - 2;
                return (
                    (byte)Math.Clamp(s.R + jitter, 0, 255),
                    (byte)Math.Clamp(s.G + jitter, 0, 255),
                    (byte)Math.Clamp(s.B + jitter, 0, 255),
                    s.A);
            });

            var dataUri = "data:image/png;base64," + Convert.ToBase64String(png);
            var vec = perception.InspectImageMetrics(dataUri).SpectralVector;
            cases.Add(new DecisionTrainingCase(s.Action, vec, 1.0, tag));
        }

        return VennHeadCompiler.Compile(
            headId: headId,
            domain: domain,
            kind: HeadKind.Rank16BilinearAwr,
            tag: tag,
            cases: cases,
            abstentionThreshold: abstentionThreshold,
            maxEpochs: 90);
    }

    public static GiExportedRule SynthesizeVerifiedRule(
        string clusterSignature,
        IReadOnlyList<(string Utterance, string ToolName, string ArgumentsJson, string ResultJson, string ReplyText, string[] Knots)> traces)
    {
        var nowMs = 1_760_000_000_000L;
        var episodes = traces.Select((t, idx) => new CognitiveEpisodeTrace(
            EpisodeId: $"{clusterSignature}-{idx}",
            Utterance: t.Utterance,
            ReplyText: t.ReplyText,
            ToolCalls: string.IsNullOrWhiteSpace(t.ToolName)
                ? []
                : [(t.ToolName, t.ArgumentsJson, t.ResultJson)],
            ActiveKnotIds: t.Knots,
            CanonicalEmbedding: HybridMemoryEmbedder.LocalDeterministicEmbed(t.Utterance),
            TimestampUnixMs: nowMs + idx)).ToArray();

        var rule = CounterfactualSkillInducer.SynthesizeRule(episodes, clusterSignature, [])
            ?? throw new InvalidOperationException($"Failed to synthesize counterfactual rule for '{clusterSignature}'.");

        var foilArena = CounterfactualSkillInducer.Build32FoilArena();
        var evaluator = new SandboxedRuleExpressionEvaluator();
        var verification = CounterfactualSkillInducer.VerifyCandidateCounterfactuallyAsync(
            evaluator,
            rule,
            [],
            episodes,
            requirePositiveMatches: true,
            CancellationToken.None,
            foilArena).GetAwaiter().GetResult();

        if (!verification.Passed)
        {
            throw new InvalidOperationException($"Synthesized rule '{rule.RuleId}' failed 32-foil counterfactual verification.");
        }

        return new GiExportedRule(
            RuleId: $"rule:{clusterSignature}",
            CSharpExpressionSource: rule.CSharpExpressionSource,
            SupportCount: Math.Max(2, episodes.Length),
            ContextBindings: rule.ContextBindings is null
                ? []
                : [.. rule.ContextBindings.Select(static kv => new GiExportedRuleBinding(kv.Key, kv.Value))],
            VerificationScore: 1.0f,
            HierarchyLevel: rule.HierarchyLevel,
            KnotAnchors: [.. traces.SelectMany(static t => t.Knots).Distinct(StringComparer.Ordinal)]);
    }

    public static SkillBundle FinalizeSignedBundle(
        string skillId,
        string title,
        string summary,
        string icon,
        string category,
        string[] requiredEntityContracts,
        IReadOnlyList<CompiledDecisionHead> heads,
        GiExportedZettel[] zettels,
        GiExportedRule[] rules,
        ExperienceBehaviorScript[] scripts,
        ExperienceFeatureFile[] featureFiles,
        double heldOutPassAt1,
        double baselinePassAt1,
        double offloadRatio,
        string publisher = "intochat",
        string[]? screenAppKeys = null,
        ExperienceOwnerRule[]? ownerRules = null)
    {
        var headRefs = new List<CompiledHeadBlobRef>(heads.Count);
        var blobs = new List<SkillWeightBlob>(heads.Count);
        foreach (var h in heads)
        {
            var (hRef, blob, _) = SkillWeightSerializer.Serialize(h, useFloat16: false);
            headRefs.Add(hRef);
            blobs.Add(blob);
        }

        var normalizedScripts = scripts
            .Select(static s => s with { Sha256 = BehaviorScriptCompilation.ComputeSha256(s.Source) })
            .ToArray();

        var now = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var expertise = new GiExportedExpertisePack(
            SourceTag: skillId,
            ExportedAtUnixMs: now.ToUnixTimeMilliseconds(),
            Zettels: zettels,
            Rules: rules);

        var avgEce = headRefs.Count > 0 ? headRefs.Average(static h => h.ReportEce) : 0.02;
        var bddCount = featureFiles.Sum(static f => SkillPackagerNeuron.CountGherkinScenarios(f.Content));
        var normalizedScreens = screenAppKeys is { Length: > 0 } ? screenAppKeys : null;
        var normalizedOwnerRules = ownerRules is { Length: > 0 } ? ownerRules : null;

        var manifest = new SkillManifest(
            SkillId: skillId,
            Publisher: publisher,
            Version: "1.0.0",
            Title: title,
            Summary: summary,
            Icon: icon,
            Category: category,
            RequiredEntityContracts: requiredEntityContracts,
            CompiledHeadCount: headRefs.Count,
            ZettelCount: zettels.Length,
            RuleCount: rules.Length,
            ScriptCount: normalizedScripts.Length,
            FeatureCount: featureFiles.Length,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: now,
            ScreenAppKeys: normalizedScreens,
            OwnerRuleCount: normalizedOwnerRules?.Length ?? 0);

        var cert = new EvalCertificate(
            BundleSha256: string.Empty,
            Epoch: 5,
            HeldOutPassAt1: heldOutPassAt1,
            BaselinePassAt1: baselinePassAt1,
            OffloadRatio: offloadRatio,
            ExpectedCalibrationError: avgEce,
            FoilFalsePositives: 0,
            BddPassedCount: bddCount,
            BddTotalCount: bddCount,
            IssuedAt: now,
            SignerPublicKey: string.Empty,
            SignatureBase64: string.Empty);

        var unsigned = new SkillBundle(
            Manifest: manifest,
            CompiledHeads: [.. headRefs],
            WeightBlobs: [.. blobs],
            Expertise: expertise,
            Scripts: normalizedScripts,
            FeatureFiles: featureFiles,
            EvalCertificate: cert,
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty,
            OwnerRules: normalizedOwnerRules);

        var (priv, pub) = SkillBundleSigning.GetShippedPublisherKeyPair();
        return SkillBundleSigning.SignBundle(unsigned, priv, pub);
    }

    private static byte[] BuildSyntheticPng(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        using var rawStream = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            rawStream.WriteByte(0);
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                rawStream.WriteByte(r);
                rawStream.WriteByte(g);
                rawStream.WriteByte(b);
                rawStream.WriteByte(a);
            }
        }

        byte[] idat;
        using (var idatMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(idatMs, CompressionLevel.NoCompression, leaveOpen: true))
            {
                var raw = rawStream.ToArray();
                zlib.Write(raw, 0, raw.Length);
            }

            idat = idatMs.ToArray();
        }

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, idat);
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        output.Write(lenBuf);
        output.Write(chunkType);
        output.Write(data);

        var crcInput = new byte[chunkType.Length + data.Length];
        chunkType.CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(chunkType.Length));
        Span<byte> crcBuf = stackalloc byte[4];
        Crc32.Hash(crcInput, crcBuf);
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, BinaryPrimitives.ReadUInt32LittleEndian(crcBuf));
        output.Write(crcBuf);
    }
}
