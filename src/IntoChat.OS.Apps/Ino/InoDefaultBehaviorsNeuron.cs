using System.Reflection;
using System.Text;
using DigitalBrain;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Apps.Ino;

/// <summary>
/// Canonical embedded C# Behavior Script sources for Default <c>@Ino</c> under <c>Experiences/Ino/</c>.
/// </summary>
public static class InoBehaviorScripts
{
    public const string RouterScript = "ino-router.cs";
    public const string ReplyScript = "ino-reply.cs";
    public const string MemoryConsolidatorScript = "memory-consolidator.cs";

    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        RouterScript,
        ReplyScript,
        MemoryConsolidatorScript,
    ];

    public static string ReadSource(string scriptFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptFileName);
        var assembly = typeof(InoBehaviorScripts).Assembly;
        var suffix = "." + scriptFileName.Trim();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Embedded behavior script '{scriptFileName}' was not found.", scriptFileName);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded behavior script stream '{resourceName}' could not be opened.", scriptFileName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// Compiled reactive neuron executing the <c>ino-router.cs</c> behavior over <see cref="IBrain"/>
/// until sandbox behavior script hot-mounting executes embedded scripts directly.
/// </summary>
[Neuron("ino.router")]
[Reacts(typeof(IConversation), typeof(UserMessagePosted))]
public sealed class InoDefaultBehaviorsNeuron : Neuron
{
    [On]
    public async Task On(UserMessagePosted posted, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (posted.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal))
        {
            return;
        }

        var stateTask = LoadConversationAsync(posted.Id, ct);
        var recallTask = RecallSafeAsync(posted.Text);
        await Task.WhenAll(stateTask, recallTask).ConfigureAwait(true);

        var (conversationKey, conversation, state) = await stateTask.ConfigureAwait(true);
        var recalled = await recallTask.ConfigureAwait(true);

        var targetHandle = NormalizeHandle(posted.TargetAgentHandle);
        if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared
            && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(targetHandle)
            && !string.Equals(targetHandle, "ino", StringComparison.OrdinalIgnoreCase))
        {
            await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, targetHandle, posted.Text), ct).ConfigureAwait(true);
            return;
        }

        if (string.IsNullOrWhiteSpace(targetHandle)
            && !string.IsNullOrWhiteSpace(state.LeadAgentId)
            && !string.Equals(NormalizeHandle(state.LeadAgentId), "ino", StringComparison.OrdinalIgnoreCase))
        {
            await Brain.Publish(
                new ExperienceRequestRouted(posted.Id, posted.EntryId, NormalizeHandle(state.LeadAgentId)!, posted.Text),
                ct).ConfigureAwait(true);
            return;
        }

        var trimmed = posted.Text.Trim();
        if (TryExtractExperienceRoute(trimmed, out var experienceId, out var routedBody))
        {
            await Brain.Publish(new ExperienceRequestRouted(posted.Id, posted.EntryId, experienceId, routedBody), ct).ConfigureAwait(true);
            return;
        }

        if (TryExtractPreferenceRule(trimmed, out var ruleText))
        {
            if (HasMemory())
            {
                await Brain.Get<IMemory>().RememberRule("conversation-rule", ruleText).ConfigureAwait(true);
            }

            await conversation.PostReply("ino", $"Remembered standing rule: {ruleText}", ct: ct).ConfigureAwait(true);
            return;
        }

        if (await ShouldRouteToSoftwareEngineeringAsync(trimmed).ConfigureAwait(true))
        {
            await Brain.Publish(
                new ExperienceRequestRouted(posted.Id, posted.EntryId, "software-engineering", posted.Text),
                ct).ConfigureAwait(true);
            return;
        }

        if (!HasLlm())
        {
            return;
        }

        var systemContext = BuildSystemContext(state, recalled);
        await Brain.Publish(
            new DirectAssistantReplyRequested(
                posted.Id,
                posted.EntryId,
                posted.Text,
                systemContext,
                ConversationKey: conversationKey),
            ct).ConfigureAwait(true);
    }

    internal async Task<(string Key, IConversation Proxy, ConversationState State)> LoadConversationAsync(
        ConversationId id,
        CancellationToken ct)
    {
        var canonicalKey = IConversation.KeyOf(id);
        var canonical = Brain.Get<IConversation>(canonicalKey);
        var state = await canonical.State(ct).ConfigureAwait(true);
        if (state.Revision == 0
            && state.Entries.Length == 0
            && string.Equals(id.Value, IConversation.DefaultKey, StringComparison.Ordinal))
        {
            var fallback = Brain.Get<IConversation>(IConversation.DefaultKey);
            var fallbackState = await fallback.State(ct).ConfigureAwait(true);
            if (fallbackState.Revision > 0 || fallbackState.Entries.Length > 0)
            {
                return (IConversation.DefaultKey, fallback, fallbackState);
            }
        }

        return (canonicalKey, canonical, state);
    }

    private bool HasMemory() => Context.ClassOf("ai.memory") is not null;

    private bool HasLlm() => Context.ClassOf("ai.llm") is not null;

    private async Task<bool> ShouldRouteToSoftwareEngineeringAsync(string trimmed)
    {
        if (string.IsNullOrWhiteSpace(trimmed) || Context.ClassOf("apps.experiences") is null)
        {
            return false;
        }

        var isEngineeringIntent = trimmed.Contains("git repository", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains(".NET Aspire", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains(".AppHost", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains(".ServiceDefaults", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains(".csproj", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Reqnroll", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"\b[A-Za-z]:\\[^\s,;""'`]+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        if (!isEngineeringIntent)
        {
            return false;
        }

        try
        {
            var installed = await Brain.Get<IntoChat.OS.Modules.Apps.IExperienceStore>(
                IntoChat.OS.Modules.Apps.IExperienceStore.DefaultKey).ListInstalled().ConfigureAwait(true);
            return installed.Any(static e =>
                string.Equals(e.ExperienceId, "into-chat/software-engineering", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            OsConsoleLog.For<InoDefaultBehaviorsNeuron>().LogSwallowed(error, "experience store check skipped");
            return false;
        }
    }

    private async Task<MemoryRecallHit[]> RecallSafeAsync(string query)
    {
        if (!HasMemory() || string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        try
        {
            return await Brain.Get<IMemory>().Recall(query, limit: 5).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            OsConsoleLog.For<InoDefaultBehaviorsNeuron>().LogSwallowed(error, "memory recall skipped");
            return [];
        }
    }

    private static string? NormalizeHandle(string? handle)
        => string.IsNullOrWhiteSpace(handle) ? null : handle.Trim().TrimStart('@');

    private static bool TryExtractExperienceRoute(string trimmed, out string experienceId, out string body)
    {
        if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed["/experience ".Length..].Trim();
            var space = rest.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0)
            {
                experienceId = rest[..space].Trim();
                body = rest[(space + 1)..].Trim();
                return experienceId.Length > 0;
            }

            if (rest.Length > 0)
            {
                experienceId = rest;
                body = rest;
                return true;
            }
        }

        experienceId = string.Empty;
        body = string.Empty;
        return false;
    }

    private static bool TryExtractPreferenceRule(string trimmed, out string ruleText)
    {
        ReadOnlySpan<string> prefixes =
        [
            "Remember rule:",
            "Preference:",
            "Standing rule:",
        ];

        foreach (var prefix in prefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                ruleText = trimmed[prefix.Length..].Trim();
                return ruleText.Length > 0;
            }
        }

        if (trimmed.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
        {
            ruleText = trimmed;
            return true;
        }

        ruleText = string.Empty;
        return false;
    }

    private static string BuildSystemContext(ConversationState state, MemoryRecallHit[] recalled)
    {
        var sb = new StringBuilder("You are Ino, the helpful assistant in IntoChat.");
        if (recalled.Length > 0)
        {
            sb.Append("\n\nRecalled memory:\n");
            foreach (var hit in recalled)
            {
                sb.Append("- [").Append(hit.Kind).Append("] ").Append(hit.Text).Append('\n');
            }
        }

        var history = state.Entries
            .OfType<Said>()
            .Where(static s => !s.Deleted && !string.IsNullOrWhiteSpace(s.Text))
            .TakeLast(6)
            .ToArray();
        if (history.Length > 1)
        {
            sb.Append("\nRecent conversation:\n");
            foreach (var turn in history[..^1])
            {
                var role = turn.By is Participant.Assistant ? "Assistant" : "User";
                sb.Append(role).Append(": ").Append(turn.Text).Append('\n');
            }
        }

        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Compiled reactive neuron executing the <c>ino-reply.cs</c> behavior over <see cref="IBrain"/>.
/// </summary>
[Neuron("ino.reply")]
[Reacts(typeof(object), typeof(DirectAssistantReplyRequested))]
public sealed class InoReplyBehaviorNeuron : Neuron
{
    [On]
    public async Task On(DirectAssistantReplyRequested requested, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        if (Context.ClassOf("ai.llm") is null)
        {
            return;
        }

        var conversationKey = string.IsNullOrWhiteSpace(requested.ConversationKey)
            ? IConversation.KeyOf(requested.Id)
            : requested.ConversationKey;
        var conversation = Brain.Get<IConversation>(conversationKey);
        var llm = Brain.Get<ILLM>();

        var handle = await conversation.BeginReply("ino", requested.EntryId.Value, ct).ConfigureAwait(true);
        var model = string.IsNullOrWhiteSpace(requested.ModelId) ? null : new ModelSelection(requested.ModelId);

        await foreach (var delta in llm.StreamAsync(requested.Text, requested.SystemContext, model, ct).ConfigureAwait(true))
        {
            if (!string.IsNullOrEmpty(delta))
            {
                await conversation.StreamDelta(handle.ReplyId, delta, ct).ConfigureAwait(true);
            }
        }

        await conversation.CompleteReply(handle.ReplyId, ct: ct).ConfigureAwait(true);
    }
}

/// <summary>
/// Compiled reactive neuron executing the <c>memory-consolidator.cs</c> behavior over <see cref="IBrain"/>.
/// </summary>
[Neuron("ino.memory-consolidator")]
[Reacts(typeof(IConversation), typeof(AssistantReplyPosted))]
public sealed class InoMemoryConsolidatorBehaviorNeuron : Neuron
{
    [On]
    public async Task On(AssistantReplyPosted posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (string.IsNullOrWhiteSpace(posted.Text)
            || Context.ClassOf("ai.memory") is null)
        {
            return;
        }

        var memory = Brain.Get<IMemory>();
        var trimmed = posted.Text.Trim();
        var summary = trimmed.Length <= 240 ? trimmed : trimmed[..240];
        var agent = string.IsNullOrWhiteSpace(posted.AgentHandle) ? "ino" : posted.AgentHandle.Trim();

        await memory.RecordEpisode(agent, $"[{posted.Id.Value}] {summary}").ConfigureAwait(true);

        if (!trimmed.StartsWith("Remembered standing rule:", StringComparison.OrdinalIgnoreCase)
            && trimmed.StartsWith("Fact:", StringComparison.OrdinalIgnoreCase)
            && Context.ClassOf("ai.knowledge-store") is not null)
        {
            var factText = trimmed["Fact:".Length..].Trim();
            if (factText.Length > 0)
            {
                await memory.RememberFact($"conversation:{posted.Id.Value}", factText).ConfigureAwait(true);
            }
        }
    }
}
