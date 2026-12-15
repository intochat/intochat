using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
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
internal sealed record BehaviorAuthoringState(
    [property: Id(0)] ProposedBehaviorDraft[] PendingPlans)
{
    public BehaviorAuthoringState() : this([]) { }
}

/// <summary>
/// Agent-safe C# self-programming proposal neuron (<c>behavior.authoring</c>).
/// Compiles proposed C# source out-of-process via <see cref="IBehaviorScriptCompiler"/> and <see cref="PeMetadataSafetyVerifier"/>,
/// persists pending approval plans in durable neuron state, emits a consent card to
/// <see cref="IConversation"/> when a conversation key is supplied, and mounts into
/// <see cref="IBehaviorHost"/> only upon owner confirmation.
/// </summary>
[Neuron("behavior.authoring")]
internal sealed class BehaviorAuthoringNeuron(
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
            var errs = new List<string>();
            if (string.IsNullOrWhiteSpace(proposal.ScriptId)) { errs.Add("ScriptId is required."); }
            if (string.IsNullOrWhiteSpace(proposal.CSharpSource)) { errs.Add("CSharpSource is required."); }
            return new BehaviorProposalOutcome(false, null, null, [], [], [.. errs]);
        }

        var scriptCompiler = compiler
            ?? services?.GetService(typeof(IBehaviorScriptCompiler)) as IBehaviorScriptCompiler
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");
        var scriptId = proposal.ScriptId.Trim();
        var compilation = await scriptCompiler.CompileBehaviorScriptAsync(scriptId, proposal.CSharpSource, ct).ConfigureAwait(true);
        var capabilities = compilation.Capabilities;
        if (!compilation.Succeeded || !capabilities.IsValid)
        {
            return new BehaviorProposalOutcome(
                Compiled: false,
                Sha256: capabilities.Sha256,
                PendingPlanId: null,
                SubscribedSignals: [.. capabilities.SubscribedSignals],
                ScopedContracts: [.. capabilities.ScopedContracts],
                Diagnostics: [.. compilation.Errors.Concat(capabilities.ValidationErrors).Distinct(StringComparer.Ordinal)]);
        }

        var planId = $"plan-{capabilities.Sha256[..12]}";
        var draft = new ProposedBehaviorDraft(
            PlanId: planId,
            ScriptId: scriptId,
            Title: string.IsNullOrWhiteSpace(proposal.Title) ? scriptId : proposal.Title.Trim(),
            WhatItDoes: proposal.WhatItDoes?.Trim() ?? string.Empty,
            TriggerSummary: proposal.TriggerSummary?.Trim() ?? string.Empty,
            CSharpSource: proposal.CSharpSource,
            Sha256: capabilities.Sha256,
            SubscribedSignals: [.. capabilities.SubscribedSignals],
            ScopedContracts: [.. capabilities.ScopedContracts]);

        var nextPlans = State.PendingPlans
            .Where(p => !string.Equals(p.PlanId, planId, StringComparison.Ordinal))
            .Append(draft)
            .ToArray();
        await Store(State with { PendingPlans = nextPlans });

        if (!string.IsNullOrWhiteSpace(proposal.ConversationKey))
        {
            try
            {
                var convKey = proposal.ConversationKey.Contains('/', StringComparison.Ordinal)
                    ? proposal.ConversationKey.Trim()
                    : new NeuronId(Id.Brain, "conversation", proposal.ConversationKey.Trim()).FullKey();
                await Brain.Get<IConversation>(convKey).PostReply(
                    "ino",
                    $"Proposed live behavior `{draft.ScriptId}` ({draft.Title}) — awaiting owner approval (`{planId}`).",
                    cards: null,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogInformation(ex, "behavior.authoring consent card skipped.");
            }
        }

        return new BehaviorProposalOutcome(
            Compiled: true,
            Sha256: capabilities.Sha256,
            PendingPlanId: planId,
            SubscribedSignals: draft.SubscribedSignals,
            ScopedContracts: draft.ScopedContracts,
            Diagnostics: []);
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
        if (draft is null)
        {
            return false;
        }

        BehaviorMountResult result;
        using (edge?.Enter(edge.Kernel(Id.Brain)))
        {
            result = await Brain.Get<IBehaviorHost>().Mount(draft.ScriptId, draft.CSharpSource, draft.Sha256, ct: ct);
        }
        if (!result.Succeeded)
        {
            return false;
        }

        var nextPlans = State.PendingPlans
            .Where(p => !string.Equals(p.PlanId, trimmedPlanId, StringComparison.Ordinal))
            .ToArray();
        await Store(State with { PendingPlans = nextPlans });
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

        var owner = Id.Brain.Value;
        var experienceId = $"{owner}/{slug}";
        var mounted = await Brain.Get<IBehaviorHost>().ListMounted(ct);

        var requiredContracts = new HashSet<string>(StringComparer.Ordinal);
        var subscribedSignals = new HashSet<string>(StringComparer.Ordinal);
        var hashInput = new System.Text.StringBuilder();
        hashInput.Append(experienceId).Append('|').Append(request.Title).Append('|');

        var matchedCount = 0;
        foreach (var scriptId in request.ScriptIds)
        {
            var entry = mounted.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                matchedCount++;
                hashInput.Append(entry.ScriptId).Append(':').Append(entry.Sha256).Append(';');
                foreach (var c in entry.ScopedContracts) { requiredContracts.Add(c); }
                foreach (var s in entry.SubscribedSignals) { subscribedSignals.Add(s); }
            }
            else if (State.PendingPlans.FirstOrDefault(p => string.Equals(p.ScriptId, scriptId, StringComparison.OrdinalIgnoreCase)) is { } draft)
            {
                matchedCount++;
                hashInput.Append(draft.ScriptId).Append(':').Append(draft.Sha256).Append(';');
                foreach (var c in draft.ScopedContracts) { requiredContracts.Add(c); }
                foreach (var s in draft.SubscribedSignals) { subscribedSignals.Add(s); }
            }
        }

        if (matchedCount == 0)
        {
            return new PackagedSkillOutcome(false, experienceId, string.Empty, string.Empty, string.Empty, request.Audience, [], [], "None of the requested ScriptIds are mounted or staged in this brain.");
        }

        var sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hashInput.ToString()))).ToLowerInvariant();
        var shareUri = $"intochat://a/{experienceId}";
        var webShareUrl = $"https://intochat.io/a/{experienceId}";
        var audience = string.IsNullOrWhiteSpace(request.Audience) ? "Friends" : request.Audience.Trim();

        if (!string.IsNullOrWhiteSpace(request.ShareConversationKey))
        {
            try
            {
                var convKey = request.ShareConversationKey.Contains('/', StringComparison.Ordinal)
                    ? request.ShareConversationKey.Trim()
                    : new NeuronId(Id.Brain, "conversation", request.ShareConversationKey.Trim()).FullKey();
                var cardMarkdown = $"📦 **Shared Skill: {request.Title}** (`{experienceId}`)\n{request.Summary}\n- Audience: `{audience}`\n- SHA-256: `{sha256[..12]}…`\n- Install: `{shareUri}`";
                await Brain.Get<IConversation>(convKey).PostReply("ino", cardMarkdown, cards: null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogInformation(ex, "behavior.authoring share card skipped.");
            }
        }

        return new PackagedSkillOutcome(
            Succeeded: true,
            ExperienceId: experienceId,
            Sha256: sha256,
            ShareUri: shareUri,
            WebShareUrl: webShareUrl,
            Audience: audience,
            RequiredContracts: [.. requiredContracts],
            SubscribedSignals: [.. subscribedSignals]);
    }
}
