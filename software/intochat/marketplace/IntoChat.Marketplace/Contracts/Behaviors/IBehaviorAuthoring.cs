using IntoChat.Contracts;

namespace IntoChat.Modules.Behaviors;

[NeuronAlias("behavior.authoring"), DefaultNeuronType("behavior.authoring"), DefaultNeuronKey(DefaultKey)]
public interface IBehaviorAuthoring
{
    const string DefaultKey = "main";

    static string Key(string brainId) => $"{brainId}/main";

    [Orleans.Concurrency.AlwaysInterleave]
    Task<BehaviorProposalOutcome> ProposeScript(BehaviorScriptProposal proposal, CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave, IntoChat.Access.PersonOnly]
    Task<bool> ApprovePlan(string planId, CancellationToken ct = default);

    [Orleans.Concurrency.AlwaysInterleave, IntoChat.Access.PersonOnly]
    Task<PackagedSkillOutcome> PackageMountedSkill(PackageSkillRequest request, CancellationToken ct = default);
}

public sealed record PackageSkillRequest(
    string[] ScriptIds,
    string HandleSlug,
    string Title,
    string Summary,
    string Audience = "Friends",
    string? ShareConversationKey = null);

public sealed record PackagedSkillOutcome(
    bool Succeeded,
    string ExperienceId,
    string Sha256,
    string ShareUri,
    string WebShareUrl,
    string Audience,
    string[] RequiredContracts,
    string[] SubscribedSignals,
    string? Error = null);

public sealed record BehaviorScriptProposal(
    string ScriptId,
    string Title,
    string WhatItDoes,
    string TriggerSummary,
    string CSharpSource,
    string? ConversationKey = null);

public sealed record BehaviorProposalOutcome(
    bool Compiled,
    string? Sha256,
    string? PendingPlanId,
    string[] SubscribedSignals,
    string[] ScopedContracts,
    string[] Diagnostics);
