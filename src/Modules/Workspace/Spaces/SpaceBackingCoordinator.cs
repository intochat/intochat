using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Spaces;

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
            && context.ClassOf(IConversation.Type) is not null)
        {
            try
            {
                var conv = brain.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, SpaceAggregate.ConversationThreadIdOf(channel)));
                await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.Squad, $"#{channel.Name}", InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogConversationBootstrapSkipped(logger, error, channel.ChannelId);
            }
        }
    }

    public static async Task SyncMemberOffersAsync(
        INeuronContext context,
        NeuronId spaceNeuronId,
        SpaceChannelDto[] channels,
        string account,
        SpaceRole role,
        bool revoke,
        ILogger logger,
        CancellationToken ct)
    {
        try
        {
            await ApplyOfferAsync(context, spaceNeuronId, account, role, revoke, ct).ConfigureAwait(true);
            foreach (var ch in channels.Where(static c => c.Kind == SpaceChannelKind.Feed))
            {
                var postsId = new NeuronId(spaceNeuronId.Brain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(ch));
                await ApplyOfferAsync(context, postsId, account, role, revoke, ct).ConfigureAwait(true);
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
        var turns = await ReadChannelTurnsAsync(brain, context, hostBrain, channel, ct);
        var resolvedSummary = ResolveSkillSummary(summary, turns.Count, channel.Name);
        var disambiguator = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{spaceId}|{channel.ChannelId}|{cleanTitle}|{now.ToUnixTimeMilliseconds()}")))[..8];
        var skillId = $"skill-{SpaceAggregate.Slugify(cleanTitle, "workflow")}-{now.ToUnixTimeSeconds()}-{disambiguator}";
        var bundle = new CrystallizedThreadBundlePayload("intochatskill/v1", skillId, spaceId, channel.ChannelId, cleanTitle, resolvedSummary, channel.BackingNeuronKey, now, [.. turns]);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, WorkspaceJsonContext.Default.CrystallizedThreadBundlePayload);
        var sha256 = services?.GetService<IBrainCasStore>() is { } casStore
            ? await casStore.PutContentAsync(hostBrain, bytes, ct).ConfigureAwait(true)
            : Convert.ToHexStringLower(SHA256.HashData(bytes));

        await TryPostSkillCardAsync(brain, context, hostBrain, channel, skillId, sha256, bytes.LongLength, cleanTitle, resolvedSummary, logger);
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

    private static Task ApplyOfferAsync(INeuronContext context, NeuronId targetId, string account, SpaceRole role, bool revoke, CancellationToken ct)
        => revoke
            ? context.Offers.Revoke(targetId, account, ct)
            : context.Offers.Offer(targetId, account, SpaceAggregate.ToOfferRole(role), ct);

    private static async Task<List<CrystallizedTurnItem>> ReadChannelTurnsAsync(
        IBrain brain,
        INeuronContext context,
        BrainId hostBrain,
        SpaceChannelDto channel,
        CancellationToken ct)
    {
        var turns = new List<CrystallizedTurnItem>();
        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps or SpaceChannelKind.MediaVault
            && context.ClassOf(IConversation.Type) is not null)
        {
            var conv = brain.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, SpaceAggregate.ConversationThreadIdOf(channel)));
            var view = await conv.Read().ConfigureAwait(true);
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
        IBrain brain,
        INeuronContext context,
        BrainId hostBrain,
        SpaceChannelDto channel,
        string skillId,
        string sha256,
        long sizeBytes,
        string cleanTitle,
        string resolvedSummary,
        ILogger logger)
    {
        if (channel.Kind is not (SpaceChannelKind.Text or SpaceChannelKind.AgentOps) || context.ClassOf(IConversation.Type) is null) { return; }
        try
        {
            var conv = brain.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, SpaceAggregate.ConversationThreadIdOf(channel)));
            await conv.Post($"[intochatskill:{skillId}|{sha256}|{sizeBytes}|{cleanTitle}|{resolvedSummary}]", $"skill-{skillId}").ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogSkillCardSkipped(logger, error, skillId);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IPosts feed bootstrap skipped for '{ChannelId}'.")]
    private static partial void LogFeedBootstrapSkipped(ILogger logger, Exception error, string channelId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IConversation channel bootstrap skipped for '{ChannelId}'.")]
    private static partial void LogConversationBootstrapSkipped(ILogger logger, Exception error, string channelId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Space offer sync skipped for account '{Account}'.")]
    private static partial void LogOfferSyncSkipped(ILogger logger, Exception error, string account);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort .intochatskill card post skipped for '{SkillId}'.")]
    private static partial void LogSkillCardSkipped(ILogger logger, Exception error, string skillId);
}
