using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Apps.Skills;

internal static class EmbeddedScriptReader
{
    public const string InoExperienceId = "ino";
    public const string RouterScriptId = "ino/ino-router";
    public const string InfraScriptId = "ino/ino-infra";
    public const string RouterScriptFile = "ino-router.cs";
    public const string InfraScriptFile = "ino-infra.cs";
    public const string MemoryImportScriptId = "ino/ino-memory-import";

    public static readonly string[] RetiredInoScriptIds =
    [
        "ino/ino-reply",
        "ino/memory-consolidator",
        "ino/ino-call-orchestrator",
        "ino/ino-recordings-import",
        MemoryImportScriptId,
    ];

    public static readonly (string ScriptId, string FileName)[] DefaultInoScripts =
    [
        (RouterScriptId, RouterScriptFile),
        (InfraScriptId, InfraScriptFile),
    ];

    public static string ReadSource(string scriptFileName, Assembly? sourceAssembly = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptFileName);
        var assembly = sourceAssembly ?? typeof(EmbeddedScriptReader).Assembly;
        var suffix = "." + scriptFileName.Trim();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"Embedded behavior script '{scriptFileName}' was not found.", scriptFileName);

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded behavior script stream '{resourceName}' could not be opened.", scriptFileName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string ComputeSha256(string source)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source ?? string.Empty)));
}
