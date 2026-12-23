using IntoChat.Identity;

namespace IntoChat.Modules.Apps;

[IntoChat.Neurons.Neuron("os.profile")]
public sealed class ProfileNeuron : IntoChat.Neurons.Neuron<ProfileState>, IProfile
{
    public Task<ProfileState> Read() => Task.FromResult(State);

    public Task<ProfileState> SetBio(string handle, string bio, string[] pinnedApps)
        => UpdateProfile(handle, State.DisplayName, bio, pinnedApps, State.AvatarUrl);

    public async Task<ProfileState> UpdateProfile(string handle, string displayName, string bio, string[] pinnedApps, string avatarUrl = "")
    {
        ArgumentNullException.ThrowIfNull(pinnedApps);
        var normalizedHandle = string.IsNullOrWhiteSpace(handle) ? State.Handle : Handle.Normalize(handle);
        var normalizedDisplayName = string.IsNullOrWhiteSpace(displayName)
            ? (string.IsNullOrWhiteSpace(State.DisplayName) ? normalizedHandle : State.DisplayName)
            : displayName.Trim();
        var next = State with
        {
            Handle = normalizedHandle,
            DisplayName = normalizedDisplayName,
            Bio = bio ?? "",
            AvatarUrl = avatarUrl ?? "",
            PinnedApps = [.. pinnedApps],
            SharedApps = State.SharedApps ?? [],
        };
        await Save(next, new ProfileChanged(next.Handle, next.Posts.Length));
        return next;
    }

    public Task<ProfileState> PublishPost(string id, string content, Audience? audience = null) => throw PostsMoved();
    public Task<ProfileState> PublishAppPost(ProfilePostItem post) => throw PostsMoved();
    public Task<ProfileState> ForkPost(string postId, string newPostId, string? remixTitle = null) => throw PostsMoved();

    private static InvalidOperationException PostsMoved()
        => new("The profile no longer keeps posts and stored nothing: publish through the post store (IPosts.Publish on 'social.posts').");
}
