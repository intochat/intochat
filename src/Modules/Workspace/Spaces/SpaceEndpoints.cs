using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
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

internal static class SpaceEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = BrainRouteGroups.Brain(endpoints, "/spaces").AddEndpointFilter(ModuleRouteGuard.Guard);
        MapSpaceRoutes(group);
        MapChannelAndMemberRoutes(group);
        MapFeedRoutes(group);
    }

    private static void MapSpaceRoutes(RouteGroupBuilder group)
    {
        group.MapGet("", (INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
            EndpointErrorResults.Json(await Directory(brain).ListSpaces(ct).ConfigureAwait(false), ChatWorkspaceJsonContext.Default.SpaceSummaryDtoArray)));

        group.MapPost("", (CreateSpaceRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var created = await Directory(brain).CreateSpace(body.Title, body.SpaceId, body.Icon, body.AccentHex, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(created, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapPost("/join", (RedeemSpaceInviteRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var joined = await Directory(brain).JoinByInvite(body.InviteUri, body.DisplayName, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(joined, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));

        group.MapGet("/{spaceId}", (string spaceId, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
            EndpointErrorResults.Json(await Space(brain, spaceId).GetSnapshot(ct).ConfigureAwait(false), ChatWorkspaceJsonContext.Default.SpaceSnapshotDto)));

        group.MapPut("/{spaceId}", (string spaceId, ConfigureSpaceRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var snap = await Space(brain, spaceId).ConfigureSpace(body.Title, body.Icon, body.AccentHex, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(snap, ChatWorkspaceJsonContext.Default.SpaceSnapshotDto);
        }));
    }

    private static void MapChannelAndMemberRoutes(RouteGroupBuilder group)
    {
        group.MapPost("/{spaceId}/categories", (string spaceId, UpsertCategoryRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var cat = await Space(brain, spaceId).UpsertCategory(body.Title, body.CategoryId, body.Order, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(cat, ChatWorkspaceJsonContext.Default.SpaceCategoryDto);
        }));

        group.MapPost("/{spaceId}/channels", (string spaceId, CreateChannelRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var ch = await Space(brain, spaceId).CreateChannel(body.Name, body.Kind, body.CategoryId, body.Topic, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(ch, ChatWorkspaceJsonContext.Default.SpaceChannelDto);
        }));

        group.MapDelete("/{spaceId}/channels/{channelId}", (string spaceId, string channelId, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            await Space(brain, spaceId).DeleteChannel(channelId, ct).ConfigureAwait(false);
            return TypedResults.NoContent();
        }));

        group.MapPost("/{spaceId}/members", (string spaceId, UpsertSpaceMemberRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var member = await Space(brain, spaceId).UpsertMember(new AccountId(body.Account), body.DisplayName, body.Role, body.IsAgent, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(member, ChatWorkspaceJsonContext.Default.SpaceMemberDto);
        }));

        group.MapDelete("/{spaceId}/members/{account}", (string spaceId, string account, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            await Space(brain, spaceId).RemoveMember(new AccountId(account), ct).ConfigureAwait(false);
            return TypedResults.NoContent();
        }));

        group.MapPost("/{spaceId}/invites", (string spaceId, CreateInviteRequest? body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            var ttl = body?.TtlSeconds is { } s && s > 0 ? TimeSpan.FromSeconds(s) : (TimeSpan?)null;
            var uri = await Space(brain, spaceId).CreateInviteUri(body?.GrantedRole ?? SpaceRole.Member, ttl, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(new InviteUriResponse(uri), WorkspaceJsonContext.Default.InviteUriResponse);
        }));

        group.MapPost("/{spaceId}/crystallize", (string spaceId, CrystallizeSkillRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var skill = await Space(brain, spaceId).CrystallizeThreadSkill(body.ChannelId, body.Title, body.Summary, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(skill, ChatWorkspaceJsonContext.Default.CrystallizedThreadSkillDto);
        }));
    }

    private static void MapFeedRoutes(RouteGroupBuilder group)
    {
        group.MapGet("/{spaceId}/feeds/{channelId}", (string spaceId, string channelId, [FromQuery] long cursor, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(await posts.Since(cursor, ct).ConfigureAwait(false), WorkspaceJsonContext.Default.PostPage);
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}", (string spaceId, string channelId, PublishFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            var id = await posts.Publish(new PostDraft(body.Text, body.AudienceAccounts ?? [], Title: body.Title, Audience: new Audience.Friends()), ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(new IdResponse(id), WorkspaceJsonContext.Default.IdResponse);
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}/{postId}/react", (string spaceId, string channelId, string postId, ReactFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            await posts.React(postId, body.Reaction, ct).ConfigureAwait(false);
            return TypedResults.NoContent();
        }));

        group.MapPost("/{spaceId}/feeds/{channelId}/{postId}/comments", (string spaceId, string channelId, string postId, CommentFeedPostRequest body, INeuronProxies brain, CancellationToken ct) => EndpointErrorResults.RespondAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(body);
            var posts = await ResolveFeedPostsAsync(brain, spaceId, channelId, ct).ConfigureAwait(false);
            var commentId = await posts.Comment(postId, body.Text, ct).ConfigureAwait(false);
            return EndpointErrorResults.Json(new IdResponse(commentId), WorkspaceJsonContext.Default.IdResponse);
        }));
    }

    private static BrainId CurrentBrain() => new(BrainScope.CurrentId());
    private static ISpaceDirectory Directory(INeuronProxies brain) => brain.Get<ISpaceDirectory>(new NeuronId(CurrentBrain(), ISpaceDirectory.TypeName, ISpaceDirectory.DefaultKey));
    private static ISpace Space(INeuronProxies brain, string spaceId) => brain.Get<ISpace>(new NeuronId(CurrentBrain(), ISpace.TypeName, SpaceAggregate.Slugify(spaceId, ISpace.DefaultKey)));

    private static async Task<IPosts> ResolveFeedPostsAsync(INeuronProxies brain, string spaceId, string channelId, CancellationToken ct)
    {
        var snap = await Space(brain, spaceId).GetSnapshot(ct).ConfigureAwait(false);
        var channel = snap.Channels.FirstOrDefault(c => string.Equals(c.ChannelId, channelId.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Channel '{channelId}' was not found in Space '{spaceId}'.");
        if (channel.Kind != SpaceChannelKind.Feed) { throw new InvalidOperationException($"Channel '{channelId}' is '{channel.Kind}', not a Feed channel."); }
        return brain.Get<IPosts>(new NeuronId(CurrentBrain(), "social.posts", SpaceAggregate.PostsNeuronKeyOf(channel)));
    }
}
