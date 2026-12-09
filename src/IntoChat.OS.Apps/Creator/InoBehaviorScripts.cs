using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Canonical embedded C# Behavior Script sources for Default <c>@Ino</c> under <c>Experiences/Ino/</c>.
/// </summary>
public static class InoBehaviorScripts
{
    public const string ExperienceId = "ino";

    public const string RouterScriptId = "ino/ino-router";
    public const string InfraScriptId = "ino/ino-infra";
    public const string CallOrchestratorScriptId = "ino/ino-call-orchestrator";
    public const string MemoryImportScriptId = "ino/ino-memory-import";
    public const string RecordingsImportScriptId = "ino/ino-recordings-import";

    public const string RouterScript = "ino-router.cs";
    public const string InfraScript = "ino-infra.cs";
    public const string CallOrchestratorScript = "ino-call-orchestrator.cs";
    public const string MemoryImportScript = "ino-memory-import.cs";
    public const string RecordingsImportScript = "ino-recordings-import.cs";

    private static readonly string[] RetiredScriptIds =
    [
        "ino/ino-reply",
        "ino/memory-consolidator",
    ];

    // Upgrade a default only while it is still a version this app shipped. A script the system authored
    // (any other digest) wins and is never overwritten.
    private static readonly Dictionary<string, string[]> LegacyShippedSha256 = new(StringComparer.Ordinal)
    {
        [MemoryImportScriptId] = ["F2CAF97402DE6A363EF1546AAA12BECFDBF22F2752FED8A8EEDB83C683A7D9E3"],
        [RecordingsImportScriptId] = ["0C4B777AA40BFD502AC0B7D437D33D292E166B90B15A8BAAA529A74633D342C7"],
    };

    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        RouterScript,
        InfraScript,
        CallOrchestratorScript,
        MemoryImportScript,
        RecordingsImportScript,
    ];

    public static IReadOnlyList<(string ScriptId, string FileName)> DefaultScripts { get; } =
    [
        (RouterScriptId, RouterScript),
        (InfraScriptId, InfraScript),
        (CallOrchestratorScriptId, CallOrchestratorScript),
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

    public static async Task EnsureDefaultBehaviorsMountedAsync(IBehaviorHost host, CancellationToken ct = default)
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

            if (mountedById.TryGetValue(scriptId, out var existing))
            {
                if (string.Equals(existing.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!LegacyShippedSha256.TryGetValue(scriptId, out var legacy) ||
                    !legacy.Contains(existing.Sha256, StringComparer.OrdinalIgnoreCase))
                {
                    // Authored or otherwise newer than this seeder knows: leave it alone.
                    continue;
                }
            }

            var result = await host.Mount(scriptId, source, sha256, experienceId: ExperienceId, ct);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Failed to mount default Ino behavior '{scriptId}': {string.Join("; ", result.Errors)}");
            }
        }
    }
}
