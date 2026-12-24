namespace IntoChat.Modules.Apps.Social;

internal sealed partial record PostsState(SocialPost[] Posts, long NextSequence)
{
    public PostsState() : this([], 0) { }
}
