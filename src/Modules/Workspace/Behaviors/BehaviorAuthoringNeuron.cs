using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Behaviors;

[GenerateSerializer, Alias("workspace.behavior-draft")]
internal sealed record ProposedBehaviorDraft(
    [property: Id(0)] string PlanId,
    [property: Id(1)] string ScriptId,
    [property: Id(2)] string Title,
    [property: Id(3)] string WhatItDoes,
    [property: Id(4)] string TriggerSummary,
    [property: Id(5)] string CSharpSource,
    [property: Id(6)] string Sha256,
    [property: Id(7)] string[] SubscribedSignals,
    [property: Id(8)] string[] ScopedContracts);

[GenerateSerializer, Alias("workspace.behavior-authoring-state")]
internal sealed record BehaviorAuthoringState([property: Id(0)] ProposedBehaviorDraft[] PendingPlans)
{
    public BehaviorAuthoringState() : this([]) { }
}

[Neuron("behavior.authoring")]
internal sealed partial class BehaviorAuthoringNeuron(
    ILogger<BehaviorAuthoringNeuron> logger,
    IServiceProvider? services = null,
    IBehaviorScriptCompiler? compiler = null,
    EdgeAuthority? edge = null) : Neuron<BehaviorAuthoringState>, IBehaviorAuthoring
{
    public async Task<BehaviorProposalOutcome> ProposeScript(BehaviorScriptProposal proposal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        if (string.IsNullOrWhiteSpace(proposal.ScriptId) || string.IsNullOrWhiteSpace(proposal.CSharpSource))
        {
            return MissingProposalFields(proposal);
        }
        var scriptCompiler = compiler ?? services?.GetService(typeof(IBehaviorScriptCompiler)) as IBehaviorScriptCompiler
            ?? IBehaviorScriptCompiler.TestDefault ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");
        var scriptId = proposal.ScriptId.Trim();
        var compilation = await scriptCompiler.CompileBehaviorScriptAsync(scriptId, proposal.CSharpSource, ct).ConfigureAwait(true);
        if (!compilation.Succeeded || !compilation.Capabilities.IsValid)
        {
            return FailedCompilation(compilation);
        }
        return await StageDraftAsync(proposal, scriptId, compilation, ct).ConfigureAwait(true);
    }

    public async Task<bool> ApprovePlan(string planId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        if (Context.Caller is { Actor: Actor.Agent })
        {
            throw new UnauthorizedAccessException("Only the owner may approve and mount a proposed behavior script.");
        }
        var trimmedPlanId = planId.Trim();
        var draft = State.PendingPlans.FirstOrDefault(p => string.Equals(p.PlanId, trimmedPlanId, StringComparison.Ordinal));
        if (draft is null) { return false; }
        BehaviorMountResult result;
        using (edge?.Enter(edge.Kernel(Id.Brain)))
        {
            result = await Brain.Get<IBehaviorHost>().Mount(draft.ScriptId, draft.CSharpSource, draft.Sha256, ct: ct).ConfigureAwait(true);
        }
        if (!result.Succeeded) { return false; }
        await Store(State with { PendingPlans = [.. State.PendingPlans.Where(p => !string.Equals(p.PlanId, trimmedPlanId, StringComparison.Ordinal))] }).ConfigureAwait(true);
        return true;
    }

    public async Task<PackagedSkillOutcome> PackageMountedSkill(PackageSkillRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var slug = (request.HandleSlug ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(slug) || request.ScriptIds is null || request.ScriptIds.Length == 0)
        {
            return new PackagedSkillOutcome(false, string.Empty, string.Empty, string.Empty, string.Empty, request.Audience, [], [], "HandleSlug and at least one ScriptId are required.");
        }
        var experienceId = $"{Id.Brain.Value}/{slug}";
        var mounted = await Brain.Get<IBehaviorHost>().ListMounted(ct).ConfigureAwait(true);
        var (matchedCount, sha256, requiredContracts, subscribedSignals) = CollectPackagedMetadata(experienceId, request, mounted);
        if (matchedCount == 0)
        {
            return new PackagedSkillOutcome(false, experienceId, string.Empty, string.Empty, string.Empty, request.Audience, [], [], "None of the requested ScriptIds are mounted or staged in this brain.");
        }
        var audience = string.IsNullOrWhiteSpace(request.Audience) ? "Friends" : request.Audience.Trim();
        var shareUri = $"intochat://a/{experienceId}";
        await TryPostConversationAsync(request.ShareConversationKey,
            $"**Shared Skill: {request.Title}** (`{experienceId}`)\n{request.Summary}\n- Audience: `{audience}`\n- SHA-256: `{sha256[..12]}…`\n- Install: `{shareUri}`", ct).ConfigureAwait(true);
        return new PackagedSkillOutcome(true, experienceId, sha256, shareUri, $"https://intochat.io/a/{experienceId}", audience, requiredContracts, subscribedSignals);
    }

    private async Task<BehaviorProposalOutcome> StageDraftAsync(BehaviorScriptProposal proposal, string scriptId, BehaviorScriptCompilation compilation, CancellationToken ct)
    {
        var capabilities = compilation.Capabilities;
        var planId = $"plan-{capabilities.Sha256[..12]}";
        var draft = new ProposedBehaviorDraft(
            planId, scriptId, string.IsNullOrWhiteSpace(proposal.Title) ? scriptId : proposal.Title.Trim(),
            proposal.WhatItDoes?.Trim() ?? string.Empty, proposal.TriggerSummary?.Trim() ?? string.Empty,
            proposal.CSharpSource, capabilities.Sha256, [.. capabilities.SubscribedSignals], [.. capabilities.ScopedContracts]);
        await Store(State with { PendingPlans = [.. State.PendingPlans.Where(p => !string.Equals(p.PlanId, planId, StringComparison.Ordinal)), draft] }).ConfigureAwait(true);
        await TryPostConversationAsync(proposal.ConversationKey, $"Proposed live behavior `{draft.ScriptId}` ({draft.Title}) — awaiting owner approval (`{planId}`).", ct).ConfigureAwait(true);
        return new BehaviorProposalOutcome(true, capabilities.Sha256, planId, draft.SubscribedSignals, draft.ScopedContracts, []);
    }

    private (int Count, string Sha256, string[] Contracts, string[] Signals) CollectPackagedMetadata(
        string experienceId, PackageSkillRequest request, BehaviorScriptManifest[] mounted)
    {
        var required = new HashSet<string>(StringComparer.Ordinal);
        var signals = new HashSet<string>(StringComparer.Ordinal);
        var hashInput = new System.Text.StringBuilder().Append(experienceId).Append('|').Append(request.Title).Append('|');
        var count = 0;
        foreach (var scriptId in request.ScriptIds!)
        {
            var entry = mounted.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                count++;
                hashInput.Append(entry.ScriptId).Append(':').Append(entry.Sha256).Append(';');
                required.UnionWith(entry.ScopedContracts);
                signals.UnionWith(entry.SubscribedSignals);
            }
            else if (State.PendingPlans.FirstOrDefault(p => string.Equals(p.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase)) is { } draft)
            {
                count++;
                hashInput.Append(draft.ScriptId).Append(':').Append(draft.Sha256).Append(';');
                required.UnionWith(draft.ScopedContracts);
                signals.UnionWith(draft.SubscribedSignals);
            }
        }
        return (count, CanonicalSha256.Hex(hashInput.ToString()), [.. required], [.. signals]);
    }

    private async Task TryPostConversationAsync(string? conversationKey, string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(conversationKey)) { return; }
        try
        {
            var convKey = conversationKey.Contains('/', StringComparison.Ordinal)
                ? conversationKey.Trim()
                : new NeuronId(Id.Brain, "conversation", conversationKey.Trim()).FullKey();
            await Brain.Get<IConversation>(convKey).PostReply("ino", text, cards: null, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCardSkipped(logger, ex);
        }
    }

    private static BehaviorProposalOutcome MissingProposalFields(BehaviorScriptProposal proposal)
    {
        var errs = new List<string>();
        if (string.IsNullOrWhiteSpace(proposal.ScriptId)) { errs.Add("ScriptId is required."); }
        if (string.IsNullOrWhiteSpace(proposal.CSharpSource)) { errs.Add("CSharpSource is required."); }
        return new BehaviorProposalOutcome(false, null, null, [], [], [.. errs]);
    }

    private static BehaviorProposalOutcome FailedCompilation(BehaviorScriptCompilation compilation)
        => new(false, compilation.Capabilities.Sha256, null, [.. compilation.Capabilities.SubscribedSignals],
            [.. compilation.Capabilities.ScopedContracts], [.. compilation.Errors.Concat(compilation.Capabilities.ValidationErrors).Distinct(StringComparer.Ordinal)]);

    [LoggerMessage(Level = LogLevel.Information, Message = "behavior.authoring card skipped.")]
    private static partial void LogCardSkipped(ILogger logger, Exception error);
}
