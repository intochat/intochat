using IntoChat.Software.Settings.Contracts;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Settings;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Neurons;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Notifications;

internal sealed record NotificationListResponse(NotificationItem[] Items, int UnreadCount);

internal static class NotificationsEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/notifications").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapGet("", async (INeuronProxies brain, CancellationToken ct, int limit = 50, bool unreadOnly = false) =>
        {
            var inbox = Inbox(brain);
            var listTask = inbox.ListAsync(limit, unreadOnly, ct);
            var countTask = inbox.UnreadCountAsync(ct);
            await Task.WhenAll(listTask, countTask).ConfigureAwait(false);
            return Results.Ok(new NotificationListResponse(listTask.Result, countTask.Result));
        });
        group.MapPost("", async (NotificationRequest request, INeuronProxies brain, CancellationToken ct) => Results.Ok(await Inbox(brain).SendAsync(request, ct).ConfigureAwait(false)));
        group.MapPost("/{id}/read", async (string id, INeuronProxies brain, CancellationToken ct) => { await Inbox(brain).MarkReadAsync(id, ct).ConfigureAwait(false); return Results.NoContent(); });
        group.MapPost("/read-all", async (INeuronProxies brain, CancellationToken ct) => { await Inbox(brain).MarkAllReadAsync(ct).ConfigureAwait(false); return Results.NoContent(); });
        group.MapPost("/clear", async (INeuronProxies brain, CancellationToken ct) => { await Inbox(brain).ClearAsync(ct).ConfigureAwait(false); return Results.NoContent(); });
        group.MapDelete("", async (INeuronProxies brain, CancellationToken ct) => { await Inbox(brain).ClearAsync(ct).ConfigureAwait(false); return Results.NoContent(); });
    }

    private static INotificationsInbox Inbox(INeuronProxies brain)
        => brain.Get<INotificationsInbox>(INotificationsInbox.Key(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()));
}

[GrainType(INotificationsInbox.TypeName)]
internal sealed class NotificationsInbox(
    [PersistentState("notifications", "brain-state")] IPersistentState<NotificationsState> state,
    IOptions<NotificationsOptions>? options = null)
    : Neuron<NotificationsState>(state), INotificationsInbox
{
    private const int DefaultMaxItems = 200;

    public async Task<NotificationReceipt> SendAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        var dedupeKey = string.IsNullOrWhiteSpace(request.DedupeKey) ? null : request.DedupeKey.Trim();
        if (dedupeKey is not null && Array.Find(State.Items, e => string.Equals(e.DedupeKey, dedupeKey, StringComparison.Ordinal)) is { } existing)
        {
            return new NotificationReceipt(existing.Item.Id, Deduplicated: true, existing.Item.CreatedUtc);
        }

        var now = Clock.GetUtcNow();
        var item = BuildItem(request, now);
        var maxItems = Math.Max(1, options?.Value.MaxItems ?? DefaultMaxItems);
        StoredNotification[] nextItems = [new StoredNotification { Item = item, DedupeKey = dedupeKey }, .. State.Items];
        if (nextItems.Length > maxItems) { nextItems = nextItems[..maxItems]; }
        await Save(new NotificationsState { Items = nextItems }, new NotificationSent(item.Id, item.SourceApp, item.Title, request.Priority, now)).ConfigureAwait(true);
        return new NotificationReceipt(item.Id, Deduplicated: false, now);
    }

    private NotificationItem BuildItem(NotificationRequest request, DateTimeOffset now) => new(
        Id: Guid.NewGuid().ToString("N"),
        BrainId: Id.Brain.Value,
        SourceApp: ResolveSourceApp(),
        Title: request.Title.Trim(),
        Body: (request.Body ?? string.Empty).Trim(),
        Priority: request.Priority,
        Category: string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
        ActionUrl: string.IsNullOrWhiteSpace(request.ActionUrl) ? null : request.ActionUrl.Trim(),
        Read: false,
        CreatedUtc: now,
        ReadUtc: null);

    public Task<NotificationReceipt> NotifyAsync(
        string title, string body, NotificationPriority priority = NotificationPriority.Normal, CancellationToken cancellationToken = default)
        => SendAsync(new NotificationRequest(title, body, priority), cancellationToken);

    public Task<NotificationItem[]> ListAsync(int limit = 50, bool unreadOnly = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (limit <= 0 || State.Items.Length == 0) { return Task.FromResult<NotificationItem[]>([]); }
        var query = unreadOnly ? State.Items.Where(static e => !e.Item.Read) : State.Items;
        return Task.FromResult(query.Take(limit).Select(static e => e.Item).ToArray());
    }

    public async Task MarkReadAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(notificationId);
        var index = Array.FindIndex(State.Items, e => string.Equals(e.Item.Id, notificationId, StringComparison.Ordinal));
        if (index < 0 || State.Items[index].Item.Read) { return; }
        var now = Clock.GetUtcNow();
        var nextItems = (StoredNotification[])State.Items.Clone();
        var current = nextItems[index];
        nextItems[index] = current with { Item = current.Item with { Read = true, ReadUtc = now } };
        await Store(new NotificationsState { Items = nextItems }).ConfigureAwait(true);
    }

    public async Task MarkAllReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Array.Exists(State.Items, static e => !e.Item.Read)) { return; }
        var now = Clock.GetUtcNow();
        var nextItems = State.Items.Select(e => e.Item.Read ? e : e with { Item = e.Item with { Read = true, ReadUtc = now } }).ToArray();
        await Store(new NotificationsState { Items = nextItems }).ConfigureAwait(true);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (State.Items.Length == 0) { return; }
        await Store(new NotificationsState { Items = [] }).ConfigureAwait(true);
    }

    public Task<int> UnreadCountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(State.Items.Count(static e => !e.Item.Read));
    }

    private string ResolveSourceApp() => this.Caller?.Actor switch
    {
        Actor.App app when !string.IsNullOrWhiteSpace(app.Key) => app.Key,
        Actor.Agent => "assistant",
        Actor.Person => "user",
        Actor.Scheduler => "scheduler",
        Actor.Module module when !string.IsNullOrWhiteSpace(module.Id) => module.Id,
        _ => "os",
    };
}
