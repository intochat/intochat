using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.Apps.Social;
using IntoChat.State;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps.Spaces;

internal sealed record CrystallizedThreadBundlePayload(
    string Format,
    string SkillId,
    string SpaceId,
    string ChannelId,
    string Title,
    string Summary,
    string SourceThreadId,
    DateTimeOffset CreatedAtUtc,
    CrystallizedTurnItem[] Turns);

internal sealed record CrystallizedTurnItem(string EntryId, string Role, string Author, string Text, DateTimeOffset At);

internal static partial class SpaceBackingCoordinator
{
    public static async Task InitializeChannelBackingAsync(
        IBrain brain,
        INeuronContext context,
        IServiceProvider? services,
        BrainId hostBrain,
        string spaceTitle,
        SpaceChannelDto channel,
        SpaceMemberDto[] members,
        ILogger logger,
        CancellationToken ct)
    {
        if (channel.Kind == SpaceChannelKind.Feed)
        {
            await SeedFeedChannelAsync(brain, context, hostBrain, spaceTitle, channel, members, logger, ct);
            return;
        }

        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps or SpaceChannelKind.MediaVault
            && context.ClassOf(ChatDefaults.ThreadNeuronType) is not null)
        {
            try
            {
                await ChatThreadHandle.For(services, hostBrain, SpaceAggregate.ConversationThreadIdOf(channel))
                    .ConfigureAsync(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, $"#{channel.Name}", InoAssistantDefinition.DefaultAgentId, ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogConversationBootstrapSkipped(logger, error, channel.ChannelId);
            }
        }
    }

    public static async Task SyncMemberOffersAsync(
        INeuronContext context,
        IServiceProvider? services,
        NeuronId spaceNeuronId,
        SpaceChannelDto[] channels,
        string account,
        SpaceRole role,
        bool revoke,
        ILogger logger,
        CancellationToken ct)
    {
        if (services?.GetService<IResourceGrantStore>() is not { } grants) { return; }
        try
        {
            var now = context.Time.GetUtcNow();
            await ApplyOfferAsync(grants, spaceNeuronId, account, role, revoke, now, ct).ConfigureAwait(true);
            foreach (var ch in channels.Where(static c => c.Kind == SpaceChannelKind.Feed))
            {
                var postsId = new NeuronId(spaceNeuronId.Brain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(ch));
                await ApplyOfferAsync(grants, postsId, account, role, revoke, now, ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogOfferSyncSkipped(logger, error, account);
        }
    }

    public static async Task<CrystallizedThreadSkillDto> CrystallizeChannelSkillAsync(
        IBrain brain,
        INeuronContext context,
        IServiceProvider? services,
        BrainId hostBrain,
        string spaceId,
        SpaceChannelDto channel,
        string title,
        string? summary,
        DateTimeOffset now,
        ILogger logger,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var cleanTitle = title.Trim();
        var turns = await ReadChannelTurnsAsync(brain, context, services, hostBrain, channel, ct);
        var resolvedSummary = ResolveSkillSummary(summary, turns.Count, channel.Name);
        var disambiguator = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{spaceId}|{channel.ChannelId}|{cleanTitle}|{now.ToUnixTimeMilliseconds()}")))[..8];
        var skillId = $"skill-{SpaceAggregate.Slugify(cleanTitle, "workflow")}-{now.ToUnixTimeSeconds()}-{disambiguator}";
        var bundle = new CrystallizedThreadBundlePayload("intochatskill/v1", skillId, spaceId, channel.ChannelId, cleanTitle, resolvedSummary, channel.BackingNeuronKey, now, [.. turns]);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, WorkspaceJsonContext.Default.CrystallizedThreadBundlePayload);
        var sha256 = services?.GetService<IBrainCasStore>() is { } casStore
            ? await casStore.PutContentAsync(hostBrain, bytes, ct).ConfigureAwait(true)
            : Convert.ToHexStringLower(SHA256.HashData(bytes));

        await TryPostSkillCardAsync(context, services, hostBrain, channel, skillId, sha256, bytes.LongLength, cleanTitle, resolvedSummary, logger);
        return new CrystallizedThreadSkillDto(skillId, cleanTitle, resolvedSummary, channel.BackingNeuronKey, sha256, bytes.LongLength, now);
    }

    private static async Task SeedFeedChannelAsync(
        IBrain brain,
        INeuronContext context,
        BrainId hostBrain,
        string spaceTitle,
        SpaceChannelDto channel,
        SpaceMemberDto[] members,
        ILogger logger,
        CancellationToken ct)
    {
        if (context.ClassOf("social.posts") is null) { return; }
        try
        {
            var posts = brain.Get<IPosts>(new NeuronId(hostBrain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(channel)));
            var page = await posts.Since(0, ct).ConfigureAwait(true);
            if (page.Posts.Length > 0) { return; }
            var topic = string.IsNullOrWhiteSpace(channel.Topic) ? $"Welcome to #{channel.Name} in {spaceTitle}." : channel.Topic!;
            await posts.Publish(
                new PostDraft(topic, [.. members.Where(static m => !m.IsAgent).Select(static m => m.Account.Value)], Title: $"Welcome to #{channel.Name}", Audience: new Audience.Friends()),
                ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogFeedBootstrapSkipped(logger, error, channel.ChannelId);
        }
    }

    private static Task ApplyOfferAsync(IResourceGrantStore grants, NeuronId targetId, string account, SpaceRole role, bool revoke, DateTimeOffset now, CancellationToken ct)
        => revoke
            ? grants.RevokeAsync(targetId.Brain, targetId, new AccountId(account), ct)
            : grants.GrantAsync(new ResourceGrant(targetId.Brain, targetId, new AccountId(account), SpaceAggregate.ToAccessRole(role), now), ct);

    private static async Task<List<CrystallizedTurnItem>> ReadChannelTurnsAsync(
        IBrain brain,
        INeuronContext context,
        IServiceProvider? services,
        BrainId hostBrain,
        SpaceChannelDto channel,
        CancellationToken ct)
    {
        var turns = new List<CrystallizedTurnItem>();
        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps or SpaceChannelKind.MediaVault
            && context.ClassOf(ChatDefaults.ThreadNeuronType) is not null)
        {
            var view = await ChatThreadHandle.For(services, hostBrain, SpaceAggregate.ConversationThreadIdOf(channel)).ReadAsync(ct: ct).ConfigureAwait(true);
            foreach (var said in view.Entries.OfType<Said>().Where(static s => !s.Deleted && !string.IsNullOrWhiteSpace(s.Text)).TakeLast(40))
            {
                var role = said.By is Participant.Assistant ? "assistant" : "user";
                var author = said.By switch { Participant.Assistant a => a.AgentId, Participant.Human h => h.Account.Value, _ => "system" };
                turns.Add(new CrystallizedTurnItem(said.Id.Value, role, author, said.Text, said.At));
            }
        }
        else if (channel.Kind == SpaceChannelKind.Feed && context.ClassOf("social.posts") is not null)
        {
            var posts = brain.Get<IPosts>(new NeuronId(hostBrain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(channel)));
            var page = await posts.Since(0, ct).ConfigureAwait(true);
            turns.AddRange(page.Posts.TakeLast(20).Select(p => new CrystallizedTurnItem(p.Id, "post", p.Author, p.Text, p.CreatedAt)));
        }
        return turns;
    }

    private static string ResolveSkillSummary(string? summary, int turnCount, string channelName)
        => !string.IsNullOrWhiteSpace(summary)
            ? summary.Trim()
            : (turnCount > 0 ? $"Crystallized {turnCount} verified turns from #{channelName}." : $"Reusable workflow skill crystallized from #{channelName}.");

    private static async Task TryPostSkillCardAsync(
        INeuronContext context,
        IServiceProvider? services,
        BrainId hostBrain,
        SpaceChannelDto channel,
        string skillId,
        string sha256,
        long sizeBytes,
        string cleanTitle,
        string resolvedSummary,
        ILogger logger)
    {
        if (channel.Kind is not (SpaceChannelKind.Text or SpaceChannelKind.AgentOps) || context.ClassOf(ChatDefaults.ThreadNeuronType) is null) { return; }
        try
        {
            await ChatThreadHandle.For(services, hostBrain, SpaceAggregate.ConversationThreadIdOf(channel))
                .PostNoteAsync($"[intochatskill:{skillId}|{sha256}|{sizeBytes}|{cleanTitle}|{resolvedSummary}]", $"skill-{skillId}").ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogSkillCardSkipped(logger, error, skillId);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IPosts feed bootstrap skipped for '{ChannelId}'.")]
    private static partial void LogFeedBootstrapSkipped(ILogger logger, Exception error, string channelId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional conversation channel bootstrap skipped for '{ChannelId}'.")]
    private static partial void LogConversationBootstrapSkipped(ILogger logger, Exception error, string channelId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Space offer sync skipped for account '{Account}'.")]
    private static partial void LogOfferSyncSkipped(ILogger logger, Exception error, string account);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort .intochatskill card post skipped for '{SkillId}'.")]
    private static partial void LogSkillCardSkipped(ILogger logger, Exception error, string skillId);
}
