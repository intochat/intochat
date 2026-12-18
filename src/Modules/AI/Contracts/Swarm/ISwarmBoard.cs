using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Swarm;

/// <summary>Root goal metadata for a reactive <c>IWork</c>-backed swarm.</summary>
public sealed record SwarmGoal(
    string RootWorkId,
    string Title,
    string ConversationKey);

/// <summary>One roster member participating in a swarm.</summary>
public sealed record SwarmMember(
    string Name,
    string Role,
    string Model,
    string State,
    string? CurrentWorkId = null,
    long LastSeq = 0);

/// <summary>One immutable append-only post on a swarm message board.</summary>
public sealed record SwarmPost(
    long Seq,
    string Author,
    string[] Mentions,
    string Kind,
    string Body,
    string? WorkId,
    DateTimeOffset Timestamp);

/// <summary>Point-in-time durable snapshot of a swarm board.</summary>
public sealed record SwarmBoardSnapshot(
    string SwarmId,
    SwarmGoal? Goal,
    SwarmMember[] Members,
    SwarmPost[] Board,
    long HeadSeq);

/// <summary>Published whenever a post is appended to <see cref="ISwarmBoard"/>.</summary>
[Signal("swarm.board.posted")]
public sealed record SwarmBoardPosted(
    string SwarmId,
    SwarmPost Post,
    string? RootWorkId = null,
    string? ConversationKey = null) : Signal;

/// <summary>Published whenever a swarm member joins or changes state/work assignment.</summary>
[Signal("swarm.member.changed")]
public sealed record SwarmMemberChanged(
    string SwarmId,
    SwarmMember Member) : Signal;

/// <summary>
/// Lean durable swarm board keyed by <c>swarmId</c> (<c>brain/ai.swarm-board/{swarmId}</c>).
/// Stores the root <see cref="SwarmGoal"/>, roster <see cref="SwarmMember"/>s, and append-only <see cref="SwarmPost"/> feed.
/// </summary>
[NeuronAlias("ai.swarm-board"), DefaultNeuronType("ai.swarm-board"), DefaultNeuronKey(DefaultKey)]
public interface ISwarmBoard
{
    const string DefaultKey = "default";

    Task<SwarmBoardSnapshot> Initialize(SwarmGoal goal, CancellationToken ct = default);

    Task<SwarmMember> UpsertMember(SwarmMember member, CancellationToken ct = default);

    Task<SwarmPost> Post(
        string author,
        string[] mentions,
        string kind,
        string body,
        string? workId = null,
        CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<SwarmBoardSnapshot> Snapshot(CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<SwarmPost[]> ReadSince(long sinceSeq = 0, int limit = 50, CancellationToken ct = default);
}
