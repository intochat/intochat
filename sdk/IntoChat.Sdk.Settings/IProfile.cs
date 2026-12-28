using Orleans.Concurrency;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using Orleans;

namespace IntoChat.Sdk.Settings;

[GenerateSerializer, Alias("os.profile.embedded-app")]
public sealed record PostEmbeddedApp(
    [property: Id(0)] string Slot,
    [property: Id(1)] string AppId,
    [property: Id(2)] string Title,
    [property: Id(3)] string TargetNeuronUri);

[GenerateSerializer, Alias("os.profile.post-item")]
public sealed record ProfilePostItem(
    [property: Id(0)] string Id,
    [property: Id(1)] string Content,
    [property: Id(2)] DateTimeOffset CreatedAt,
    [property: Id(3)] string Circle,
    [property: Id(4)] string Title = "",
    [property: Id(5)] string TemplateAppId = "friends.post-template",
    [property: Id(6)] string TemplateSource = "",
    [property: Id(7)] PostEmbeddedApp[]? EmbeddedApps = null,
    [property: Id(8)] string? ForkedFrom = null,
    [property: Id(9)] IReadOnlyDictionary<string, string>? UnitFiles = null,
    [property: Id(10)] string AuthorBrainId = "");

[GenerateSerializer, Alias("os.profile.state")]
public sealed record ProfileState(
    [property: Id(0)] string Handle,
    [property: Id(1)] string Bio,
    [property: Id(2)] string[] PinnedApps,
    [property: Id(3)] ProfilePostItem[] Posts,
    [property: Id(4)] string DisplayName = "",
    [property: Id(5)] string AvatarUrl = "",
    [property: Id(6)] string[]? SharedApps = null)
{
    public ProfileState() : this("user", "", [], [], "User", "", []) { }
}

[GenerateSerializer, Alias("os.profile.changed")]
[IntoChat.Signal("os.profile.changed")]
public sealed record ProfileChanged(
    [property: Id(0)] string Handle,
    [property: Id(1)] int PostCount) : DigitalBrain.Signal;

[NeuronAlias("os.profile"), DefaultNeuronType("os.profile")]
public interface IProfile : IGrainWithStringKey
{
    [ReadOnly]
    Task<ProfileState> Read();

    Task<ProfileState> SetBio(string handle, string bio, string[] pinnedApps);

    Task<ProfileState> UpdateProfile(string handle, string displayName, string bio, string[] pinnedApps, string avatarUrl = "");
}
