using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.AI.Conversations;

/// <summary>
/// Outcome of attempting to migrate legacy conversation state into an <see cref="IConversation"/>.
/// </summary>
public enum ConversationMigrationStatus
{
    NothingToMigrate,
    Migrated,
    Failed,
}

/// <summary>
/// Normalized payload produced by <see cref="IConversationMigrationService"/> from legacy state.
/// </summary>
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

/// <summary>
/// Application-layer service that builds migration payloads for import into <see cref="IConversation"/>.
/// </summary>
public interface IConversationMigrationService
{
    /// <summary>
    /// Checks whether legacy history exists for <paramref name="conversationId"/> and builds a migration payload.
    /// </summary>
    Task<ConversationMigrationResult> MigrateLegacyAgentAsync(
        NeuronId conversationId,
        AccountId ownerAccount,
        CancellationToken cancellationToken = default);
}
