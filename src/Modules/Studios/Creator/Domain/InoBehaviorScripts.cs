using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps.Creator;

public static class InoBehaviorScripts
{
    public const string ExperienceId = "ino";

    public const string RouterScriptId = "ino/ino-router";
    public const string InfraScriptId = "ino/ino-infra";
    public const string MemoryImportScriptId = "ino/ino-memory-import";

    public const string RouterScript = "ino-router.cs";
    public const string InfraScript = "ino-infra.cs";
    public const string MemoryImportScript = "ino-memory-import.cs";

    private static readonly ConcurrentDictionary<Assembly, byte> ResourceAssemblies = new();

    private static readonly string[] RetiredScriptIds =
    [
        "ino/ino-reply",
        "ino/memory-consolidator",
        "ino/ino-call-orchestrator",
        "ino/ino-recordings-import",
        MemoryImportScriptId,
    ];

    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        RouterScript,
        InfraScript,
    ];

    public static IReadOnlyList<(string ScriptId, string FileName)> DefaultScripts { get; } =
    [
        (RouterScriptId, RouterScript),
        (InfraScriptId, InfraScript),
    ];

    public static void RegisterResourceAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ResourceAssemblies.TryAdd(assembly, 0);
    }

    public static string ReadSource(string scriptFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptFileName);
        var suffix = "." + scriptFileName.Trim();
        foreach (var assembly in EnumerateCandidateAssemblies())
        {
            var resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (resourceName is null) { continue; }
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new FileNotFoundException($"Embedded behavior script stream '{resourceName}' could not be opened.", scriptFileName);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        throw new FileNotFoundException($"Embedded behavior script '{scriptFileName}' was not found.", scriptFileName);
    }

    private static IEnumerable<Assembly> EnumerateCandidateAssemblies()
    {
        yield return typeof(InoBehaviorScripts).Assembly;
        foreach (var assembly in ResourceAssemblies.Keys)
        {
            yield return assembly;
        }
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name;
            if (name is not null && (name.StartsWith("IntoChat.", StringComparison.Ordinal) || name.StartsWith("DigitalBrain", StringComparison.Ordinal)))
            {
                yield return assembly;
            }
        }
    }

    public static string DefaultFeatureFor(string scriptId) => scriptId switch
    {
        RouterScriptId => CreatorBehaviorTemplates.InoRouterFeatureText,
        InfraScriptId => """
            Feature: Default Ino Infrastructure Skill
              Scenario: Infrastructure database creation request creates database and replies
                Given a clean DigitalBrain TestOS
                And Default Ino behaviors are active
                When user posts "/experience infra create sqlite database analytics" in conversation "main"
                Then signal "conversation.experience-routed" is journaled
            """,
        MemoryImportScriptId => """
            Feature: Default Ino Unified SQLite Memory Import Skill
              Scenario: Uploaded Calendar or Plaud SQLite database triggers recognizer and per-memory grain importer
                Given a clean DigitalBrain TestOS
                Then script is valid
            """,
        _ => string.Empty,
    };

    public static async Task EnsureDefaultBehaviorsMountedAsync(
        IBehaviorHost host,
        CancellationToken ct = default,
        Func<string, ISkill?>? skillResolver = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        var log = logger ?? NullLogger.Instance;
        var mounted = await host.ListMounted(ct);
        var mountedById = mounted.ToDictionary(static m => m.ScriptId, StringComparer.Ordinal);
        foreach (var retiredId in RetiredScriptIds)
        {
            if (mountedById.ContainsKey(retiredId)) { await host.Unmount(retiredId, ct); }
        }
        foreach (var (scriptId, fileName) in DefaultScripts)
        {
            await EnsureScriptMountedAsync(host, mountedById, scriptId, fileName, skillResolver, log, ct);
        }
    }

    private static async Task EnsureScriptMountedAsync(
        IBehaviorHost host,
        Dictionary<string, BehaviorScriptManifest> mountedById,
        string scriptId,
        string fileName,
        Func<string, ISkill?>? skillResolver,
        ILogger log,
        CancellationToken ct)
    {
        var source = ReadSource(fileName);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
        string[] consented;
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
        await SyncOptionalSkillAsync(skillResolver, scriptId, fileName, source, sha256, consented, log, ct);
    }

    private static async Task SyncOptionalSkillAsync(
        Func<string, ISkill?>? skillResolver,
        string scriptId,
        string fileName,
        string source,
        string sha256,
        string[] consented,
        ILogger log,
        CancellationToken ct)
    {
        if (skillResolver?.Invoke(scriptId) is not { } skill) { return; }
        try
        {
            var seed = new SkillInstalledSeed(
                Title: scriptId,
                Summary: $"Default Ino reactive skill ({fileName}).",
                CSharpSource: source,
                FeatureText: DefaultFeatureFor(scriptId),
                Sha256: sha256,
                ConsentedContracts: consented);
            await skill.SyncInstalled(seed, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogWarning(error, "Optional ISkill sync skipped for default behavior '{ScriptId}'.", scriptId);
        }
    }
}
