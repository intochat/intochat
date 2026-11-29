using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

public sealed record VoiceAbilities(bool Hear, bool Speak, bool Talk)
{
    public static VoiceAbilities None { get; } = new(false, false, false);
}

internal sealed record InoCatalogSnapshot(ModelId? PickedChat, ModelCard[] Cards, ModelAvailability[] Availability);

internal static class InoModelSetup
{
    public const string SmartVariable = "ino.smart";

    public static bool IsSmart(UserSettingsState s)
        => s.Variables.Any(v => v.Key == SmartVariable && string.Equals(v.Value, "on", StringComparison.OrdinalIgnoreCase));

    public static async Task<VoiceAbilities> ReadVoiceAsync(IModelCatalog catalog, ModelAvailability[]? cachedAvailability = null, ILogger? logger = null)
    {
        try
        {
            var availability = cachedAvailability ?? await catalog.Availability();
            var ready = availability
                .Where(static a => a.Ready)
                .Select(static a => a.Model.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (ready.Count == 0) { return VoiceAbilities.None; }

            var hear = await IsRoleReadyAsync(catalog, ModelRole.Hear, ready, logger);
            var speak = await IsRoleReadyAsync(catalog, ModelRole.Speak, ready, logger);
            var talkBoundReady = await IsRoleReadyAsync(catalog, ModelRole.Talk, ready, logger);
            return new VoiceAbilities(hear, speak, talkBoundReady || (hear && speak));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is { } log) { InoLog.LogOptionalUnavailable(log, error, "voice-abilities"); }
            return VoiceAbilities.None;
        }
    }

    private static async Task<bool> IsRoleReadyAsync(IModelCatalog catalog, ModelRole role, HashSet<string> ready, ILogger? logger)
    {
        try
        {
            var picked = await catalog.Pick(role);
            return picked is { Value.Length: > 0 } && ready.Contains(picked.Value);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is { } log) { InoLog.LogOptionalUnavailable(log, error, $"voice-role-{role}"); }
            return false;
        }
    }

    public static string[] InstalledLocalModels(DeviceView? device)
        => device?.Models is { Length: > 0 } models
            ? [.. models
                .Where(static m => m.State is InstallState.Ready or InstallState.Loaded && m.Card.Can.HasFlag(Abilities.Text))
                .Select(static m => m.Card.Id.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)]
            : [];

    public static string? PreferredLocalModel(DeviceView? device)
    {
        var installed = InstalledLocalModels(device);
        return installed.Length > 0 ? installed[0] : null;
    }

    public static string InferProviderFromCredential(string credential)
        => credential.StartsWith("sk-ant-", StringComparison.OrdinalIgnoreCase) ? "anthropic"
            : credential.StartsWith("sk-or-", StringComparison.OrdinalIgnoreCase) ? "openrouter"
            : credential.StartsWith("AIza", StringComparison.Ordinal) ? "google" : "openai";

    public static ModelId DefaultModelForProvider(string provider)
    {
        var parsed = Enum.TryParse<AiProvider>(provider, ignoreCase: true, out var p) ? p : AiProvider.OpenAI;
        var card = KnownModels.All.FirstOrDefault(c => c.Provider == parsed && c.Can.HasFlag(Abilities.Tools) && c.Tier == Tier.Balanced)
            ?? KnownModels.All.FirstOrDefault(c => c.Provider == parsed && c.Can.HasFlag(Abilities.Tools))
            ?? KnownModels.Gpt54;
        return card.Id;
    }

    public static AppBundle BuildBundle(Type compiledType) => AppBundle.FromScreen<InoApp>(
        "ino",
        "3.6.0",
        description: "Chat with friends, DMs, encrypted rooms, squads and agents, with @Ino, your universal OS agent, pinned first.",
        operations:
        [
            new("open", "Show Chat with @Ino pinned first."),
            new("send", "Send a message to Ino's conversation."),
            new("retry", "Regenerate the last reply."),
            new("stop", "Stop the running turn."),
            new("smart", "Turn smart mode on or off."),
            new("use-local", "Bind a locally detected Ollama model."),
            new("choose-model", "Switch the conversation model, and optionally pin it as the Chat default."),
            new("save-provider", "Save a cloud provider credential to the brain's Secure store."),
            new("connect-db", "Connect a PostgreSQL database via connection string."),
            new("query-db", "Execute a read-only SQL query against the connected database."),
            new("new", "Start a new conversation."),
            new("new-conversation", "Alias for new."),
            new("switch-conversation", "Switch to an existing conversation."),
            new("chats", "Show or hide the recent conversations list."),
            new("toggle-devui", "Toggle DevUI flag."),
            new("make", "Apply a sentence to the focused app, or Scratch."),
            new("link", "Post a pasted workspace link: its app, opaque input and text."),
            new("open-drawer", "Open an artifact, micro-app, or code orchestration run in the inline right-hand drawer."),
            new("close-drawer", "Close the inline artifact drawer."),
            new("drawer-tab", "Switch the inline artifact drawer tab between preview, diff, and logs."),
            new("pin-artifact", "Pin the active code orchestration run as a sandboxed app via CrystallizeAsync."),
            new("clear-context", "Clear the active editing context chip above the composer."),
            new("answer-task-ask", "Answer a pending multi-option ITasks Ask prompt from the docked ChoiceCard."),
            new("new-specialist", "Create a new custom specialist bot with handle, least-privilege contracts, and memory scope."),
            new("import-skill", "Import a SKILL.md specialist bot and open its thread in Unified Messenger."),
            new("open-specialist", "Open a custom specialist bot thread (agent-{appId}) inside Unified Messenger."),
            new("specialist-panel", "Show or hide the New Specialist / Import SKILL.md authoring panel."),
        ]) with
    {
        CompiledType = compiledType.AssemblyQualifiedName,
    };
}

internal static partial class InoLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Ino optional dependency '{Target}' was not available.")]
    public static partial void LogOptionalUnavailable(ILogger logger, Exception exception, string target);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ino failed to start turn on conversation '{ConversationKey}'.")]
    public static partial void LogTurnStartFailed(ILogger logger, Exception exception, string conversationKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ino database operation '{Operation}' failed.")]
    public static partial void LogDatabaseFailed(ILogger logger, Exception exception, string operation);

    [LoggerMessage(Level = LogLevel.Error, Message = "Ino failed to save credential for provider '{Provider}'.")]
    public static partial void LogProviderSaveFailed(ILogger logger, Exception exception, string provider);
}
