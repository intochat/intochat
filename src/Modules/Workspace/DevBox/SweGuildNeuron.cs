using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.SoftwareEngineering.Contracts;

namespace IntoChat.OS.Modules.Workspace.DevBox;

[GenerateSerializer, Alias("swe.guild.state")]
[ExportableState]
internal sealed record SweGuildState
{
    [Id(0)] public SweGuildMissionStatus? LastMission { get; init; }
    [Id(1)] public string[] CompletedMissionIds { get; init; } = [];
}

/// <summary>
/// Thin per-brain Orleans grain (<c>[Neuron("swe.guild")]</c>) delegating long-running multi-lane
/// background execution to <see cref="SweGuildService"/> (mirroring <c>GiDojoNeuron</c> -> <c>InoGiDojoService</c>)
/// so 20-lane parallel DeepSeek refactoring + <c>211</c> Architecture test builds never hit Orleans's 120s grain turn timeout.
/// </summary>
[Neuron("swe.guild")]
internal sealed class SweGuildNeuron(
    SweGuildService guildService) : Neuron<SweGuildState>, ISweGuild
{
    public Task<SweArchitectureAtlasReport> SyncArchitectureAtlas(
        string? targetArea = null,
        string? repositoryPath = null,
        CancellationToken ct = default)
    {
        RequireTrustedCaller();
        return guildService.SyncArchitectureAtlasAsync(Id.Brain, Context.Caller, targetArea, repositoryPath, ct);
    }

    public Task<SweArchitectureBlueprint> PlanBlueprint(
        string goal,
        string? targetArea = null,
        int maxSlices = 8,
        string? repositoryPath = null,
        CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentException.ThrowIfNullOrWhiteSpace(goal);
        return guildService.PlanBlueprintAsync(Id.Brain, Context.Caller, goal, targetArea, maxSlices, repositoryPath, ct);
    }

    public Task<SweGuildMissionStatus> StartMission(SweGuildMissionRequest request, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Goal);
        ct.ThrowIfCancellationRequested();

        var started = guildService.StartBackgroundMission(Id.Brain, Context.Caller, request);
        return Task.FromResult(started);
    }

    public async Task<SweGuildMissionStatus> RunMission(SweGuildMissionRequest request, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Goal);

        var completed = await guildService.ExecuteMissionAsync(Id.Brain, Context.Caller, request, ct).ConfigureAwait(true);
        await SaveMissionStateAsync(completed).ConfigureAwait(true);
        return completed;
    }

    [ReadOnlyCall]
    public Task<SweGuildMissionStatus> Status(string? missionId = null, CancellationToken ct = default)
    {
        RequireTrustedCaller();
        ct.ThrowIfCancellationRequested();
        var current = guildService.GetLiveStatus(Id.Brain) ?? State.LastMission ?? new SweGuildMissionStatus();
        return Task.FromResult(current);
    }

    internal static SweGuildSlicePlan[] EnforceDisjointWaveDependencies(IReadOnlyList<SweGuildSlicePlan> rawSlices)
    {
        var result = new List<SweGuildSlicePlan>(rawSlices.Count);
        for (var i = 0; i < rawSlices.Count; i++)
        {
            var cur = rawSlices[i];
            var deps = new HashSet<string>(cur.DependsOnSliceIds ?? [], StringComparer.OrdinalIgnoreCase);
            for (var j = 0; j < i; j++)
            {
                var earlier = result[j];
                if (SweGuildArchitectureAtlas.PathsOverlap(earlier.OwnedPaths, cur.OwnedPaths))
                {
                    deps.Add(earlier.SliceId);
                }
            }

            deps.Remove(cur.SliceId);
            result.Add(cur with { DependsOnSliceIds = [.. deps] });
        }

        return [.. result];
    }

    private async Task SaveMissionStateAsync(SweGuildMissionStatus status)
    {
        var ids = State.CompletedMissionIds
            .Where(id => !string.Equals(id, status.MissionId, StringComparison.Ordinal))
            .Append(status.MissionId)
            .TakeLast(32)
            .ToArray();
        await Store(State with { LastMission = status, CompletedMissionIds = ids }).ConfigureAwait(true);
    }

    private void RequireTrustedCaller()
    {
        var caller = RequireSameBrain();
        if (caller.Actor is Actor.Person or Actor.Kernel or Actor.Module or Actor.Agent)
        {
            return;
        }

        throw new UnauthorizedAccessException($"SweGuildNeuron refuses untrusted caller '{caller.Actor.GetType().Name}'.");
    }
}
