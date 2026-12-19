using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Social;

public sealed record SharedSourceFile(string Path, string Content);

public sealed record AppDefinitionShare(string AppId, string Title, SharedSourceFile[] Files);

public sealed record PostDraft(
    string Text,
    string[] AudienceAccounts,
    AppDefinitionShare? SharedApp = null,
    string? Id = null,
    string? Title = null,
    Audience? Audience = null,
    PostEmbeddedApp[]? EmbeddedApps = null,
    string? ForkedFrom = null,
    DateTimeOffset? CreatedAt = null,
    string? TemplateSource = null);

public sealed record PostReaction(string Account, string Kind, DateTimeOffset At);

public sealed record PostComment(string Id, string Author, string Text, DateTimeOffset At);

public sealed record SocialPost(
    string Id,
    string Author,
    string Text,
    string[] AudienceAccounts,
    PostReaction[] Reactions,
    PostComment[] Comments,
    long Sequence,
    DateTimeOffset CreatedAt,
    AppDefinitionShare? SharedApp = null,
    string? Title = null,
    Audience? Audience = null,
    PostEmbeddedApp[]? EmbeddedApps = null,
    string? ForkedFrom = null,
    string? TemplateSource = null);

public sealed record PostPage(SocialPost[] Posts, long NextCursor);

[Shareable, Offered, NeuronAlias("social.posts"), DefaultNeuronType("social.posts"), DefaultNeuronKey(DefaultKey)]
public interface IPosts
{
    const string DefaultKey = "default";

    Task<string> Publish(PostDraft draft, CancellationToken ct = default);

    [Shared, ReadOnlyCall]
    Task<PostPage> Since(long cursor = 0, CancellationToken ct = default);

    [Shared]
    Task React(string postId, string reaction, CancellationToken ct = default);

    [Shared]
    Task<string> Comment(string postId, string text, CancellationToken ct = default);
}
