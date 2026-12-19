using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed record ModelWindow(AiMessage[] Messages, EntryId[] Sources, string? Summary);

internal static class ModelContext
{
    public const int MaxInlineTextAttachmentBytes = ModelContextContent.MaxInlineTextAttachmentBytes;
    public const int MaxInlineBinaryAttachmentBytes = ModelContextContent.MaxInlineBinaryAttachmentBytes;

    public static AiContent[] ProjectSaidContent(Said said, Func<AttachmentRef, AiContent?>? resolveAttachment = null)
        => ModelContextContent.ProjectSaidContent(said, resolveAttachment);

    public static ValueTask<Func<AttachmentRef, AiContent?>> CreateStoreResolverAsync(
        BrainId brain, IEnumerable<Said> saidEntries, FileAttachmentStore? store, bool modelSupportsVision, CancellationToken ct)
        => ModelContextContent.CreateStoreResolverAsync(brain, saidEntries, store, modelSupportsVision, ct);

    public static ModelWindow From(LoggedEntry[] log, Func<AttachmentRef, AiContent?>? resolveAttachment = null, bool forceSpeakerAttribution = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (log.Length == 0)
        {
            return new ModelWindow([], [], null);
        }

        var summaryIndex = ConversationLog.LastSummaryIndex(log);
        var summary = summaryIndex >= 0 ? ((Summarized)log[summaryIndex].Entry).Summary : null;
        var startIndex = summaryIndex >= 0 ? ConversationLog.CoveredEndIndex(log, summaryIndex) + 1 : 0;
        var multiHuman = forceSpeakerAttribution || CountHumanSpeakers(log, startIndex) > 1;
        var (supersededReplies, supersededRuns) = CollectSuperseded(log);
        var (calledPairs, returnedPairs) = CollectToolPairs(log, startIndex, supersededRuns);
        return BuildWindow(log, startIndex, summary, multiHuman, supersededReplies, supersededRuns, calledPairs, returnedPairs, resolveAttachment);
    }

    public static ModelWindow FromEntries(ConversationEntry[] entries, Func<AttachmentRef, AiContent?>? resolveAttachment = null, bool forceSpeakerAttribution = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var logged = new LoggedEntry[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            logged[i] = new LoggedEntry(i + 1, entries[i]);
        }

        return From(logged, resolveAttachment, forceSpeakerAttribution);
    }

    private static int CountHumanSpeakers(LoggedEntry[] log, int startIndex)
    {
        var humanAccounts = new HashSet<string>(StringComparer.Ordinal);
        for (var i = startIndex; i < log.Length; i++)
        {
            if (log[i].Entry is Said { By: Participant.Human human } said
                && (said.Sender?.AccountId ?? human.Account.Value) is { Length: > 0 } id)
            {
                humanAccounts.Add(id);
            }
        }

        return humanAccounts.Count;
    }

    private static (HashSet<EntryId> Replies, HashSet<string> Runs) CollectSuperseded(LoggedEntry[] log)
    {
        var replies = new HashSet<EntryId>();
        var runs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in log)
        {
            if (item.Entry is Said { Replaces: { } replaced })
            {
                replies.Add(replaced);
                if (EntryIds.RunOf(replaced) is { } runId)
                {
                    runs.Add(runId);
                }
            }
        }

        return (replies, runs);
    }

    private static (HashSet<(string RunId, string CallId)> Called, HashSet<(string RunId, string CallId)> Returned) CollectToolPairs(
        LoggedEntry[] log, int startIndex, HashSet<string> supersededRuns)
    {
        var called = new HashSet<(string RunId, string CallId)>();
        var returned = new HashSet<(string RunId, string CallId)>();
        for (var i = startIndex; i < log.Length; i++)
        {
            var entry = log[i].Entry;
            if (entry is Called && EntryIds.RunOf(entry.Id) is { } callRun && EntryIds.CallOf(entry.Id) is { } callId && !supersededRuns.Contains(callRun))
            {
                called.Add((callRun, callId));
            }
            else if (entry is Returned && EntryIds.RunOf(entry.Id) is { } resRun && EntryIds.CallOf(entry.Id) is { } resCallId && !supersededRuns.Contains(resRun))
            {
                returned.Add((resRun, resCallId));
            }
        }

        return (called, returned);
    }

    private static ModelWindow BuildWindow(
        LoggedEntry[] log, int startIndex, string? summary, bool multiHuman, HashSet<EntryId> supersededReplies, HashSet<string> supersededRuns,
        HashSet<(string RunId, string CallId)> calledPairs, HashSet<(string RunId, string CallId)> returnedPairs, Func<AttachmentRef, AiContent?>? resolveAttachment)
    {
        var messages = new List<AiMessage>();
        var sources = new List<EntryId>();
        var pendingCalls = new List<AiContent>();
        string? pendingCallRun = null;
        EntryId pendingCallLastId = default;

        void Flush()
        {
            if (pendingCalls.Count == 0)
            {
                return;
            }

            messages.Add(new AiMessage("assistant", [.. pendingCalls]));
            sources.Add(pendingCallLastId);
            pendingCalls.Clear();
            pendingCallRun = null;
        }

        for (var i = startIndex; i < log.Length; i++)
        {
            ProjectEntry(log[i].Entry, multiHuman, supersededReplies, supersededRuns, calledPairs, returnedPairs, resolveAttachment, messages, sources, pendingCalls, ref pendingCallRun, ref pendingCallLastId, Flush);
        }

        Flush();
        return new ModelWindow([.. messages], [.. sources], summary);
    }

    private static void ProjectEntry(
        ConversationEntry entry, bool multiHuman, HashSet<EntryId> supersededReplies, HashSet<string> supersededRuns,
        HashSet<(string RunId, string CallId)> calledPairs, HashSet<(string RunId, string CallId)> returnedPairs,
        Func<AttachmentRef, AiContent?>? resolveAttachment, List<AiMessage> messages, List<EntryId> sources,
        List<AiContent> pendingCalls, ref string? pendingCallRun, ref EntryId pendingCallLastId, Action flush)
    {
        switch (entry)
        {
            case Said said when !said.Deleted && !supersededReplies.Contains(said.Id):
                flush();
                var sender = ResolveSender(said);
                var role = said.By is Participant.Human ? "user" : "assistant";
                var projected = multiHuman && said.By is Participant.Human ? said with { Text = FormatSpeakerAttributedText(sender, said.Text) } : said;
                messages.Add(new AiMessage(role, ProjectSaidContent(projected, resolveAttachment)) { Sender = sender });
                sources.Add(said.Id);
                break;
            case Called called when EntryIds.RunOf(called.Id) is { } runId && EntryIds.CallOf(called.Id) is { } cid && !supersededRuns.Contains(runId) && returnedPairs.Contains((runId, cid)):
                if (pendingCallRun is not null && !string.Equals(pendingCallRun, runId, StringComparison.Ordinal))
                {
                    flush();
                }

                pendingCallRun = runId;
                pendingCallLastId = called.Id;
                pendingCalls.Add(new AiToolCall(cid, called.Tool, called.ArgsJson));
                break;
            case Returned returned when EntryIds.RunOf(returned.Id) is { } rRun && EntryIds.CallOf(returned.Id) is { } rCid && !supersededRuns.Contains(rRun) && calledPairs.Contains((rRun, rCid)):
                flush();
                messages.Add(new AiMessage("tool", [new AiToolResult(rCid, returned.ResultJson)]));
                sources.Add(returned.Id);
                break;
        }
    }

    private static SenderIdentity ResolveSender(Said said)
        => said.Sender ?? said.By switch
        {
            Participant.Human human => new SenderIdentity(human.Account.Value, human.Account.Value, SenderKind.Human),
            Participant.Assistant assistant => new SenderIdentity(assistant.AgentId, assistant.AgentId, SenderKind.Agent),
            _ => new SenderIdentity("unknown", "Unknown", SenderKind.Human),
        };

    private static string FormatSpeakerAttributedText(SenderIdentity sender, string text)
    {
        var safeName = sender.DisplayName.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Trim();
        var safeId = sender.AccountId.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Replace("[", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Trim();
        var framedBody = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).Replace("\n", "\n  ", StringComparison.Ordinal);
        return $"[{safeName} ({safeId})]: {framedBody}";
    }
}
