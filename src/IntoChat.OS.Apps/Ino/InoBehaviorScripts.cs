using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Apps.Ino;

/// <summary>
/// Canonical embedded C# Behavior Script sources for Default <c>@Ino</c> under <c>Experiences/Ino/</c>.
/// </summary>
public static class InoBehaviorScripts
{
    public const string ExperienceId = "ino";

    public const string RouterScriptId = "ino/ino-router";
    public const string ReplyScriptId = "ino/ino-reply";
    public const string MemoryConsolidatorScriptId = "ino/memory-consolidator";
    public const string InfraScriptId = "ino/ino-infra";

    public const string RouterScript = "ino-router.cs";
    public const string ReplyScript = "ino-reply.cs";
    public const string MemoryConsolidatorScript = "memory-consolidator.cs";
    public const string InfraScript = "ino-infra.cs";

    public static IReadOnlyList<string> ScriptNames { get; } =
    [
        RouterScript,
        ReplyScript,
        MemoryConsolidatorScript,
        InfraScript,
    ];

    public static IReadOnlyList<(string ScriptId, string FileName)> DefaultScripts { get; } =
    [
        (RouterScriptId, RouterScript),
        (ReplyScriptId, ReplyScript),
        (MemoryConsolidatorScriptId, MemoryConsolidatorScript),
        (InfraScriptId, InfraScript),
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

        foreach (var (scriptId, fileName) in DefaultScripts)
        {
            var source = ReadSource(fileName);
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));

            if (mountedById.TryGetValue(scriptId, out var existing) &&
                string.Equals(existing.Sha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                continue;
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
