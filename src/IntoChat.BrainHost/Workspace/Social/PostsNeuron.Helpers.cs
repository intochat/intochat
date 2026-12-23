using DigitalBrain;
using IntoChat.Access;
using IntoChat.Components;
using IntoChat.Operations;
using IntoChat.Capabilities.Identity;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps.Social;

internal sealed partial class PostsNeuron
{
    private SocialPost BuildPost(
        PostDraft draft, string postId, string author, string[] listed,
        Audience? audience, long sequence, SocialPost? replaced) => new(
        postId,
        author,
        draft.Text.Trim(),
        listed,
        replaced?.Reactions ?? [],
        replaced?.Comments ?? [],
        sequence,
        draft.CreatedAt ?? replaced?.CreatedAt ?? Context.Time.GetUtcNow(),
        SanitizeSharedApp(draft.SharedApp),
        string.IsNullOrWhiteSpace(draft.Title) ? null : draft.Title.Trim(),
        audience,
        draft.EmbeddedApps is { Length: > 0 } embedded ? [.. embedded] : null,
        string.IsNullOrWhiteSpace(draft.ForkedFrom) ? null : draft.ForkedFrom.Trim(),
        string.IsNullOrWhiteSpace(draft.TemplateSource) ? null : draft.TemplateSource);

    private static string[] NormalizeListedAccounts(string[]? accounts) => (accounts ?? [])
        .Where(static a => !string.IsNullOrWhiteSpace(a))
        .Select(static a => a.Trim())
        .Distinct(StringComparer.Ordinal)
        .ToArray();

    private async Task OfferAdmittedAsync(Audience? audience, string[] listed, string author, CancellationToken ct)
    {
        IEnumerable<string> admitted = audience switch
        {
            Audience.Only only => listed.Concat(only.Accounts.Select(static a => a.Value)),
            Audience.Public or Audience.Friends => listed.Concat((await FriendsNow().ConfigureAwait(true)).Select(static friend => friend.Account.Value)),
            _ => listed,
        };
        foreach (var account in admitted.Distinct(StringComparer.Ordinal).ToArray())
        {
            if (!string.Equals(account, author, StringComparison.Ordinal)) { await OfferTo(account, ct).ConfigureAwait(true); }
        }
    }

    private Task EnsureProfileImported()
    {
        if (State.ProfileImported) { return Task.CompletedTask; }
        return _import is { IsCompleted: false } running ? running : _import = ImportProfilePosts();
    }

    private async Task ImportProfilePosts()
    {
        var imported = await ReadProfilePostsAsync().ConfigureAwait(true);
        if (imported is null || State.ProfileImported) { return; }
        var (kept, author) = imported.Value;
        var copied = ProfilePosts.NotYetHeld(kept, State.Posts, author, State.NextSequence);
        await Store(new PostsState([.. State.Posts, .. copied], State.NextSequence + copied.Length, ProfileImported: true)).ConfigureAwait(true);
        if (kept.Length > 0) { LogProfilePostsCopied(logger, copied.Length, kept.Length, Id.Brain.Value); }
    }

    private async Task<(ProfilePostItem[] Kept, string Author)?> ReadProfilePostsAsync()
    {
        try
        {
            using var own = AsPostsModule();
            if (services?.GetService(typeof(INeuronProxies)) is not INeuronProxies proxies) { return null; }
            var kept = (await proxies.Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile")).Read().ConfigureAwait(true)).Posts ?? [];
            var owner = services.GetService(typeof(IBrainOwners)) is IBrainOwners owners
                ? await owners.OwnerAccount(Id.Brain).ConfigureAwait(true)
                : null;
            return (kept, string.IsNullOrEmpty(owner) ? Id.Brain.Value : owner);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("posts.profile-import", error).ConfigureAwait(true);
            return null;
        }
    }

    private static bool Sees(Reader reader, SocialPost post) => reader.OwnSide || PostAudience.Admits(post, reader.Account);

    private async Task<Reader> WhoAsks()
    {
        var caller = RequireCaller();
        if (IsSameBrainCaller()) { return new(caller.For?.Account ?? Id.Brain.Value, OwnSide: true); }
        var account = caller.For?.Account;
        if (string.IsNullOrEmpty(account) || !await IsFriendAsync(new AccountId(account)).ConfigureAwait(true)) { throw Refused(); }
        return new(account, OwnSide: false);
    }

    private async Task<bool> IsFriendAsync(AccountId account)
    {
        if (services?.GetService(typeof(IFriendCheck)) is not IFriendCheck roster) { return false; }
        var edge = services.GetService(typeof(CallerAuthority)) as CallerAuthority;
        using var module = edge?.Enter(edge.Module("social.posts", Id.Brain));
        return await roster.IsFriend(Id.Brain, account.Value).ConfigureAwait(true);
    }

    private Reader RequireOwnSide()
    {
        var caller = RequireSameBrain(() => new UnauthorizedAccessException($"Only brain '{Id.Brain.Value}' may publish posts."));
        return new(caller.For?.Account ?? Id.Brain.Value, OwnSide: true);
    }

    private UnauthorizedAccessException Refused()
        => new($"offer.none: the posts of '{Id.Brain.Value}' are for its owner and the owner's friends.");

    private int FindVisiblePost(Reader reader, string postId)
    {
        for (var i = 0; i < State.Posts.Length; i++)
        {
            if (string.Equals(State.Posts[i].Id, postId, StringComparison.Ordinal) && Sees(reader, State.Posts[i])) { return i; }
        }
        throw new KeyNotFoundException($"Post '{postId}' was not found.");
    }

    private async Task OfferTo(string account, CancellationToken ct)
    {
        if (services?.GetService(typeof(IResourceGrantStore)) is not IResourceGrantStore grants) { return; }
        try
        {
            await grants.GrantAsync(new ResourceGrant(Id.Brain, Id, new AccountId(account), AccessRole.Editor, Context.Time.GetUtcNow()), ct).ConfigureAwait(true);
        }
        catch (UnauthorizedAccessException refused) { await Faulted("posts.offer", refused).ConfigureAwait(true); }
    }

    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new OperationFaulted(operation, "posts.roster", Retryable: true, detail)).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        { Warn_publishing_fault(logger, publishError, operation); }
    }

    private async Task<Friend[]> FriendsNow()
    {
        if (services?.GetService(typeof(INeuronProxies)) is not INeuronProxies proxies) { return []; }
        using var own = AsPostsModule();
        return await proxies.Get<IFriends>(FriendsDefaults.Id(Id.Brain.Value)).List().ConfigureAwait(true);
    }

    private IDisposable? AsPostsModule()
    {
        var edge = services?.GetService(typeof(CallerAuthority)) as CallerAuthority;
        return edge?.Enter(edge.Module(PostsType, Id.Brain));
    }

    private static Audience? Frozen(Audience? audience) => audience is Audience.Only only
        ? new Audience.Only([.. (only.Accounts ?? []).Where(static a => !string.IsNullOrWhiteSpace(a.Value)).Select(static a => new AccountId(a.Value.Trim())).Distinct()])
        : audience;

    private static AppDefinitionShare? SanitizeSharedApp(AppDefinitionShare? share)
    {
        if (share is null) { return null; }
        ArgumentException.ThrowIfNullOrWhiteSpace(share.AppId);
        ArgumentException.ThrowIfNullOrWhiteSpace(share.Title);
        var files = (share.Files ?? [])
            .Where(static f => f is not null && !string.IsNullOrWhiteSpace(f.Path))
            .Select(static f => new SharedSourceFile(f.Path.Trim(), f.Content ?? string.Empty))
            .ToArray();
        return new AppDefinitionShare(share.AppId.Trim(), share.Title.Trim(), files);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Copied {Copied} of {Kept} profile posts of {Brain} into its post store; a post with no id, or with an id the store already held, is not copied.")]
    private static partial void LogProfilePostsCopied(ILogger logger, int copied, int kept, string brain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
}
