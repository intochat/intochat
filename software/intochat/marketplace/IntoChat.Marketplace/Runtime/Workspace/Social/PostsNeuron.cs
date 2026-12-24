using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps.Social;

internal interface IPostsGrain : IPosts, IGrainWithStringKey;

[GrainType(PostsType)]
internal sealed partial class PostsNeuron(
    [PersistentState("social-posts", "brain-state")] IPersistentState<PostsState> state,
    IFriendCheck? friends = null) : AggregateGrainBase<PostsState>(state), IPostsGrain
{
    public const string PostsType = "social.posts";
    public const int MaxRecentPosts = 200;
    public const int MaxCommentsPerPost = 200;

    private static SocialPost[] AppendBoundedPosts(SocialPost[] existing, SocialPost? replaced, SocialPost next)
    {
        var kept = existing.Where(p => !ReferenceEquals(p, replaced)).Append(next).ToArray();
        return kept.Length <= MaxRecentPosts ? kept : kept[^MaxRecentPosts..];
    }

    public async Task<string> Publish(PostDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Text);
        var author = RequireSameBrain(() => new UnauthorizedAccessException($"Only brain '{Id.Brain.Value}' may publish posts.")).For?.Account ?? Id.Brain.Value;

        var sequence = State.NextSequence + 1;
        var postId = string.IsNullOrWhiteSpace(draft.Id) ? Guid.NewGuid().ToString("N") : draft.Id.Trim();
        var replaced = State.Posts.FirstOrDefault(existing => string.Equals(existing.Id, postId, StringComparison.Ordinal));
        var post = new SocialPost(
            postId,
            author,
            draft.Text.Trim(),
            replaced?.Reactions ?? [],
            replaced?.Comments ?? [],
            sequence,
            replaced?.CreatedAt ?? Clock.GetUtcNow(),
            NormalizeAudience(draft.Audience),
            string.IsNullOrWhiteSpace(draft.Title) ? null : draft.Title.Trim(),
            string.IsNullOrWhiteSpace(draft.AttachmentCid) ? null : draft.AttachmentCid.Trim());

        await Store(new PostsState(AppendBoundedPosts(State.Posts, replaced, post), sequence));
        return postId;
    }

    public async Task<PostPage> Since(long cursor = 0, CancellationToken ct = default)
    {
        var (account, isOwner) = await AuthorizeReaderAsync();
        var visible = State.Posts
            .Where(p => p.Sequence > cursor && (isOwner || Admits(p.Audience, account)))
            .OrderBy(static p => p.Sequence)
            .ToArray();

        var nextCursor = visible.Length > 0 ? visible[^1].Sequence : cursor;
        return new PostPage(visible, nextCursor);
    }

    public async Task React(string postId, string reaction, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(postId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reaction);

        var (account, isOwner) = await AuthorizeReaderAsync();
        var index = FindVisiblePost(postId, account, isOwner);
        var post = State.Posts[index];

        var kind = reaction.Trim();
        var updatedReactions = post.Reactions
            .Where(r => !(string.Equals(r.Account, account, StringComparison.Ordinal)
                && string.Equals(r.Kind, kind, StringComparison.Ordinal)))
            .Append(new PostReaction(account, kind, Clock.GetUtcNow()))
            .ToArray();

        var updatedPosts = State.Posts.ToArray();
        updatedPosts[index] = post with { Reactions = updatedReactions };
        await Store(State with { Posts = updatedPosts });
    }

    public async Task<string> Comment(string postId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(postId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var (account, isOwner) = await AuthorizeReaderAsync();
        var index = FindVisiblePost(postId, account, isOwner);
        var post = State.Posts[index];

        var commentId = Guid.NewGuid().ToString("N");
        var comment = new PostComment(commentId, account, text.Trim(), Clock.GetUtcNow());

        var updatedComments = post.Comments.Length < MaxCommentsPerPost
            ? [.. post.Comments, comment]
            : (PostComment[])[.. post.Comments.Skip(post.Comments.Length - (MaxCommentsPerPost - 1)), comment];
        var updatedPosts = State.Posts.ToArray();
        updatedPosts[index] = post with { Comments = updatedComments };
        await Store(State with { Posts = updatedPosts });
        return commentId;
    }

    private async Task<(string Account, bool IsOwner)> AuthorizeReaderAsync()
    {
        var caller = RequireCaller();
        if (IsSameBrainCaller()) { return (caller.For?.Account ?? Id.Brain.Value, true); }
        var account = caller.For?.Account;
        if (string.IsNullOrEmpty(account) || friends is null || !await friends.IsFriend(Id.Brain, account))
        {
            throw new UnauthorizedAccessException($"offer.none: the posts of '{Id.Brain.Value}' are for its owner and the owner's friends.");
        }
        return (account, false);
    }

    private int FindVisiblePost(string postId, string account, bool isOwner)
    {
        for (var i = 0; i < State.Posts.Length; i++)
        {
            if (string.Equals(State.Posts[i].Id, postId, StringComparison.Ordinal) && (isOwner || Admits(State.Posts[i].Audience, account)))
            {
                return i;
            }
        }
        throw new KeyNotFoundException($"Post '{postId}' was not found.");
    }

    private static Audience NormalizeAudience(Audience? audience) => audience switch
    {
        Audience.Only only => new Audience.Only([.. (only.Accounts ?? []).Where(static a => !string.IsNullOrWhiteSpace(a.Value)).Select(static a => new AccountId(a.Value.Trim())).Distinct()]),
        not null => audience,
        null => new Audience.Friends(),
    };

    private static bool Admits(Audience audience, string account) => audience switch
    {
        Audience.Public or Audience.Friends => true,
        Audience.Only only => (only.Accounts ?? []).Any(a => string.Equals(a.Value, account, StringComparison.Ordinal)),
        _ => false,
    };
}
