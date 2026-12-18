using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Apps.Social;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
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

internal sealed record CrystallizedTurnItem(
    string EntryId,
    string Role,
    string Author,
    string Text,
    DateTimeOffset At);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CrystallizedThreadBundlePayload))]
[JsonSerializable(typeof(CrystallizedTurnItem))]
[JsonSerializable(typeof(CrystallizedTurnItem[]))]
internal sealed partial class SpaceSkillBundleJsonContext : JsonSerializerContext;

/// <summary>
/// Infrastructure helper for <see cref="SpaceNeuron"/> backing-channel initialization,
/// <see cref="IPosts"/> feed seeding, cross-brain offer grants, and <c>.intochatskill</c>
/// CAS crystallization.
/// </summary>
internal static class SpaceBackingCoordinator
{
    public static async Task InitializeChannelBackingAsync(
        DigitalBrain.IBrain brain,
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
            if (context.ClassOf("social.posts") is null)
            {
                return;
            }

            try
            {
                var postsKey = SpaceAggregate.PostsNeuronKeyOf(channel);
                var posts = brain.Get<IPosts>(new NeuronId(hostBrain, "social.posts", postsKey));
                var page = await posts.Since(0, ct).ConfigureAwait(true);
                if (page.Posts.Length == 0)
                {
                    var topic = string.IsNullOrWhiteSpace(channel.Topic)
                        ? $"Welcome to #{channel.Name} in {spaceTitle}."
                        : channel.Topic!;
                    await posts.Publish(
                        new PostDraft(
                            Text: topic,
                            AudienceAccounts: [.. members.Where(static m => !m.IsAgent).Select(static m => m.Account.Value)],
                            Title: $"Welcome to #{channel.Name}",
                            Audience: new Audience.Friends()),
                        ct).ConfigureAwait(true);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Optional IPosts feed bootstrap skipped for '{ChannelId}'.", channel.ChannelId);
            }

            return;
        }

        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps or SpaceChannelKind.MediaVault
            && context.ClassOf(IConversation.Type) is not null)
        {
            try
            {
                var convKey = SpaceAggregate.ConversationThreadIdOf(channel);
                var convId = new NeuronId(hostBrain, IConversation.Type, convKey);
                var conv = brain.Get<IConversation>(convId);
                await conv.Configure(
                    ThreadTrustPosture.OwnerTrusted,
                    ThreadKind.Squad,
                    $"#{channel.Name}",
                    InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Optional IConversation channel bootstrap skipped for '{ChannelId}'.", channel.ChannelId);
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
            if (revoke)
            {
                await context.Offers.Revoke(spaceNeuronId, account, ct).ConfigureAwait(true);
            }
            else
            {
                await context.Offers.Offer(spaceNeuronId, account, SpaceAggregate.ToOfferRole(role), ct).ConfigureAwait(true);
            }

            foreach (var ch in channels.Where(static c => c.Kind == SpaceChannelKind.Feed))
            {
                var postsId = new NeuronId(spaceNeuronId.Brain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(ch));
                if (revoke)
                {
                    await context.Offers.Revoke(postsId, account, ct).ConfigureAwait(true);
                }
                else
                {
                    await context.Offers.Offer(postsId, account, SpaceAggregate.ToOfferRole(role), ct).ConfigureAwait(true);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogDebug(error, "Space offer sync skipped for account '{Account}'.", account);
        }
    }

    public static async Task<CrystallizedThreadSkillDto> CrystallizeChannelSkillAsync(
        DigitalBrain.IBrain brain,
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
        var turns = new List<CrystallizedTurnItem>();

        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps or SpaceChannelKind.MediaVault
            && context.ClassOf(IConversation.Type) is not null)
        {
            var convKey = SpaceAggregate.ConversationThreadIdOf(channel);
            var conv = brain.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey));
            var view = await conv.Read().ConfigureAwait(true);
            foreach (var said in view.Entries.OfType<Said>().Where(static s => !s.Deleted && !string.IsNullOrWhiteSpace(s.Text)).TakeLast(40))
            {
                var role = said.By is Participant.Assistant ? "assistant" : "user";
                var author = said.By switch
                {
                    Participant.Assistant a => a.AgentId,
                    Participant.Human h => h.Account.Value,
                    _ => "system",
                };
                turns.Add(new CrystallizedTurnItem(said.Id.Value, role, author, said.Text, said.At));
            }
        }
        else if (channel.Kind == SpaceChannelKind.Feed && context.ClassOf("social.posts") is not null)
        {
            var posts = brain.Get<IPosts>(new NeuronId(hostBrain, "social.posts", SpaceAggregate.PostsNeuronKeyOf(channel)));
            var page = await posts.Since(0, ct).ConfigureAwait(true);
            foreach (var post in page.Posts.TakeLast(20))
            {
                turns.Add(new CrystallizedTurnItem(post.Id, "post", post.Author, post.Text, post.CreatedAt));
            }
        }

        var resolvedSummary = !string.IsNullOrWhiteSpace(summary)
            ? summary.Trim()
            : (turns.Count > 0
                ? $"Crystallized {turns.Count} verified turns from #{channel.Name}."
                : $"Reusable workflow skill crystallized from #{channel.Name}.");

        var disambiguator = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{spaceId}|{channel.ChannelId}|{cleanTitle}|{now.ToUnixTimeMilliseconds()}")))[..8];
        var skillId = $"skill-{SpaceAggregate.Slugify(cleanTitle, "workflow")}-{now.ToUnixTimeSeconds()}-{disambiguator}";
        var bundle = new CrystallizedThreadBundlePayload(
            Format: "intochatskill/v1",
            SkillId: skillId,
            SpaceId: spaceId,
            ChannelId: channel.ChannelId,
            Title: cleanTitle,
            Summary: resolvedSummary,
            SourceThreadId: channel.BackingNeuronKey,
            CreatedAtUtc: now,
            Turns: [.. turns]);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, SpaceSkillBundleJsonContext.Default.CrystallizedThreadBundlePayload);
        var sha256 = services?.GetService<IBrainCasStore>() is { } casStore
            ? await casStore.PutContentAsync(hostBrain, bytes, ct).ConfigureAwait(true)
            : Convert.ToHexStringLower(SHA256.HashData(bytes));

        if (channel.Kind is SpaceChannelKind.Text or SpaceChannelKind.AgentOps
            && context.ClassOf(IConversation.Type) is not null)
        {
            try
            {
                var convKey = SpaceAggregate.ConversationThreadIdOf(channel);
                var conv = brain.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey));
                var cardMarker = $"[intochatskill:{skillId}|{sha256}|{bytes.LongLength}|{cleanTitle}|{resolvedSummary}]";
                await conv.Post(cardMarker, $"skill-{skillId}").ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogDebug(error, "Best-effort .intochatskill card post skipped for '{SkillId}'.", skillId);
            }
        }

        return new CrystallizedThreadSkillDto(
            SkillId: skillId,
            Title: cleanTitle,
            Summary: resolvedSummary,
            SourceThreadId: channel.BackingNeuronKey,
            CasSha256: sha256,
            SizeBytes: bytes.LongLength,
            CreatedAtUtc: now);
    }
}
