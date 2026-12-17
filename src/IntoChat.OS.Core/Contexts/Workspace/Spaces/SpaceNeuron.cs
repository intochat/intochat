using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Spaces;

/// <summary>
/// Native IntoChat Space neuron (<c>spaces/{spaceId}</c>) implementing <see cref="ISpace"/>.
/// </summary>
[Neuron(ISpace.TypeName, State = "space")]
internal sealed class SpaceNeuron(ILogger<SpaceNeuron> logger, IServiceProvider? services = null)
    : Neuron<SpaceState>, ISpace
{
    static SpaceNeuron()
    {
        RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);
        RuntimeProtocol.Register(SpaceSkillBundleJsonContext.Default);
    }

    private string CallerAccount =>
        Context.Caller?.For?.Account is { Length: > 0 } a ? a
        : (Context.Caller?.For?.Principal is { Length: > 0 } p ? p : Id.Brain.Value);

    private bool IsHostOwner => IsSameBrainCaller();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (State.Bootstrapped) { return; }
        using var own = EnterOwnModuleIfForeign();
        await Store(SpaceAggregate.EnsureBootstrapped(
            State, Id.Key, Id.Brain.Value, Id.Brain.Value, Id.Brain.Value, Context.Time.GetUtcNow()));
    }

    [Shared, ReadOnlyCall, Interleaves]
    public Task<SpaceSnapshotDto> GetSnapshot(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = CurrentOrBootstrapped();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Guest, nameof(GetSnapshot));
        return Task.FromResult(SpaceAggregate.ToSnapshot(current));
    }

    public async Task<SpaceSnapshotDto> ConfigureSpace(string title, string? icon = null, string? accentHex = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Admin, nameof(ConfigureSpace));
        var next = SpaceAggregate.Configure(current, title, icon, accentHex);
        await CommitAsync(next, "space-configured");
        return SpaceAggregate.ToSnapshot(next);
    }

    public async Task<SpaceCategoryDto> UpsertCategory(string title, string? categoryId = null, int? order = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Builder, nameof(UpsertCategory));
        var (next, category) = SpaceAggregate.UpsertCategory(current, title, categoryId, order);
        await CommitAsync(next, "category-upserted");
        return category;
    }

    public async Task<SpaceChannelDto> CreateChannel(
        string name,
        SpaceChannelKind kind,
        string? categoryId = null,
        string? topic = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Builder, nameof(CreateChannel));
        var (next, channel) = SpaceAggregate.CreateChannel(current, name, kind, categoryId, topic);
        await CommitAsync(next, "channel-created");
        using var own = EnterOwnModuleIfForeign();
        await SpaceBackingCoordinator.InitializeChannelBackingAsync(
            Brain, Context, Id.Brain, next.Title, channel, next.Members, logger, ct);
        return channel;
    }

    public async Task DeleteChannel(string channelId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Admin, nameof(DeleteChannel));
        await CommitAsync(SpaceAggregate.DeleteChannel(current, channelId), "channel-deleted");
    }

    public async Task<SpaceMemberDto> UpsertMember(
        AccountId account,
        string displayName,
        SpaceRole role,
        bool isAgent = false,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        var actorRole = SpaceAggregate.ResolveRole(current, CallerAccount, IsHostOwner);
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Admin, nameof(UpsertMember));
        var (next, member) = SpaceAggregate.UpsertMember(
            current, account, displayName, role, isAgent, actorRole, Context.Time.GetUtcNow());
        await CommitAsync(next, "member-upserted");

        if (!isAgent && !string.Equals(member.Account.Value, Id.Brain.Value, StringComparison.OrdinalIgnoreCase))
        {
            using var own = EnterOwnModuleIfForeign();
            await SpaceBackingCoordinator.SyncMemberOffersAsync(
                Context, Id, next.Channels, member.Account.Value, member.Role, revoke: false, logger, ct);
        }
        return member;
    }

    public async Task RemoveMember(AccountId account, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        var actorRole = SpaceAggregate.ResolveRole(current, CallerAccount, IsHostOwner);
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Admin, nameof(RemoveMember));
        var next = SpaceAggregate.RemoveMember(current, account, actorRole);
        await CommitAsync(next, "member-removed");

        using var own = EnterOwnModuleIfForeign();
        await SpaceBackingCoordinator.SyncMemberOffersAsync(
            Context, Id, next.Channels, account.Value.Trim(), SpaceRole.Guest, revoke: true, logger, ct);
    }

    public async Task<string> CreateInviteUri(SpaceRole grantedRole = SpaceRole.Member, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        var actorRole = SpaceAggregate.ResolveRole(current, CallerAccount, IsHostOwner);
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Builder, nameof(CreateInviteUri));
        if (grantedRole > actorRole || grantedRole == SpaceRole.Owner)
        {
            throw new UnauthorizedAccessException($"Role '{actorRole}' cannot mint an invite granting '{grantedRole}'.");
        }
        return SpaceInviteUri.Generate(
            current.SpaceId, Id.Brain.Value, grantedRole, Context.Time.GetUtcNow(), ttl, current.InviteSigningSecret);
    }

    [Shared, ReadOnlyCall]
    public async Task<SpaceSnapshotDto> RedeemInvite(string inviteUri, string? displayName = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        var parsed = SpaceInviteUri.Parse(inviteUri);
        if (!string.Equals(parsed.SpaceId, current.SpaceId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(parsed.HostBrainId, Id.Brain.Value, StringComparison.OrdinalIgnoreCase)
            || !SpaceInviteUri.Verify(parsed, Context.Time.GetUtcNow(), current.InviteSigningSecret))
        {
            throw new UnauthorizedAccessException("Space invite URI is expired or carries an invalid token.");
        }

        if (IsHostOwner)
        {
            return SpaceAggregate.ToSnapshot(current);
        }

        var existing = current.Members.FirstOrDefault(m =>
            string.Equals(m.Account.Value, CallerAccount, StringComparison.OrdinalIgnoreCase));
        var effectiveRole = existing is not null && existing.Role > parsed.GrantedRole
            ? existing.Role
            : parsed.GrantedRole;
        var resolvedName = string.IsNullOrWhiteSpace(displayName)
            ? (existing?.DisplayName ?? CallerAccount)
            : displayName.Trim();

        var (next, member) = SpaceAggregate.UpsertMember(
            current,
            new AccountId(CallerAccount),
            resolvedName,
            effectiveRole,
            isAgent: false,
            actorRole: SpaceRole.Owner,
            Context.Time.GetUtcNow());
        await CommitAsync(next, "invite-redeemed");

        using var own = EnterOwnModuleIfForeign();
        await SpaceBackingCoordinator.SyncMemberOffersAsync(
            Context, Id, next.Channels, member.Account.Value, member.Role, revoke: false, logger, ct);
        return SpaceAggregate.ToSnapshot(next);
    }

    public async Task<CrystallizedThreadSkillDto> CrystallizeThreadSkill(
        string channelId,
        string title,
        string? summary = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(channelId);
        var current = await EnsureStoredBootstrapAsync();
        RequireCaller();
        SpaceAggregate.RequirePermission(current, CallerAccount, IsHostOwner, SpaceRole.Builder, nameof(CrystallizeThreadSkill));
        var channel = current.Channels.FirstOrDefault(c =>
            string.Equals(c.ChannelId, channelId.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Channel '{channelId}' was not found in Space '{current.SpaceId}'.");

        using var own = EnterOwnModuleIfForeign();
        var skill = await SpaceBackingCoordinator.CrystallizeChannelSkillAsync(
            Brain, Context, services, Id.Brain, current.SpaceId, channel, title, summary, Context.Time.GetUtcNow(), logger, ct);
        var next = current with
        {
            CrystallizedSkills = [.. current.CrystallizedSkills.Where(s => s.SkillId != skill.SkillId), skill],
            Revision = current.Revision + 1,
        };
        await CommitAsync(next, "skill-crystallized");
        return skill;
    }

    private SpaceState CurrentOrBootstrapped()
        => State.Bootstrapped
            ? State
            : SpaceAggregate.EnsureBootstrapped(State, Id.Key, Id.Brain.Value, CallerAccount, CallerAccount, Context.Time.GetUtcNow());

    private async Task<SpaceState> EnsureStoredBootstrapAsync()
    {
        if (State.Bootstrapped && State.InviteSigningSecret.Length >= 32) { return State; }
        var bootstrapped = SpaceAggregate.EnsureBootstrapped(
            State, Id.Key, Id.Brain.Value, CallerAccount, CallerAccount, Context.Time.GetUtcNow());
        await Store(bootstrapped);
        return bootstrapped;
    }

    private async Task CommitAsync(SpaceState next, string action)
    {
        await Store(next);
        await Publish(new SpaceChanged(next.SpaceId, action, next.Revision));
    }

    private IDisposable? EnterOwnModuleIfForeign()
        => !IsSameBrainCaller() && services?.GetService(typeof(EdgeAuthority)) is EdgeAuthority auth
            ? auth.Enter(auth.Module(ISpace.TypeName, Id.Brain))
            : null;
}
