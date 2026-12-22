using DigitalBrain;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.Flutter.Conversations;
using IntoChat.Modules.Identity.Contracts;

namespace IntoChat.Modules.AI.Conversations;

public enum ConversationMigrationStatus
{
    NothingToMigrate,
    Migrated,
    Failed,
}

public sealed record ConversationMigrationResult(
    ConversationMigrationStatus Status,
    string? DefaultAgentId = null,
    AgentDefinition? DefaultAgentDefinition = null,
    ConversationEntry[]? Entries = null,
    AgentRun[]? Runs = null,
    bool Blocked = false)
{
    public static ConversationMigrationResult NothingToMigrate { get; } = new(ConversationMigrationStatus.NothingToMigrate);

    public static ConversationMigrationResult Failed { get; } = new(ConversationMigrationStatus.Failed);
}

public interface IConversationMigrationService
{
    Task<ConversationMigrationResult> MigrateLegacyAgentAsync(
        NeuronId conversationId,
        AccountId ownerAccount,
        CancellationToken cancellationToken = default);
}
