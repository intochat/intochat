using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class SharedThreadMemoryIndexer(ConversationNeuron grain)
{
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task IndexHumanTurnMemoryAsync(ConversationEntry entry, string authorAccount, bool isShared)
    {
        if (entry is not Said { Text.Length: > 0 } said || grain.NeuronContextValue.ClassOf("ai.personal-memory") is null || !isShared)
        {
            return;
        }

        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : "Shared Conversation";
        var participants = ResolveThreadParticipantNames(authorAccount);
        foreach (var (targetBrain, ownerAccount) in EnumerateParticipantBrains())
        {
            var isTargetOwner = string.Equals(authorAccount, ownerAccount, StringComparison.OrdinalIgnoreCase)
                || string.Equals(authorAccount, targetBrain.Value, StringComparison.OrdinalIgnoreCase);
            await SafeRecordTurnChunkAsync(targetBrain, MemorySourceKind.FriendChat, MemoryTrustLevel.SharedParticipant, title,
                new MemoryTurnChunkInput(said.Id.Value, authorAccount, authorAccount, IsOwner: isTargetOwner, said.Text, said.At), participants);
        }
    }

    public async Task IndexSharedAssistantReplyMemoryAsync(string replyId, string agentHandle, string replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText) || grain.NeuronContextValue.ClassOf("ai.personal-memory") is null)
        {
            return;
        }

        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : "Shared Conversation";
        var now = grain.Clock.GetUtcNow();
        var participants = ResolveThreadParticipantNames(agentHandle);
        foreach (var (targetBrain, _) in EnumerateParticipantBrains())
        {
            await SafeRecordTurnChunkAsync(targetBrain, MemorySourceKind.FriendChat, MemoryTrustLevel.SharedParticipant, title,
                new MemoryTurnChunkInput($"reply-{replyId}", agentHandle, agentHandle, IsOwner: false, replyText, now), participants);
        }
    }

    private IEnumerable<(BrainId Brain, string Account)> EnumerateParticipantBrains()
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal) { grain.NeuronIdValue.Brain.Value };
        yield return (grain.NeuronIdValue.Brain, grain.NeuronIdValue.Brain.Value);
        foreach (var member in State.Members)
        {
            if (!string.IsNullOrWhiteSpace(member.Brain.Value) && yielded.Add(member.Brain.Value))
            {
                yield return (member.Brain, member.Account);
            }
        }
    }

    private string[] ResolveThreadParticipantNames(string currentSpeaker)
        => [.. new[] { grain.NeuronIdValue.Brain.Value, currentSpeaker }
            .Concat(State.Members.Select(static m => m.Account))
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private async Task SafeRecordTurnChunkAsync(BrainId targetBrain, MemorySourceKind kind, MemoryTrustLevel trust, string title, MemoryTurnChunkInput chunk, string[] participants)
    {
        try
        {
            if (Sup.PersonalMemory(targetBrain) is not { } personalMemory) { return; }
            using var _ = Sup.ModuleOf(targetBrain);
            await personalMemory.RecordTurnChunk(grain.ConvId.Value, kind, trust, title, chunk, participants);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            grain.Logger.LogDebug(ex, "Turn chunk memory indexing skipped for brain {BrainId}.", targetBrain.Value);
        }
    }
}
