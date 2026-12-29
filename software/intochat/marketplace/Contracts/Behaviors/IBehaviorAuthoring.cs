using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Contracts.Behaviors;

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

[Orleans.GenerateSerializer]
public sealed record PackageSkillRequest(
    [property: Orleans.Id(0)] string[] ScriptIds,
    [property: Orleans.Id(1)] string HandleSlug,
    [property: Orleans.Id(2)] string Title,
    [property: Orleans.Id(3)] string Summary,
    [property: Orleans.Id(4)] string Audience = "Friends",
    [property: Orleans.Id(5)] string? ShareConversationKey = null);

[Orleans.GenerateSerializer]
public sealed record PackagedSkillOutcome(
    [property: Orleans.Id(0)] bool Succeeded,
    [property: Orleans.Id(1)] string ExperienceId,
    [property: Orleans.Id(2)] string Sha256,
    [property: Orleans.Id(3)] string ShareUri,
    [property: Orleans.Id(4)] string WebShareUrl,
    [property: Orleans.Id(5)] string Audience,
    [property: Orleans.Id(6)] string[] RequiredContracts,
    [property: Orleans.Id(7)] string[] SubscribedSignals,
    [property: Orleans.Id(8)] string? Error = null);

[Orleans.GenerateSerializer]
public sealed record BehaviorScriptProposal(
    [property: Orleans.Id(0)] string ScriptId,
    [property: Orleans.Id(1)] string Title,
    [property: Orleans.Id(2)] string WhatItDoes,
    [property: Orleans.Id(3)] string TriggerSummary,
    [property: Orleans.Id(4)] string CSharpSource,
    [property: Orleans.Id(5)] string? ConversationKey = null);

[Orleans.GenerateSerializer]
public sealed record BehaviorProposalOutcome(
    [property: Orleans.Id(0)] bool Compiled,
    [property: Orleans.Id(1)] string? Sha256,
    [property: Orleans.Id(2)] string? PendingPlanId,
    [property: Orleans.Id(3)] string[] SubscribedSignals,
    [property: Orleans.Id(4)] string[] ScopedContracts,
    [property: Orleans.Id(5)] string[] Diagnostics);
