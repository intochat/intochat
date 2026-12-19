using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps.Social;

internal sealed partial record PostsState(SocialPost[] Posts, long NextSequence, bool ProfileImported = false)
{
    public PostsState() : this([], 0) { }
}

internal static partial class PostAudience
{
    public static bool Admits(SocialPost post, string friend) => post.Audience switch
    {
        null => (post.AudienceAccounts ?? []).Any(account => string.Equals(account, friend, StringComparison.Ordinal)),
        Audience.Public or Audience.Friends => true,
        Audience.Only only => (only.Accounts ?? []).Any(account => string.Equals(account.Value, friend, StringComparison.Ordinal)),
        _ => false,
    };
}
