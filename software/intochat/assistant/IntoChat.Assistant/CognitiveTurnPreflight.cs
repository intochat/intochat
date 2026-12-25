using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.Assistant;

public sealed record CognitivePreflightRequest(
    string BrainId,
    string Query,
    string? EnvironmentAnchor = null,
    IResonanceField? ResonanceField = null,
    IBrainMemory? BrainMemory = null,
    IBehaviorHost? BehaviorHost = null,
    double SystemOneThreshold = 0.85,
    int MaxWokenZettels = 8);

public sealed record CognitivePreflightResult(
    string Query,
    string[] WokenZettelIds,
    string[] MemorySnippets,
    string[] ActiveSkillIds,
    bool CanUseSystemOneFastPath,
    string? FastPathRoute,
    string? FastPathReply,
    double Confidence,
    string? PlaybookInstructions,
    string[]? StandingRules = null,
    string[]? LearnedPreferences = null,
    string? WorkingScratchpad = null,
    string[]? NeighborMemorySnippets = null);

public sealed class CognitiveTurnPreflight
{
    public async Task<CognitivePreflightResult> PrepareAsync(
        CognitivePreflightRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = request.Query?.Trim() ?? string.Empty;

        string[] wokenIds = [];
        string? playbook = null;
        var confidence = 0.0;
        string? fastPathRoute = null;
        string? fastPathReply = null;

        if (request.ResonanceField is not null && !string.IsNullOrWhiteSpace(query))
        {
            var pack = await request.ResonanceField
                .PrepareTurn(
                    utterance: query,
                    conversationKey: request.EnvironmentAnchor ?? "conversations/main",
                    ct: cancellationToken)
                .ConfigureAwait(false);

            playbook = pack.ExpertiseInstructionsBlock;
            wokenIds = pack.PreferredTools ?? [];
            if (pack.HitSystemOne && !string.IsNullOrWhiteSpace(pack.GroundedReplyText))
            {
                confidence = 0.95;
                fastPathRoute = pack.WinningRuleId ?? "system-1";
                fastPathReply = pack.GroundedReplyText;
            }
            else if (!string.IsNullOrWhiteSpace(playbook))
            {
                confidence = 0.50;
            }
        }

        string[] memorySnippets = [];
        string[] standingRules = [];
        string[] learnedPreferences = [];
        string? workingScratchpad = null;
        string[] neighborSnippets = [];

        if (request.BrainMemory is not null)
        {
            var activeScope = string.IsNullOrWhiteSpace(request.BrainId) ? "owner" : request.BrainId;
            var pack = await request.BrainMemory
                .AssembleTurnPack(query, activeScope: activeScope, limit: Math.Max(4, request.MaxWokenZettels), ct: cancellationToken)
                .ConfigureAwait(false);

            standingRules = pack.StandingRules?.Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];
            learnedPreferences = pack.LearnedPreferences?.Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];
            memorySnippets = pack.RecalledLines?.Where(static s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];

            var scratchpad = await request.BrainMemory
                .UpsertWorkingNote("scratchpad", content: null, ct: cancellationToken)
                .ConfigureAwait(false);
            workingScratchpad = string.IsNullOrWhiteSpace(scratchpad) ? null : scratchpad;

            if (!string.IsNullOrWhiteSpace(query))
            {
                var topHits = await request.BrainMemory
                    .SearchMemory(query, limit: 1, ct: cancellationToken)
                    .ConfigureAwait(false);
                if (topHits.Length > 0 && !string.IsNullOrWhiteSpace(topHits[0].Id))
                {
                    var neighbors = await request.BrainMemory
                        .ExpandMemoryNeighbors(topHits[0].Id, limit: 4, ct: cancellationToken)
                        .ConfigureAwait(false);
                    neighborSnippets = neighbors
                        .Select(static n => n.Snippet)
                        .Where(static s => !string.IsNullOrWhiteSpace(s))
                        .ToArray();
                }
            }
        }

        string[] activeSkillIds = [];
        if (request.BehaviorHost is not null)
        {
            var mounted = await request.BehaviorHost.ListMounted(cancellationToken).ConfigureAwait(false);
            activeSkillIds = mounted
                .Where(static s => s.Status is BehaviorMountStatus.Mounted or BehaviorMountStatus.Running)
                .Select(static s => s.ScriptId)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        var canFastPath = confidence >= request.SystemOneThreshold
            && fastPathRoute is not null
            && fastPathReply is not null;
        return new CognitivePreflightResult(
            Query: query,
            WokenZettelIds: wokenIds,
            MemorySnippets: memorySnippets,
            ActiveSkillIds: activeSkillIds,
            CanUseSystemOneFastPath: canFastPath,
            FastPathRoute: fastPathRoute,
            FastPathReply: fastPathReply,
            Confidence: confidence,
            PlaybookInstructions: playbook,
            StandingRules: standingRules,
            LearnedPreferences: learnedPreferences,
            WorkingScratchpad: workingScratchpad,
            NeighborMemorySnippets: neighborSnippets);
    }
}
