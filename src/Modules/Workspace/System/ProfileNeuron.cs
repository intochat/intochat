using DigitalBrain.Components;
using DigitalBrain.Log;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("os.profile")]
public sealed class ProfileNeuron(ILogger<ProfileNeuron>? logger = null, Orleans.IGrainFactory? grains = null) : DigitalBrain.Neurons.Neuron<ProfileState>, IProfile
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ProfileNeuron>.Instance;
    public Task<ProfileState> Read() => Task.FromResult(State);

    public Task<ProfileState> SetBio(string handle, string bio, string[] pinnedApps)
        => UpdateProfile(handle, State.DisplayName, bio, pinnedApps, State.AvatarUrl);

    public async Task<ProfileState> UpdateProfile(string handle, string displayName, string bio, string[] pinnedApps, string avatarUrl = "")
    {
        ArgumentNullException.ThrowIfNull(pinnedApps);
        var normalizedHandle = string.IsNullOrWhiteSpace(handle) ? State.Handle : handle.Trim().TrimStart('@');
        var normalizedDisplayName = string.IsNullOrWhiteSpace(displayName)
            ? (string.IsNullOrWhiteSpace(State.DisplayName) ? normalizedHandle : State.DisplayName)
            : displayName.Trim();
        var previousHandle = State.Handle;
        // Claim before saving: a handle saved in this profile is one this brain owns, so the public
        // page and the directory cannot disagree about who @handle belongs to.
        await ClaimHandleAsync(previousHandle, normalizedHandle);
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
        await TryPublishPublicProfileAsync(next);
        return next;
    }

    private async Task TryPublishPublicProfileAsync(ProfileState profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Handle) || string.IsNullOrWhiteSpace(Id.Brain.Value))
        {
            return;
        }
        if (grains is null)
        {
            return;
        }

        var normalized = IHandleDirectory.Normalize(profile.Handle);
        if (!IHandleDirectory.IsValid(normalized))
        {
            return;
        }

        try
        {
            var marketplace = grains.GetGrain<IMarketplace>(IMarketplace.Key);
            await marketplace.UpsertPublicProfile(new PublicProfileMetadata(
                Handle: normalized,
                BrainId: Id.Brain.Value,
                DisplayName: string.IsNullOrWhiteSpace(profile.DisplayName) ? normalized : profile.DisplayName,
                Bio: profile.Bio ?? string.Empty,
                AvatarUrl: profile.AvatarUrl ?? string.Empty,
                PublishedExperiences: []));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Skipping optional public profile sync for handle '{Handle}'.", normalized);
        }
    }

    private async Task ClaimHandleAsync(string previousHandle, string nextHandle)
    {
        if (string.IsNullOrWhiteSpace(nextHandle) || string.IsNullOrWhiteSpace(Id.Brain.Value))
        {
            return;
        }
        if (Context.ClassOf(IHandleDirectory.TypeName) is null)
        {
            return;
        }

        var normalized = IHandleDirectory.Normalize(nextHandle);
        if (!IHandleDirectory.IsValid(normalized))
        {
            return;
        }

        if (!await HandleOf(normalized).Claim(Id.Brain.Value))
        {
            throw new InvalidOperationException(
                $"@{normalized} is already taken. Choose another handle; this profile was not saved.");
        }

        if (!string.IsNullOrWhiteSpace(previousHandle))
        {
            var prevNormalized = IHandleDirectory.Normalize(previousHandle);
            if (!string.Equals(prevNormalized, normalized, StringComparison.Ordinal) && IHandleDirectory.IsValid(prevNormalized))
            {
                await HandleOf(prevNormalized).Release(Id.Brain.Value);
            }
        }
    }

    private IHandleDirectory HandleOf(string normalizedHandle)
    {
        var handleId = IHandleDirectory.IdOf(normalizedHandle);
        return Brain.Get<IHandleDirectory>(handleId);
    }

    // Retired. Posts live in the post store (IPosts, "social.posts"), which copied what this profile kept; a post written
    // here after that copy would be seen by nothing. So these store nothing and say where to publish.
    public Task<ProfileState> PublishPost(string id, string content, Audience? audience = null) => throw PostsMoved();

    public Task<ProfileState> PublishAppPost(ProfilePostItem post) => throw PostsMoved();

    public Task<ProfileState> ForkPost(string postId, string newPostId, string? remixTitle = null) => throw PostsMoved();

    private static InvalidOperationException PostsMoved()
        => new("The profile no longer keeps posts and stored nothing: publish through the post store (IPosts.Publish on 'social.posts').");
}
