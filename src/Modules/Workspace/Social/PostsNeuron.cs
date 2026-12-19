using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Social;

[Neuron(PostsNeuron.PostsType)]
internal sealed partial class PostsNeuron(ILogger<PostsNeuron> logger, IServiceProvider? services = null) : Neuron<PostsState>, IPosts
{
    public const string PostsType = "social.posts";

    private readonly partial record struct Reader(string Account, bool OwnSide);

    private Task? _import;

    private Task HearTheRoster() => Context.Wires.Ensure<FriendAdded>(FriendsDefaults.Id(Id.Brain.Value));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        if (State.Posts.Length == 0) { return; }
        try
        {
            using var own = AsPostsModule();
            await HearTheRoster().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("posts.roster-subscribe", error).ConfigureAwait(true);
        }
    }

    [On]
    public async Task On(FriendAdded added)
    {
        ArgumentNullException.ThrowIfNull(added);
        var account = added.Account.Value;
        if (string.IsNullOrEmpty(account) || !State.Posts.Any(post => PostAudience.Admits(post, account))) { return; }
        using var own = AsPostsModule();
        await OfferTo(account, CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<string> Publish(PostDraft draft, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Text);
        var author = RequireOwnSide().Account;
        await EnsureProfileImported().ConfigureAwait(true);

        var listed = NormalizeListedAccounts(draft.AudienceAccounts);
        var audience = Frozen(draft.Audience);
        var sequence = State.NextSequence + 1;
        var postId = string.IsNullOrWhiteSpace(draft.Id) ? Guid.NewGuid().ToString("N") : draft.Id.Trim();
        var replaced = State.Posts.FirstOrDefault(existing => string.Equals(existing.Id, postId, StringComparison.Ordinal));
        var post = BuildPost(draft, postId, author, listed, audience, sequence, replaced);

        await Store(State with { Posts = [.. State.Posts.Where(existing => !ReferenceEquals(existing, replaced)), post], NextSequence = sequence }).ConfigureAwait(true);
        await HearTheRoster().ConfigureAwait(true);
        await OfferAdmittedAsync(audience, listed, author, ct).ConfigureAwait(true);
        return postId;
    }

    public async Task<PostPage> Since(long cursor = 0, CancellationToken ct = default)
    {
        var reader = await WhoAsks().ConfigureAwait(true);
        await EnsureProfileImported().ConfigureAwait(true);
        var visible = State.Posts
            .Where(p => p.Sequence > cursor && Sees(reader, p))
            .OrderBy(static p => p.Sequence)
            .ToArray();

        var nextCursor = visible.Length > 0 ? visible[^1].Sequence : cursor;
        return new PostPage(visible, nextCursor);
    }

    public async Task React(string postId, string reaction, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(postId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reaction);

        var reader = await WhoAsks().ConfigureAwait(true);
        await EnsureProfileImported().ConfigureAwait(true);
        var index = FindVisiblePost(reader, postId);
        var post = State.Posts[index];

        var kind = reaction.Trim();
        var updatedReactions = post.Reactions
            .Where(r => !(string.Equals(r.Account, reader.Account, StringComparison.Ordinal)
                && string.Equals(r.Kind, kind, StringComparison.Ordinal)))
            .Append(new PostReaction(reader.Account, kind, Context.Time.GetUtcNow()))
            .ToArray();

        var updatedPosts = State.Posts.ToArray();
        updatedPosts[index] = post with { Reactions = updatedReactions };
        await Store(State with { Posts = updatedPosts }).ConfigureAwait(true);
    }

    public async Task<string> Comment(string postId, string text, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(postId);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var reader = await WhoAsks().ConfigureAwait(true);
        await EnsureProfileImported().ConfigureAwait(true);
        var index = FindVisiblePost(reader, postId);
        var post = State.Posts[index];

        var commentId = Guid.NewGuid().ToString("N");
        var comment = new PostComment(commentId, reader.Account, text.Trim(), Context.Time.GetUtcNow());

        var updatedPosts = State.Posts.ToArray();
        updatedPosts[index] = post with { Comments = [.. post.Comments, comment] };
        await Store(State with { Posts = updatedPosts }).ConfigureAwait(true);
        return commentId;
    }
}
