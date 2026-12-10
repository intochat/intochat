using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Canonical embedded C# Behavior Script sources for Default <c>@Ino</c> under <c>Experiences/Ino/</c>.
/// </summary>
public static class InoBehaviorScripts
{
    public const string ExperienceId = "ino";

    public const string RouterScriptId = "ino/ino-router";
    public const string InfraScriptId = "ino/ino-infra";
    public const string MemoryImportScriptId = "ino/ino-memory-import";
    public const string RecordingsImportScriptId = "ino/ino-recordings-import";

    public const string RouterScript = "ino-router.cs";
    public const string InfraScript = "ino-infra.cs";
    public const string MemoryImportScript = "ino-memory-import.cs";
    public const string RecordingsImportScript = "ino-recordings-import.cs";

    private static readonly string[] RetiredScriptIds =
    [
        "ino/ino-reply",
        "ino/memory-consolidator",
        // Calls are orchestrated in-process now: the assistant's turn-taking lives in the LiveKit
        // session host and the transcript is the ai.call-transcript neuron.
        "ino/ino-call-orchestrator",
    ];

    // A mounted script wins: it is either a shipped default from a previous run or one the system
    // authored. A changed default is delivered under a new script id, never over an existing mount.
    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        RouterScript,
        InfraScript,
        MemoryImportScript,
        RecordingsImportScript,
    ];

    public static IReadOnlyList<(string ScriptId, string FileName)> DefaultScripts { get; } =
    [
        (RouterScriptId, RouterScript),
        (InfraScriptId, InfraScript),
        (MemoryImportScriptId, MemoryImportScript),
        (RecordingsImportScriptId, RecordingsImportScript),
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

    public static string DefaultFeatureFor(string scriptId) => scriptId switch
    {
        RouterScriptId => CreatorBehaviorCatalog.InoRouterFeatureText,
        InfraScriptId => """
            Feature: Default Ino Infrastructure Skill
              Scenario: Infrastructure database creation request creates database and replies
                Given a clean DigitalBrain TestOS
                And Default Ino behaviors are active
                When user posts "/experience infra create sqlite database analytics" in conversation "main"
                Then signal "conversation.experience-routed" is journaled
            """,
        MemoryImportScriptId => """
            Feature: Default Ino Calendar SQLite Import Skill
              Scenario: Uploaded calendar SQLite database triggers recognizer and importer
                Given a clean DigitalBrain TestOS
                Then script is valid
            """,
        RecordingsImportScriptId => """
            Feature: Default Ino Recordings SQLite Import Skill
              Scenario: Uploaded Plaud recordings SQLite database triggers recognizer and importer
                Given a clean DigitalBrain TestOS
                Then script is valid
            """,
        _ => string.Empty,
    };

    public static async Task EnsureDefaultBehaviorsMountedAsync(
        IBehaviorHost host,
        CancellationToken ct = default,
        Func<string, ISkill?>? skillResolver = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        var mounted = await host.ListMounted(ct);
        var mountedById = mounted
            .ToDictionary(static m => m.ScriptId, StringComparer.Ordinal);

        foreach (var retiredId in RetiredScriptIds)
        {
            if (mountedById.ContainsKey(retiredId))
            {
                await host.Unmount(retiredId, ct);
            }
        }

        foreach (var (scriptId, fileName) in DefaultScripts)
        {
            var source = ReadSource(fileName);
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
            string[] consented = [];

            if (mountedById.TryGetValue(scriptId, out var existing))
            {
                consented = existing.ScopedContracts;
            }
            else
            {
                var result = await host.Mount(scriptId, source, sha256, experienceId: ExperienceId, ct);
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Failed to mount default Ino behavior '{scriptId}': {string.Join("; ", result.Errors)}");
                }
                consented = result.Manifest?.ScopedContracts ?? [];
            }

            if (skillResolver?.Invoke(scriptId) is { } skill)
            {
                try
                {
                    await skill.SyncInstalled(
                        new SkillInstalledSeed(
                            Title: scriptId,
                            Summary: $"Default Ino reactive skill ({fileName}).",
                            CSharpSource: source,
                            FeatureText: DefaultFeatureFor(scriptId),
                            Sha256: sha256,
                            ConsentedContracts: consented),
                        ct);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Trace.TraceWarning($"Optional ISkill sync skipped for default behavior '{scriptId}': {error.Message}");
                }
            }
        }
    }
}
