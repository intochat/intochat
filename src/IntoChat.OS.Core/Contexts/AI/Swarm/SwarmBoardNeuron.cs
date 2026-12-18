using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Swarm;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SwarmBoardState))]
[JsonSerializable(typeof(SwarmGoal))]
[JsonSerializable(typeof(SwarmMember))]
[JsonSerializable(typeof(SwarmMember[]))]
[JsonSerializable(typeof(SwarmPost))]
[JsonSerializable(typeof(SwarmPost[]))]
[JsonSerializable(typeof(SwarmBoardSnapshot))]
[JsonSerializable(typeof(SwarmBoardPosted))]
[JsonSerializable(typeof(SwarmMemberChanged))]
internal sealed partial class SwarmJsonContext : JsonSerializerContext;

internal sealed record SwarmBoardState
{
    public const int MaxBoardPosts = 2_048;

    public SwarmGoal? Goal { get; init; }

    public SwarmMember[] Members { get; init; } = [];

    public SwarmPost[] Board { get; init; } = [];

    public long HeadSeq { get; init; }

    public SwarmBoardSnapshot ToSnapshot(string swarmId)
        => new(swarmId, Goal, Members, Board, HeadSeq);

    public SwarmBoardState WithMember(SwarmMember member)
    {
        var list = Members
            .Where(m => !string.Equals(m.Name, member.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        list.Add(member);
        return this with { Members = [.. list] };
    }

    public SwarmBoardState AppendPost(SwarmPost post)
    {
        var nextBoard = Board.Length >= MaxBoardPosts
            ? [.. Board.Skip(Board.Length - MaxBoardPosts + 1), post]
            : (SwarmPost[])[.. Board, post];

        var nextMembers = Members;
        var idx = Array.FindIndex(Members, m => string.Equals(m.Name, post.Author, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            nextMembers = [.. Members];
            nextMembers[idx] = nextMembers[idx] with
            {
                LastSeq = post.Seq,
                CurrentWorkId = post.WorkId ?? nextMembers[idx].CurrentWorkId,
            };
        }

        return this with
        {
            Board = nextBoard,
            Members = nextMembers,
            HeadSeq = post.Seq,
        };
    }
}

/// <summary>
/// Lean durable swarm board neuron (<c>ai.swarm-board</c>) hosted on <c>DurableNeuronHostGrain</c>
/// (<c>Orleans.Journaling</c> WAL on silo, identical execution on <c>TestOS</c>).
/// </summary>
[Neuron("ai.swarm-board"), DurableNeuron]
internal sealed class SwarmBoardNeuron : Neuron<SwarmBoardState>, ISwarmBoard
{
    static SwarmBoardNeuron()
    {
        RuntimeProtocol.Register(SwarmJsonContext.Default);
    }

    public async Task<SwarmBoardSnapshot> Initialize(SwarmGoal goal, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal.RootWorkId);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(goal.ConversationKey);

        var normalized = new SwarmGoal(
            goal.RootWorkId.Trim(),
            goal.Title.Trim(),
            goal.ConversationKey.Trim());
        var next = State with { Goal = normalized };
        var initPost = new SwarmPost(0, "system", [], "goal", normalized.Title, normalized.RootWorkId, Context.Time.GetUtcNow());
        await Save(next, [new SwarmBoardPosted(Id.Key, initPost, normalized.RootWorkId, normalized.ConversationKey)]).ConfigureAwait(true);
        return next.ToSnapshot(Id.Key);
    }

    public async Task<SwarmMember> UpsertMember(SwarmMember member, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(member);
        ArgumentException.ThrowIfNullOrWhiteSpace(member.Name);

        var normalized = member with
        {
            Name = member.Name.Trim(),
            Role = string.IsNullOrWhiteSpace(member.Role) ? "worker" : member.Role.Trim(),
            Model = string.IsNullOrWhiteSpace(member.Model) ? "default" : member.Model.Trim(),
            State = string.IsNullOrWhiteSpace(member.State) ? "waiting" : member.State.Trim(),
        };
        var next = State.WithMember(normalized);
        await Save(next, [new SwarmMemberChanged(Id.Key, normalized)]).ConfigureAwait(true);
        return normalized;
    }

    public async Task<SwarmPost> Post(
        string author,
        string[] mentions,
        string kind,
        string body,
        string? workId = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        var cleanMentions = (mentions ?? [])
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Select(static m => m.Trim().TrimStart('@'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var seq = State.HeadSeq + 1;
        var post = new SwarmPost(
            Seq: seq,
            Author: author.Trim(),
            Mentions: cleanMentions,
            Kind: string.IsNullOrWhiteSpace(kind) ? "note" : kind.Trim(),
            Body: body.Trim(),
            WorkId: string.IsNullOrWhiteSpace(workId) ? null : workId.Trim(),
            Timestamp: Context.Time.GetUtcNow());

        var next = State.AppendPost(post);
        var signal = new SwarmBoardPosted(Id.Key, post, next.Goal?.RootWorkId, next.Goal?.ConversationKey);
        await Save(next, [signal]).ConfigureAwait(true);
        return post;
    }

    public Task<SwarmBoardSnapshot> Snapshot(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        return Task.FromResult(State.ToSnapshot(Id.Key));
    }

    public Task<SwarmPost[]> ReadSince(long sinceSeq = 0, int limit = 50, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        var clamped = Math.Clamp(limit, 1, 200);
        var posts = State.Board
            .Where(p => p.Seq > sinceSeq)
            .Take(clamped)
            .ToArray();
        return Task.FromResult(posts);
    }
}
