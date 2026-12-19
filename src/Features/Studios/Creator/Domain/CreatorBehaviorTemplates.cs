using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Creator;

internal static class CreatorBehaviorTemplates
{
    public const string InoRouterFeatureText = """
        Feature: Default Ino Router Behavior
          Standing preference rule learning, /experience routing, and direct streaming replies over TestOS.

          Background:
            Given a clean DigitalBrain TestOS
            And Default Ino behaviors are active

          Scenario: Learning a standing preference rule persists it in owner memory
            When user posts "Always use .NET 11 and Reqnroll BDD" in conversation "main"
            Then memory scope "owner" contains owner rule "Always use .NET 11 and Reqnroll BDD"
            And conversation "main" has an assistant reply containing "Remembered standing rule: Always use .NET 11 and Reqnroll BDD"
            And signal "conversation.assistant-reply-posted" is journaled

          Scenario: Experience slash command routes an ExperienceRequestRouted signal
            When user posts "/experience triage Inspect issue #42" in conversation "main"
            Then signal "conversation.experience-routed" is journaled

          Scenario: Direct message produces a streamed assistant reply
            When user posts "Hello Ino!" in conversation "main"
            Then conversation "main" has an assistant reply containing "Echo: Hello Ino!"
            And signal "conversation.assistant-reply-posted" is journaled
        """;

    public static string NewBehaviorFeatureTemplate(string name) =>
        $"""
        Feature: {name} Behavior
          Plain-English Reqnroll specification executed deterministically over TestOS.

          Scenario: User message triggers direct assistant reply request
            Given a clean DigitalBrain TestOS
            When user posts "Hello {name}!" in conversation "main"
            Then signal "conversation.direct-reply-requested" is journaled
        """;

    public static string DefaultSpecForMounted(BehaviorScriptManifest manifest)
    {
        var signalsText = manifest.SubscribedSignals.Length > 0
            ? string.Join('\n', manifest.SubscribedSignals.Select(s => $"    And script subscribes to \"{s}\""))
            : "    Then script is valid";
        return $"""
        Feature: Mounted Behavior ({manifest.ScriptId})
          Mounted in Brain with SHA-256 {manifest.Sha256[..Math.Min(12, manifest.Sha256.Length)]}.

          Scenario: Mounted behavior exposes declared subscriptions
            Given a clean DigitalBrain TestOS
            Then script is valid
        {signalsText}
        """;
    }

    public static string BuildStubSourceForMounted(BehaviorScriptManifest manifest)
    {
        var sigs = manifest.SubscribedSignals.Length > 0 ? string.Join(", ", manifest.SubscribedSignals) : "(none)";
        var caps = manifest.ScopedContracts.Length > 0 ? string.Join(", ", manifest.ScopedContracts) : "(none)";
        var slash = "/";
        return string.Join(
            Environment.NewLine,
            $"{slash}{slash} Mounted behavior '{manifest.ScriptId}' (SHA-256: {manifest.Sha256})",
            $"{slash}{slash} Scoped contracts: {caps}",
            $"{slash}{slash} Subscribed signals: {sigs}");
    }
}
