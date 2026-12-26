using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Contracts.Skills;

[GenerateSerializer]
public enum SkillVisibility
{
    Private = 0,
    Shared = 1,
    Public = 2,
}

[GenerateSerializer]
public sealed record SkillStep(
    [property: Id(0)] string Id,
    [property: Id(1)] string Op,
    [property: Id(2)] string ArgsJson = "{}",
    [property: Id(3)] int RetryWithLlm = 0);

[GenerateSerializer]
public sealed record DeclarativeSkill(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string Version,
    [property: Id(2)] string Title,
    [property: Id(3)] string Domain,
    [property: Id(4)] string[] Archetypes,
    [property: Id(5)] string DefaultArchetype,
    [property: Id(6)] SkillStep[] Steps,
    [property: Id(7)] string[] Rules);

[GenerateSerializer]
public sealed record SkillPatch(
    [property: Id(0)] string PatchId,
    [property: Id(1)] string BaseSkillId,
    [property: Id(2)] string Title,
    [property: Id(3)] SkillVisibility Visibility = SkillVisibility.Private,
    [property: Id(4)] SkillStep[]? AppendSteps = null,
    [property: Id(5)] SkillStep[]? ReplaceSteps = null,
    [property: Id(6)] string[]? AddedRules = null);

[GenerateSerializer]
public sealed record SkillOverlayState
{
    [Id(0)] public SkillPatch[] Patches { get; init; } = [];
}

public sealed record SkillOverlaysChanged(int PatchCount) : DigitalBrain.Signal;

[NeuronAlias("os.skill-overlays"), DefaultNeuronType("os.skill-overlays"), DefaultNeuronKey(DefaultKey)]
public interface ISkillOverlayStore
{
    const string DefaultKey = "skill-overlays";

    Task<SkillOverlayState> Read();

    Task<SkillPatch> SavePatch(SkillPatch patch);

    Task<bool> RemovePatch(string patchId);
}
