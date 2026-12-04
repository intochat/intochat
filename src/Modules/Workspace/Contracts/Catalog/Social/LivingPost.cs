using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Apps.Social;

/// <summary>
/// Discriminated union representing what a <see cref="LivingPost"/> renders:
/// either a lightweight X-style <see cref="Note"/> or an interactive <see cref="LivingApp"/>
/// backed by a Behavior Script / shared app definition.
/// </summary>
public abstract record PostPayload
{
    public sealed record Note(string Markdown) : PostPayload;

    public sealed record LivingApp(
        string Caption,
        string AppId,
        string Title,
        bool AllowFork,
        string? ForkedFrom = null) : PostPayload;
}

/// <summary>
/// Clean DDD projection over <see cref="SocialPost"/> separating lightweight notes from
/// executable Living Mini-Apps without breaking existing <see cref="IPosts"/> wire contracts.
/// </summary>
public sealed record LivingPost(
    string Id,
    string Author,
    PostPayload Payload,
    Audience? Visibility,
    int ReactionCount,
    int CommentCount,
    long Sequence,
    DateTimeOffset CreatedAt)
{
    public static LivingPost FromSocialPost(SocialPost post)
    {
        ArgumentNullException.ThrowIfNull(post);
        PostPayload payload = post.SharedApp is { } app
            ? new PostPayload.LivingApp(
                Caption: post.Text,
                AppId: app.AppId,
                Title: string.IsNullOrWhiteSpace(post.Title) ? app.Title : post.Title,
                AllowFork: true,
                ForkedFrom: post.ForkedFrom)
            : new PostPayload.Note(post.Text);

        return new LivingPost(
            Id: post.Id,
            Author: post.Author,
            Payload: payload,
            Visibility: post.Audience,
            ReactionCount: post.Reactions.Length,
            CommentCount: post.Comments.Length,
            Sequence: post.Sequence,
            CreatedAt: post.CreatedAt);
    }
}
