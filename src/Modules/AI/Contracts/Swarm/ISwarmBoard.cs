using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Swarm;

public sealed record SwarmGoal(string RootWorkId, string Title, string ConversationKey);
public sealed record SwarmMember(string Name, string Role, string Model, string State, string? CurrentWorkId = null, long LastSeq = 0);
public sealed record SwarmPost(long Seq, string Author, string[] Mentions, string Kind, string Body, string? WorkId, DateTimeOffset Timestamp);
public sealed record SwarmBoardSnapshot(string SwarmId, SwarmGoal? Goal, SwarmMember[] Members, SwarmPost[] Board, long HeadSeq);

[Signal("swarm.board.posted")]
public sealed record SwarmBoardPosted(string SwarmId, SwarmPost Post, string? RootWorkId = null, string? ConversationKey = null) : Signal;

[Signal("swarm.member.changed")]
public sealed record SwarmMemberChanged(string SwarmId, SwarmMember Member) : Signal;

[NeuronAlias("ai.swarm-board"), DefaultNeuronType("ai.swarm-board"), DefaultNeuronKey(DefaultKey)]
public interface ISwarmBoard
{
    const string DefaultKey = "default";

    Task<SwarmBoardSnapshot> Initialize(SwarmGoal goal, CancellationToken ct = default);
    Task<SwarmMember> UpsertMember(SwarmMember member, CancellationToken ct = default);
    Task<SwarmPost> Post(string author, string[] mentions, string kind, string body, string? workId = null, CancellationToken ct = default);
    [ReadOnlyCall, Interleaves] Task<SwarmBoardSnapshot> Snapshot(CancellationToken ct = default);
    [ReadOnlyCall, Interleaves] Task<SwarmPost[]> ReadSince(long sinceSeq = 0, int limit = 50, CancellationToken ct = default);
}
