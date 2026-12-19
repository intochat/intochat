using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.AI.Conversations;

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
