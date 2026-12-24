using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.Social;

public sealed record PostDraft(
    string Text,
    string? Id = null,
    string? Title = null,
    Audience? Audience = null,
    string? AttachmentCid = null);

public sealed record PostReaction(string Account, string Kind, DateTimeOffset At);

public sealed record PostComment(string Id, string Author, string Text, DateTimeOffset At);

public sealed record SocialPost(
    string Id,
    string Author,
    string Text,
    PostReaction[] Reactions,
    PostComment[] Comments,
    long Sequence,
    DateTimeOffset CreatedAt,
    Audience Audience,
    string? Title = null,
    string? AttachmentCid = null);

public sealed record PostPage(SocialPost[] Posts, long NextCursor);

[Shareable, NeuronAlias("social.posts"), DefaultNeuronType("social.posts"), DefaultNeuronKey(DefaultKey)]
public interface IPosts : Orleans.IGrainWithStringKey
{
    const string DefaultKey = "default";

    Task<string> Publish(PostDraft draft, CancellationToken ct = default);

    [Shared, Orleans.Concurrency.ReadOnly]
    Task<PostPage> Since(long cursor = 0, CancellationToken ct = default);

    [Shared]
    Task React(string postId, string reaction, CancellationToken ct = default);

    [Shared]
    Task<string> Comment(string postId, string text, CancellationToken ct = default);
}
