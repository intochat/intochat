using DigitalBrain;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationMigrationService(
    ConversationDefaults? defaults = null) : IConversationMigrationService
{
    internal const string ConversationsKeyPrefix = "conversations/";

    public Task<ConversationMigrationResult> MigrateLegacyAgentAsync(
        NeuronId conversationId,
        AccountId ownerAccount,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = defaults;
        _ = conversationId;
        _ = ownerAccount;
        return Task.FromResult(ConversationMigrationResult.NothingToMigrate);
    }

    internal static ConversationState ApplyToState(
        ConversationState current,
        ConversationMigrationResult migrated,
        AccountId ownerAccount,
        string fallbackAgentId,
        int keptRuns)
    {
        var agentId = migrated.DefaultAgentId ?? fallbackAgentId;
        var nextAgents = current.Agents.Any(a => string.Equals(a.AgentId, agentId, StringComparison.Ordinal))
            ? current.Agents
            : [.. current.Agents, new SeatedAgent(agentId, migrated.DefaultAgentDefinition ?? new AgentDefinition())];

        var importedEntries = migrated.Entries ?? [];
        var importedRuns = migrated.Runs ?? [];
        var participants = new List<Participant>(current.Participants);
        Participant human = new Participant.Human(ownerAccount);
        Participant assistant = new Participant.Assistant(agentId);
        if (!participants.Contains(human)) { participants.Add(human); }
        if (!participants.Contains(assistant)) { participants.Add(assistant); }

        var nextLog = importedEntries.Length > 0
            ? ConversationLog.Append(current.Log, current.Revision + 1, importedEntries)
            : current.Log;
        var nextRuns = importedRuns.Length > keptRuns
            ? importedRuns[(importedRuns.Length - keptRuns)..]
            : importedRuns;

        return current with
        {
            Participants = [.. participants],
            Agents = nextAgents,
            Log = nextLog,
            Runs = nextRuns,
            Imported = true,
        };
    }
}
