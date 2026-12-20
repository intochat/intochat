using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class PortableKnowledgeGraphService
{
    public static async Task<PortableKnowledgeGraph> ExportAsync(
        IBrainMindHost mindHost,
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        string packId,
        string? domainPrefix,
        float minQualityScore,
        TimeProvider clock,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        await mindHost.EnsureHydratedAsync(brainId, ct).ConfigureAwait(true);

        var expertise = await ProjectXRayDistillation.ExportSanitizedExpertiseAsync(
            mindHost, brainId, domainPrefix, minQualityScore, clock).ConfigureAwait(true);
        var allSynapses = await mindHost.SnapshotSynapsesAsync(brainId, 1024, ct).ConfigureAwait(true);
        var synapses = FilterSynapses(allSynapses, domainPrefix);
        var scripts = await CollectMountedScriptsAsync(brain, context, domainPrefix, ct).ConfigureAwait(true);
        var decisionHeads = await CollectDecisionHeadsAsync(brain, context, domainPrefix, ct).ConfigureAwait(true);
        var sharedNeurons = DeriveSharedNeuronBindings(scripts);
        var recipes = DeriveRecipes(packId, domainPrefix, scripts, synapses);

        return new PortableKnowledgeGraph(
            PackId: packId.Trim(),
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: packId.Trim(),
            Domain: string.IsNullOrWhiteSpace(domainPrefix) ? "general" : domainPrefix.Trim(),
            ExportedAtUnixMs: clock.GetUtcNow().ToUnixTimeMilliseconds(),
            SharedNeurons: sharedNeurons,
            Zettels: expertise.Zettels,
            Synapses: synapses,
            Recipes: recipes,
            Rules: expertise.Rules,
            Scripts: scripts,
            FeatureSpecs: [],
            DecisionHeads: decisionHeads);
    }

    public static async Task<int> ImportAsync(
        IBrainMindHost mindHost,
        IBrain brain,
        INeuronContext context,
        BrainId brainId,
        PortableKnowledgeGraph graph,
        bool mountScripts,
        EdgeAuthority? edge = null,
        IServiceProvider? services = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(graph);
        await mindHost.EnsureHydratedAsync(brainId, ct).ConfigureAwait(true);

        var imported = await ResonanceQueryService.ImportExperienceExpertiseAsync(
            mindHost,
            brainId,
            new GiExportedExpertisePack(graph.PackId, graph.ExportedAtUnixMs, graph.Zettels ?? [], graph.Rules ?? []),
            $"pack:{graph.PackId}",
            ct).ConfigureAwait(true);

        if ((graph.Synapses?.Length ?? 0) > 0)
        {
            imported += await mindHost.UpsertSynapsesAsync(brainId, graph.Synapses!, ct).ConfigureAwait(true);
        }

        imported += await ImportRecipesAsync(mindHost, brainId, graph, ct).ConfigureAwait(true);
        imported += await ImportDecisionHeadsAsync(brain, context, graph, ct).ConfigureAwait(true);
        if (mountScripts)
        {
            imported += await ImportScriptsAsync(brain, context, brainId, graph, edge, services, ct).ConfigureAwait(true);
        }

        return imported;
    }

    private static async Task<CompiledDecisionHeadDto[]> CollectDecisionHeadsAsync(
        IBrain brain, INeuronContext context, string? domainPrefix, CancellationToken ct)
    {
        if (context.ClassOf("ai.decision-gate") is null) { return []; }
        var heads = await brain.Get<IDecisionGate>().ReadHeadsAsync(ct).ConfigureAwait(true);
        return [.. heads
            .Where(h => !string.IsNullOrWhiteSpace(h.Domain) && (string.IsNullOrWhiteSpace(domainPrefix)
                || h.Domain.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)
                || (h.OwnerSkillId?.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase) ?? false)))
            .GroupBy(static h => h.Domain, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g
                .OrderByDescending(static h => h.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(static h => h.HeadId, StringComparer.Ordinal)
                .First())];
    }

    private static async Task<int> ImportRecipesAsync(
        IBrainMindHost mindHost, BrainId brainId, PortableKnowledgeGraph graph, CancellationToken ct)
    {
        var count = 0;
        foreach (var recipe in graph.Recipes ?? [])
        {
            if (string.IsNullOrWhiteSpace(recipe.RecipeId)) { continue; }
            var ties = (recipe.RequiredContracts ?? []).Select(static c => $"contract:{c}")
                .Concat((recipe.OrderedSteps ?? []).Select(static s => $"step:{s}")).ToArray();
            _ = await mindHost.ObserveKnotAsync(
                brainId,
                new KnotObservation($"recipe:{recipe.RecipeId}", KnotModality.StablePattern, null, $"pack:{graph.PackId}", ties,
                    OutcomeScore: Math.Clamp(recipe.Confidence, 0.5f, 1.3f),
                    Summary: $"Recipe '{recipe.RecipeId}' when [{recipe.TriggerContext}]: {string.Join(" -> ", recipe.OrderedSteps ?? [])}"),
                ct).ConfigureAwait(true);
            count++;
        }
        return count;
    }

    private static async Task<int> ImportDecisionHeadsAsync(
        IBrain brain, INeuronContext context, PortableKnowledgeGraph graph, CancellationToken ct)
    {
        if ((graph.DecisionHeads?.Length ?? 0) == 0 || context.ClassOf("ai.decision-gate") is null) { return 0; }
        var gate = brain.Get<IDecisionGate>();
        var count = 0;
        foreach (var h in graph.DecisionHeads!)
        {
            var ownerSkillId = string.IsNullOrWhiteSpace(h.OwnerSkillId) ? $"pack:{graph.PackId}" : h.OwnerSkillId;
            await gate.MountSkillHeadAsync(ownerSkillId, h, ct: ct).ConfigureAwait(true);
            count++;
        }
        return count;
    }

    private static async Task<int> ImportScriptsAsync(
        IBrain brain, INeuronContext context, BrainId brainId, PortableKnowledgeGraph graph, EdgeAuthority? edge, IServiceProvider? services, CancellationToken ct)
    {
        if ((graph.Scripts?.Length ?? 0) == 0 || context.ClassOf("behavior.host") is null) { return 0; }
        var incomingCaller = context.Caller;
        var canReenterCaller = incomingCaller is not null && (incomingCaller.Actor is Actor.Kernel || incomingCaller.IsOwnerPresent);
        var outerProxies = incomingCaller?.Actor is Actor.Person or Actor.Kernel ? services?.GetService<INeuronProxies>() : null;
        var host = outerProxies is not null
            ? outerProxies.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey))
            : brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
        using var scope = outerProxies is not null && edge is not null && canReenterCaller
            ? edge.Enter(incomingCaller!)
            : edge?.EnterKernel(brainId);
        var count = 0;
        foreach (var s in graph.Scripts!)
        {
            if (string.IsNullOrWhiteSpace(s.ScriptId) || string.IsNullOrWhiteSpace(s.CSharpSource)) { continue; }
            var sha = string.IsNullOrWhiteSpace(s.Sha256) ? ComputeSha256(s.CSharpSource) : s.Sha256;
            var res = await host.Mount(s.ScriptId, s.CSharpSource, sha, $"pack:{graph.PackId}", ct).ConfigureAwait(true);
            if (res.Succeeded) { count++; }
        }
        return count;
    }

    private static WeightedKnowledgeSynapse[] FilterSynapses(WeightedKnowledgeSynapse[] all, string? domainPrefix)
        => [.. all
            .Where(static e => !e.FromKnotId.StartsWith("ctx:", StringComparison.Ordinal) || e.Weight < 0f)
            .Where(e => string.IsNullOrWhiteSpace(domainPrefix)
                || e.FromKnotId.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)
                || e.ToKnotId.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase))];

    private static async Task<PortableKnowledgeScript[]> CollectMountedScriptsAsync(
        IBrain brain, INeuronContext context, string? domainPrefix, CancellationToken ct)
    {
        if (context.ClassOf("behavior.host") is null) { return []; }
        var mounted = await brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey).ListMounted(ct).ConfigureAwait(true);
        return [.. mounted
            .Where(m => !string.IsNullOrWhiteSpace(m.CSharpSource))
            .Where(m => string.IsNullOrWhiteSpace(domainPrefix)
                || m.ScriptId.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase)
                || (m.ExperienceId?.Contains(domainPrefix, StringComparison.OrdinalIgnoreCase) ?? false))
            .Select(static m => new PortableKnowledgeScript(
                m.ScriptId,
                m.CSharpSource!,
                m.Sha256,
                m.SubscribedSignals ?? [],
                m.ScopedContracts ?? []))];
    }

    private static SharedNeuronBinding[] DeriveSharedNeuronBindings(PortableKnowledgeScript[] scripts)
        => [.. scripts
            .SelectMany(static s => s.ScopedContracts)
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static c => c, StringComparer.Ordinal)
            .Select(static c => new SharedNeuronBinding(c, c, "main", ["*"]))];

    private static CombinatorialRecipe[] DeriveRecipes(
        string packId, string? domainPrefix, PortableKnowledgeScript[] scripts, WeightedKnowledgeSynapse[] synapses)
    {
        if (scripts.Length == 0) { return []; }
        var positiveBoost = synapses.Count(static s => s.Weight > 0.5f) > 0 ? 0.96f : 0.90f;
        return [.. scripts.Select(s => new CombinatorialRecipe(
            RecipeId: $"{packId}:{s.ScriptId}",
            TriggerContext: s.SubscribedSignals.Length > 0 ? string.Join("|", s.SubscribedSignals) : (domainPrefix ?? "general"),
            RequiredContracts: s.ScopedContracts,
            OrderedSteps: [.. s.SubscribedSignals.Select(static sig => $"on:{sig}"), .. s.ScopedContracts.Select(static c => $"call:{c}")],
            Confidence: positiveBoost,
            ScriptId: s.ScriptId))];
    }

    private static string ComputeSha256(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
}
