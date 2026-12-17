using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Runtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.Apps.Spaces;

internal sealed record CreateSpaceRequest(string Title, string? SpaceId = null, string? Icon = null, string? AccentHex = null);
internal sealed record ConfigureSpaceRequest(string Title, string? Icon = null, string? AccentHex = null);
internal sealed record UpsertCategoryRequest(string Title, string? CategoryId = null, int? Order = null);
internal sealed record CreateChannelRequest(string Name, SpaceChannelKind Kind, string? CategoryId = null, string? Topic = null);
internal sealed record UpsertSpaceMemberRequest(string Account, string DisplayName, SpaceRole Role = SpaceRole.Member, bool IsAgent = false);
internal sealed record CreateInviteRequest(SpaceRole GrantedRole = SpaceRole.Member, int? TtlSeconds = null);
internal sealed record InviteUriResponse(string InviteUri);
internal sealed record RedeemSpaceInviteRequest(string InviteUri, string? DisplayName = null);
internal sealed record CrystallizeSkillRequest(string ChannelId, string Title, string? Summary = null);
internal sealed record PublishFeedPostRequest(string Text, string? Title = null, string[]? AudienceAccounts = null);
internal sealed record ReactFeedPostRequest(string Reaction);
internal sealed record CommentFeedPostRequest(string Text);
internal sealed record IdResponse(string Id);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CreateSpaceRequest))]
[JsonSerializable(typeof(ConfigureSpaceRequest))]
[JsonSerializable(typeof(UpsertCategoryRequest))]
[JsonSerializable(typeof(CreateChannelRequest))]
[JsonSerializable(typeof(UpsertSpaceMemberRequest))]
[JsonSerializable(typeof(CreateInviteRequest))]
[JsonSerializable(typeof(InviteUriResponse))]
[JsonSerializable(typeof(RedeemSpaceInviteRequest))]
[JsonSerializable(typeof(CrystallizeSkillRequest))]
[JsonSerializable(typeof(PublishFeedPostRequest))]
[JsonSerializable(typeof(ReactFeedPostRequest))]
[JsonSerializable(typeof(CommentFeedPostRequest))]
[JsonSerializable(typeof(IdResponse))]
[JsonSerializable(typeof(PostPage))]
[JsonSerializable(typeof(SocialPost))]
[JsonSerializable(typeof(SocialPost[]))]
internal sealed partial class SpaceHttpJsonContext : JsonSerializerContext;

/// <summary>
/// Authenticated brain-scoped HTTP routes (<c>/brains/{brain}/spaces/*</c>) complementary to
/// direct <c>callNeuron</c> gRPC-Web RPCs on <c>spaces</c>, <c>spaces.directory</c>, and <c>social.posts</c>.
/// </summary>
internal static class SpaceEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = BrainRouteGroups.Brain(endpoints, "/spaces").AddEndpointFilter(ModuleRouteGuard.Guard);

        group.MapGet("", (INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            var list = await Directory(brain).ListSpaces(ct).ConfigureAwait(false);
            return Results.Json(list, ChatWorkspaceJsonContext.Default.SpaceSummaryDtoArray);
        }));

        group.MapPost("", (CreateSpaceRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var created = await Directory(brain).CreateSpace(body.Title, body.SpaceId, body.Icon, body.AccentHex, ct).ConfigureAwait(false);
            return Results.Json(created, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapPost("/join", (RedeemSpaceInviteRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var joined = await Directory(brain).JoinByInvite(body.InviteUri, body.DisplayName, ct).ConfigureAwait(false);
            return Results.Json(joined, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapGet("/{spaceId}", (string spaceId, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            var snap = await Space(brain, spaceId).GetSnapshot(ct).ConfigureAwait(false);
            return Results.Json(snap, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapPut("/{spaceId}", (string spaceId, ConfigureSpaceRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var snap = await Space(brain, spaceId).ConfigureSpace(body.Title, body.Icon, body.AccentHex, ct).ConfigureAwait(false);
            return Results.Json(snap, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapPost("/{spaceId}/categories", (string spaceId, UpsertCategoryRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var cat = await Space(brain, spaceId).UpsertCategory(body.Title, body.CategoryId, body.Order, ct).ConfigureAwait(false);
            return Results.Json(cat, ChatWorkspaceJsonContext.Default.SpaceCategoryDto);
        }));

        group.MapPost("/{spaceId}/channels", (string spaceId, CreateChannelRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var ch = await Space(brain, spaceId).CreateChannel(body.Name, body.Kind, body.CategoryId, body.Topic, ct).ConfigureAwait(false);
            return Results.Json(ch, ChatWorkspaceJsonContext.Default.SpaceChannelDto);
        }));

        group.MapDelete("/{spaceId}/channels/{channelId}", (string spaceId, string channelId, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            await Space(brain, spaceId).DeleteChannel(channelId, ct).ConfigureAwait(false);
            return Results.NoContent();
        }));

        group.MapPost("/{spaceId}/members", (string spaceId, UpsertSpaceMemberRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var member = await Space(brain, spaceId).UpsertMember(new AccountId(body.Account), body.DisplayName, body.Role, body.IsAgent, ct).ConfigureAwait(false);
            return Results.Json(member, ChatWorkspaceJsonContext.Default.SpaceMemberDto);
        }));

        group.MapDelete("/{spaceId}/members/{account}", (string spaceId, string account, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            await Space(brain, spaceId).RemoveMember(new AccountId(account), ct).ConfigureAwait(false);
            return Results.NoContent();
        }));

        group.MapPost("/{spaceId}/invites", (string spaceId, CreateInviteRequest? body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            var ttl = body?.TtlSeconds is { } s && s > 0 ? TimeSpan.FromSeconds(s) : (TimeSpan?)null;
            var uri = await Space(brain, spaceId).CreateInviteUri(body?.GrantedRole ?? SpaceRole.Member, ttl, ct).ConfigureAwait(false);
            return Results.Json(new InviteUriResponse(uri), SpaceHttpJsonContext.Default.InviteUriResponse);
        }));

        group.MapPost("/{spaceId}/crystallize", (string spaceId, CrystallizeSkillRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var skill = await Space(brain, spaceId).CrystallizeThreadSkill(body.ChannelId, body.Title, body.Summary, ct).ConfigureAwait(false);
            return Results.Json(skill, ChatWorkspaceJsonContext.Default.CrystallizedThreadSkillDto);
        }));

        group.MapGet("/{spaceId}/feeds/{channelId}", (string spaceId, string channelId, [FromQuery] long cursor, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            var page = await posts.Since(cursor, ct).ConfigureAwait(false);
            return Results.Json(page, SpaceHttpJsonContext.Default.PostPage);
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}", (string spaceId, string channelId, PublishFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            var id = await posts.Publish(new PostDraft(body.Text, body.AudienceAccounts ?? [], Title: body.Title, Audience: new Audience.Friends()), ct).ConfigureAwait(false);
            return Results.Json(new IdResponse(id), SpaceHttpJsonContext.Default.IdResponse);
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}/{postId}/react", (string spaceId, string channelId, string postId, ReactFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            await posts.React(postId, body.Reaction, ct).ConfigureAwait(false);
            return Results.NoContent();
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}/{postId}/comments", (string spaceId, string channelId, string postId, CommentFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => AppsEndpoints.Respond(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            var commentId = await posts.Comment(postId, body.Text, ct).ConfigureAwait(false);
            return Results.Json(new IdResponse(commentId), SpaceHttpJsonContext.Default.IdResponse);
        }));
    }

    private static BrainId CurrentBrain() => new(BrainScope.CurrentId());

    private static ISpaceDirectory Directory(INeuronProxies brain)
        => brain.Get<ISpaceDirectory>(new NeuronId(CurrentBrain(), ISpaceDirectory.TypeName, ISpaceDirectory.DefaultKey));

    private static ISpace Space(INeuronProxies brain, string spaceId)
        => brain.Get<ISpace>(new NeuronId(CurrentBrain(), ISpace.TypeName, SpaceAggregate.Slugify(spaceId, ISpace.DefaultKey)));

    private static async Task<IPosts> ResolveFeedPostsAsync(INeuronProxies brain, string spaceId, string channelId, CancellationToken ct)
    {
        var snap = await Space(brain, spaceId).GetSnapshot(ct).ConfigureAwait(false);
        var channel = snap.Channels.FirstOrDefault(c =>
            string.Equals(c.ChannelId, channelId.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Channel '{channelId}' was not found in Space '{spaceId}'.");
        if (channel.Kind != SpaceChannelKind.Feed)
        {
            throw new InvalidOperationException($"Channel '{channelId}' is '{channel.Kind}', not a Feed channel.");
        }

        return brain.Get<IPosts>(new NeuronId(CurrentBrain(), "social.posts", SpaceAggregate.PostsNeuronKeyOf(channel)));
    }
}
