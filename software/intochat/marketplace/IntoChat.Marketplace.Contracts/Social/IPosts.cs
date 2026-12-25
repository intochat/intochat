using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Apps.Social;

[GenerateSerializer]
public sealed record PostDraft(
    [property: Id(0)] string Text,
    [property: Id(1)] string? Id = null,
    [property: Id(2)] string? Title = null,
    [property: Id(3)] Audience? Audience = null,
    [property: Id(4)] string? AttachmentCid = null);

[GenerateSerializer]
public sealed record PostReaction([property: Id(0)] string Account, [property: Id(1)] string Kind, [property: Id(2)] DateTimeOffset At);

[GenerateSerializer]
public sealed record PostComment([property: Id(0)] string Id, [property: Id(1)] string Author, [property: Id(2)] string Text, [property: Id(3)] DateTimeOffset At);

[GenerateSerializer]
public sealed record SocialPost(
    [property: Id(0)] string Id,
    [property: Id(1)] string Author,
    [property: Id(2)] string Text,
    [property: Id(3)] PostReaction[] Reactions,
    [property: Id(4)] PostComment[] Comments,
    [property: Id(5)] long Sequence,
    [property: Id(6)] DateTimeOffset CreatedAt,
    [property: Id(7)] Audience Audience,
    [property: Id(8)] string? Title = null,
    [property: Id(9)] string? AttachmentCid = null);

[GenerateSerializer]
public sealed record PostPage([property: Id(0)] SocialPost[] Posts, [property: Id(1)] long NextCursor);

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
