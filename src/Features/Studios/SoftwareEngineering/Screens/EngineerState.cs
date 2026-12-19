using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.CiRunners;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.SoftwareEngineering;

public enum EngineerMode
{
    Flow,
    Architecture,
    Code,
    Qa,
}

[GenerateSerializer, Alias("swe.engineer-story")]
public sealed record EngineerStoryItem(
    [property: Id(0)] string Identifier,
    [property: Id(1)] string Title,
    [property: Id(2)] string Status = "Todo",
    [property: Id(3)] string? Milestone = null,
    [property: Id(4)] string? Assignee = null);

[GenerateSerializer, Alias("swe.engineer-work")]
public sealed record EngineerWorkItem(
    [property: Id(0)] string WorkId,
    [property: Id(1)] string Owner,
    [property: Id(2)] string Key,
    [property: Id(3)] string Title,
    [property: Id(4)] string Phase,
    [property: Id(5)] int Done,
    [property: Id(6)] int Total,
    [property: Id(7)] string? Error = null);

[GenerateSerializer, Alias("swe.engineer-state")]
public sealed record EngineerState(
    [property: Id(0)] EngineerMode Mode = EngineerMode.Flow,
    [property: Id(1)] string SelectedStoryId = "",
    [property: Id(2)] string StatusBanner = "Ready — 3 workers idle",
    [property: Id(3)] string MilestoneSlug = "",
    [property: Id(4)] string DevBoxId = SweExperienceDefaults.DefaultDevBoxKey,
    [property: Id(5)] string ReleaseBranch = "",
    [property: Id(6)] string? ReleaseCommitSha = null,
    [property: Id(7)] int PassedScenarios = 0,
    [property: Id(8)] int OTelErrorSpans = 0,
    [property: Id(9)] bool IsApproved = false,
    [property: Id(10)] string? SpecPreview = null,
    [property: Id(11)] string? ArchitecturePreview = null,
    [property: Id(12)] EngineerStoryItem[] Stories = null!,
    [property: Id(13)] EngineerWorkItem[] WorkRuns = null!,
    [property: Id(14)] string? Repository = null,
    [property: Id(15)] CiRunnerPoolSnapshot? CiRunnerSnapshot = null)
{
    public EngineerState()
        : this(EngineerMode.Flow, "", "Ready — 3 workers idle", "", SweExperienceDefaults.DefaultDevBoxKey, "", null, 0, 0, false, null, null, [], [], null, null)
    {
    }

    public EngineerStoryItem[] EffectiveStories => Stories ?? [];
    public EngineerWorkItem[] EffectiveWorkRuns => WorkRuns ?? [];
}

[Signal("engineer.open")]
public sealed record EngineerOpen(
    [property: Id(0)] string? StoryId = null,
    [property: Id(1)] string? MilestoneSlug = null,
    [property: Id(2)] EngineerMode? Mode = null,
    [property: Id(3)] string? DevBoxId = null) : Signal;

[Signal("swe.engineer.set-mode")]
public sealed record SetEngineerMode([property: Id(0)] EngineerMode Mode) : Signal;

[Signal("swe.engineer.select-story")]
public sealed record SelectEngineerStory([property: Id(0)] string StoryId) : Signal;

[Signal("swe.engineer.approve-release")]
public sealed record ApproveEngineerRelease(
    [property: Id(0)] string? StoryId = null,
    [property: Id(1)] string? MilestoneSlug = null,
    [property: Id(2)] string? ReleaseBranch = null,
    [property: Id(3)] string? DevBoxId = null,
    [property: Id(4)] string? ReleaseCommitSha = null,
    [property: Id(5)] string TargetBranch = "main") : Signal;

[Signal("swe.engineer.ask")]
public sealed record AskEngineer([property: Id(0)] string? Prompt = null, [property: Id(1)] string? Role = null) : Signal;

[Signal("swe.engineer.open-repo")]
public sealed record EngineerOpenRepo([property: Id(0)] string? Repository = null, [property: Id(1)] string? Value = null) : Signal;

[Signal("swe.engineer.ci-pause")]
public sealed record EngineerPauseCiRunners([property: Id(0)] string? Reason = null) : Signal;

[Signal("swe.engineer.ci-resume")]
public sealed record EngineerResumeCiRunners : Signal;

[Signal("swe.engineer.ci-unlock")]
public sealed record EngineerUnlockCiRunners : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(EngineerState))]
[JsonSerializable(typeof(EngineerOpen))]
[JsonSerializable(typeof(SetEngineerMode))]
[JsonSerializable(typeof(SelectEngineerStory))]
[JsonSerializable(typeof(ApproveEngineerRelease))]
[JsonSerializable(typeof(AskEngineer))]
[JsonSerializable(typeof(EngineerOpenRepo))]
[JsonSerializable(typeof(EngineerPauseCiRunners))]
[JsonSerializable(typeof(EngineerResumeCiRunners))]
[JsonSerializable(typeof(EngineerUnlockCiRunners))]
public sealed partial class EngineerJsonContext : JsonSerializerContext;
