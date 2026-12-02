using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Built-in canonical Behavior Scripts (with paired plain-English <c>.feature</c> specifications),
/// template generator for new behaviors, and deterministic SHA-256 digest helpers.
/// </summary>
public static class CreatorBehaviorCatalog
{
    public const string DefaultRouterId = "ino/ino-router";
    public const string DefaultReplyId = "ino/ino-reply";
    public const string DefaultMemoryConsolidatorId = "ino/memory-consolidator";
    public const string NewBehaviorTemplateScript = "new-behavior-template.cs";

    public static string ComputeSha256(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }

    public static string ComputeBundleDigest(
        string handle,
        string version,
        IReadOnlyList<CreatorBehaviorEntry> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(entries);

        var sb = new StringBuilder(512);
        sb.Append(handle).Append('|').Append(version);
        foreach (var entry in entries.OrderBy(static e => e.ScriptId, StringComparer.Ordinal))
        {
            sb.Append('|').Append(entry.ScriptId)
              .Append(':').Append(entry.FeatureText)
              .Append(':').Append(entry.CSharpSource);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static readonly Lazy<CreatorBehaviorEntry[]> CachedBuiltIns = new(CreateBuiltInBehaviors);

    public static CreatorBehaviorEntry[] BuiltInBehaviors()
        => CachedBuiltIns.Value;

    private static CreatorBehaviorEntry[] CreateBuiltInBehaviors()
    {
        var routerSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.RouterScript);
        var replySource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.ReplyScript);
        var consolidatorSource = InoBehaviorScripts.ReadSource(InoBehaviorScripts.MemoryConsolidatorScript);

        return
        [
            BuildEntry(
                scriptId: DefaultRouterId,
                displayName: "ino-router",
                experienceId: "ino",
                origin: "builtin",
                featureText: InoRouterFeature,
                csharpSource: routerSource),
            BuildEntry(
                scriptId: DefaultReplyId,
                displayName: "ino-reply",
                experienceId: "ino",
                origin: "builtin",
                featureText: InoReplyFeature,
                csharpSource: replySource),
            BuildEntry(
                scriptId: DefaultMemoryConsolidatorId,
                displayName: "memory-consolidator",
                experienceId: "ino",
                origin: "builtin",
                featureText: MemoryConsolidatorFeature,
                csharpSource: consolidatorSource),
        ];
    }

    public static CreatorBehaviorEntry CreateDraft(string? requestedId, string? experienceId, int existingCount)
    {
        var suffix = string.Create(CultureInfo.InvariantCulture, $"behavior-{existingCount + 1}");
        var scriptId = string.IsNullOrWhiteSpace(requestedId)
            ? $"custom/{suffix}"
            : requestedId.Trim();
        var expId = string.IsNullOrWhiteSpace(experienceId)
            ? (scriptId.Contains('/', StringComparison.Ordinal) ? scriptId[..scriptId.IndexOf('/', StringComparison.Ordinal)] : "custom")
            : experienceId.Trim();
        var displayName = scriptId.Contains('/', StringComparison.Ordinal)
            ? scriptId[(scriptId.LastIndexOf('/') + 1)..]
            : scriptId;

        return BuildEntry(
            scriptId: scriptId,
            displayName: displayName,
            experienceId: expId,
            origin: "draft",
            featureText: NewBehaviorFeatureTemplate(displayName),
            csharpSource: InoBehaviorScripts.ReadSource(NewBehaviorTemplateScript),
            hasUnsavedEdits: true);
    }

    public static CreatorBehaviorEntry[] MergeCatalog(
        IReadOnlyList<CreatorBehaviorEntry> existing,
        IReadOnlyList<BehaviorScriptManifest> mounted,
        IReadOnlyList<SavedScript> saved)
    {
        var byId = new Dictionary<string, CreatorBehaviorEntry>(StringComparer.Ordinal);
        foreach (var entry in BuiltInBehaviors())
        {
            byId[entry.ScriptId] = entry;
        }

        foreach (var prev in existing)
        {
            if (prev.Origin == "draft" || prev.HasUnsavedEdits)
            {
                byId[prev.ScriptId] = prev;
            }
            else if (byId.TryGetValue(prev.ScriptId, out var builtin))
            {
                byId[prev.ScriptId] = prev with
                {
                    Origin = builtin.Origin,
                    IsMounted = false,
                    MountStatus = null,
                    MountedSha256 = null,
                    LastError = null,
                    ProcessedCount = 0,
                };
            }
        }

        foreach (var s in saved)
        {
            if (string.IsNullOrWhiteSpace(s.Name)) { continue; }
            var id = s.Name.Trim();
            if (byId.TryGetValue(id, out var existingEntry))
            {
                if (!existingEntry.HasUnsavedEdits && string.IsNullOrWhiteSpace(existingEntry.CSharpSource))
                {
                    byId[id] = BuildEntry(id, s.Title, "saved", "saved", DefaultSpecForScript(id, s.Title, s.Summary), s.Source);
                }
                continue;
            }

            var display = string.IsNullOrWhiteSpace(s.Title) ? id : s.Title;
            byId[id] = BuildEntry(
                scriptId: id,
                displayName: display,
                experienceId: "saved",
                origin: "saved",
                featureText: DefaultSpecForScript(id, display, s.Summary),
                csharpSource: s.Source);
        }

        foreach (var m in mounted)
        {
            if (string.IsNullOrWhiteSpace(m.ScriptId)) { continue; }
            if (byId.TryGetValue(m.ScriptId, out var current))
            {
                byId[m.ScriptId] = current with
                {
                    IsMounted = true,
                    MountStatus = m.Status,
                    MountedSha256 = m.Sha256,
                    ScopedContracts = m.ScopedContracts.Length > 0 ? m.ScopedContracts : current.ScopedContracts,
                    SubscribedSignals = m.SubscribedSignals.Length > 0 ? m.SubscribedSignals : current.SubscribedSignals,
                    LastError = m.LastError,
                    ProcessedCount = m.ProcessedCount,
                    ExperienceId = string.IsNullOrWhiteSpace(m.ExperienceId) ? current.ExperienceId : m.ExperienceId,
                };
            }
            else
            {
                var display = m.ScriptId.Contains('/', StringComparison.Ordinal)
                    ? m.ScriptId[(m.ScriptId.LastIndexOf('/') + 1)..]
                    : m.ScriptId;
                var stubSource = BuildStubSourceForMounted(m);
                byId[m.ScriptId] = new CreatorBehaviorEntry(
                    ScriptId: m.ScriptId,
                    DisplayName: display,
                    ExperienceId: string.IsNullOrWhiteSpace(m.ExperienceId) ? "mounted" : m.ExperienceId,
                    Origin: "mounted",
                    FeatureText: DefaultSpecForMounted(m),
                    CSharpSource: stubSource,
                    Sha256: m.Sha256,
                    ScopedContracts: m.ScopedContracts,
                    SubscribedSignals: m.SubscribedSignals,
                    PersonOnlyCalls: [],
                    IsValid: m.Status != BehaviorMountStatus.Faulted,
                    ValidationErrors: string.IsNullOrWhiteSpace(m.LastError) ? [] : [m.LastError],
                    IsMounted: true,
                    MountStatus: m.Status,
                    MountedSha256: m.Sha256,
                    LastError: m.LastError,
                    ProcessedCount: m.ProcessedCount);
            }
        }

        return [.. byId.Values.OrderBy(static e => OriginOrder(e.Origin)).ThenBy(static e => e.ScriptId, StringComparer.Ordinal)];
    }

    public static CreatorBehaviorEntry BuildEntry(
        string scriptId,
        string displayName,
        string experienceId,
        string origin,
        string featureText,
        string csharpSource,
        BehaviorCapabilities? capabilities = null,
        bool hasUnsavedEdits = false)
    {
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource, capabilities);
        var sha = capabilities?.Sha256 ?? ComputeSha256(csharpSource);
        var contracts = capabilities?.ScopedContracts ?? [.. summary.Capabilities];
        var signals = capabilities?.SubscribedSignals ?? [.. summary.Triggers];
        var personOnly = capabilities?.PersonOnlyCalls ?? [];
        var isValid = capabilities?.IsValid ?? !string.IsNullOrWhiteSpace(csharpSource);
        var errors = capabilities?.ValidationErrors ?? (string.IsNullOrWhiteSpace(csharpSource) ? ["Behavior script source cannot be empty."] : []);

        return new CreatorBehaviorEntry(
            ScriptId: scriptId,
            DisplayName: displayName,
            ExperienceId: experienceId,
            Origin: origin,
            FeatureText: featureText,
            CSharpSource: csharpSource,
            Sha256: sha,
            ScopedContracts: contracts,
            SubscribedSignals: signals,
            PersonOnlyCalls: personOnly,
            IsValid: isValid,
            ValidationErrors: errors,
            HasUnsavedEdits: hasUnsavedEdits);
    }

    private static int OriginOrder(string origin) => origin switch
    {
        "builtin" => 0,
        "mounted" => 1,
        "draft" => 2,
        "saved" => 3,
        _ => 4,
    };

    private static string DefaultSpecForScript(string scriptId, string title, string summary) =>
        $"""
        Feature: {title}
          {(string.IsNullOrWhiteSpace(summary) ? $"Deterministic behavior specification for {scriptId}." : summary)}

          Scenario: Behavior compiles and passes capability inspection
            Given a clean DigitalBrain TestOS
            Then script is valid
        """;

    private static string DefaultSpecForMounted(BehaviorScriptManifest manifest)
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

    private static string BuildStubSourceForMounted(BehaviorScriptManifest manifest)
    {
        var sigs = manifest.SubscribedSignals.Length > 0 ? string.Join(", ", manifest.SubscribedSignals) : "(none)";
        var caps = manifest.ScopedContracts.Length > 0 ? string.Join(", ", manifest.ScopedContracts) : "(none)";
        return $"""
            // Mounted behavior '{manifest.ScriptId}' (SHA-256: {manifest.Sha256})
            // Scoped contracts: {caps}
            // Subscribed signals: {sigs}
            """;
    }

    private static string NewBehaviorFeatureTemplate(string name) =>
        $"""
        Feature: {name} Behavior
          Plain-English Reqnroll specification executed deterministically over TestOS.

          Scenario: User message triggers direct assistant reply request
            Given a clean DigitalBrain TestOS
            When user posts "Hello {name}!" in conversation "main"
            Then signal "conversation.direct-reply-requested" is journaled
        """;

    private const string InoRouterFeature = """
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

    private const string InoReplyFeature = """
        Feature: Default Ino Reply Behavior
          Streams LLM deltas into the target conversation when DirectAssistantReplyRequested arrives.

          Background:
            Given a clean DigitalBrain TestOS
            And Default Ino behaviors are active

          Scenario: Direct assistant reply request streams completion and journals reply
            When DirectAssistantReplyRequested is published for "Hello Ino!" in conversation "main"
            Then conversation "main" has an assistant reply containing "Echo: Hello Ino!"
            And signal "conversation.assistant-reply-posted" is journaled
        """;

    private const string MemoryConsolidatorFeature = """
        Feature: Memory Consolidator Behavior
          Records conversation episodes and extracts explicit Fact declarations into owner memory.

          Background:
            Given a clean DigitalBrain TestOS
            And Default Ino behaviors are active

          Scenario: Assistant reply is consolidated as a memory episode and fact
            When AssistantReplyPosted is published with "Fact: Creator uses Reqnroll Gherkin specs" in conversation "main"
            Then memory contains episode "Fact: Creator uses Reqnroll Gherkin specs"
            And memory contains fact "Creator uses Reqnroll Gherkin specs"
        """;
}
