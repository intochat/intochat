using System.IO.Compression;
using System.Text;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps;

internal sealed record AppPackageImportResult(
    bool Succeeded,
    string Alias,
    IReadOnlyDictionary<string, string> Files,
    IReadOnlyList<string> Errors,
    string? SkillTitle = null,
    BehaviorMountResult? MountResult = null);

internal static class AppPackageArchive
{
    public const int MaxArchiveBytes = 4 * 1024 * 1024;
    public const int MaxEntryCount = 32;
    public const int MaxSidecarChars = 65_536;

    private static IReadOnlyDictionary<string, string> CodeFiles(IReadOnlyDictionary<string, string> files)
        => files.Where(file => file.Key.EndsWith(".cs", StringComparison.Ordinal)).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);

    public static byte[] ExportZip(string alias, IReadOnlyDictionary<string, string> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(files);
        var portable = AppPackageArchiveHelpers.FilterPortableFiles(files);
        if (CodeFiles(portable).Count == 0) { throw new ArgumentException($"Cannot export '{alias}': package contains no .cs source files.", nameof(files)); }
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in portable.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
            {
                using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
                using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(content);
            }
        }
        return ms.ToArray();
    }

    public static async Task ExportToDirectoryAsync(string alias, string directoryPath, IReadOnlyDictionary<string, string> files, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(files);
        var portable = AppPackageArchiveHelpers.FilterPortableFiles(files);
        if (CodeFiles(portable).Count == 0) { throw new ArgumentException($"Cannot export '{alias}': package contains no .cs source files.", nameof(files)); }
        var fullDir = Path.GetFullPath(directoryPath);
        Directory.CreateDirectory(fullDir);
        foreach (var (name, content) in portable)
        {
            ct.ThrowIfCancellationRequested();
            string destPath;
            try { destPath = PathConfinement.ResolveUnder(fullDir, name, refuseLinks: true); }
            catch (ConfinementDenied denied) { throw new InvalidDataException($"Unsafe export entry path '{name}'.", denied); }
            await File.WriteAllTextAsync(destPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
        }
    }

    public static async Task<AppPackageImportResult> ImportZipAsync(byte[] archiveBytes, IBehaviorHost? behaviorHost = null, string? aliasOverride = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(archiveBytes);
        if (archiveBytes.Length == 0 || archiveBytes.Length > MaxArchiveBytes)
        {
            return new(false, aliasOverride ?? "", new Dictionary<string, string>(), [$"Archive size must be between 1 and {MaxArchiveBytes} bytes."]);
        }
        Dictionary<string, string> extracted;
        try { extracted = AppPackageArchiveHelpers.ExtractZipEntries(archiveBytes, MaxEntryCount, MaxSidecarChars); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            return new(false, aliasOverride ?? "", new Dictionary<string, string>(), [ex.Message]);
        }
        return await VerifyAndDeployFilesAsync(extracted, behaviorHost, aliasOverride, ct).ConfigureAwait(false);
    }

    public static async Task<AppPackageImportResult> ImportFromDirectoryAsync(string directoryPath, IBehaviorHost? behaviorHost = null, string? aliasOverride = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        var fullDir = Path.GetFullPath(directoryPath);
        if (!Directory.Exists(fullDir))
        {
            return new(false, aliasOverride ?? "", new Dictionary<string, string>(), [$"Directory '{directoryPath}' does not exist."]);
        }
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var filePath in Directory.EnumerateFiles(fullDir, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(filePath);
            if (!AppPackageArchiveHelpers.IsAllowedPackageFileName(name)) { continue; }
            var content = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct).ConfigureAwait(false);
            if (content.Length > MaxSidecarChars)
            {
                return new(false, aliasOverride ?? "", new Dictionary<string, string>(), [$"File '{name}' exceeds the {MaxSidecarChars}-character cap."]);
            }
            files[AppPackageArchiveHelpers.CanonicalSidecarOrCodeName(name)] = content;
        }
        var defaultAlias = aliasOverride ?? Path.GetFileName(fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return await VerifyAndDeployFilesAsync(files, behaviorHost, defaultAlias, ct).ConfigureAwait(false);
    }

    public static async Task<AppPackageImportResult> VerifyAndDeployFilesAsync(
        IReadOnlyDictionary<string, string> rawFiles, IBehaviorHost? behaviorHost = null, string? aliasOverride = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rawFiles);
        ct.ThrowIfCancellationRequested();
        var files = AppPackageArchiveHelpers.FilterPortableFiles(rawFiles);
        var code = CodeFiles(files);
        if (code.Count == 0) { return new(false, aliasOverride ?? "", files, ["Imported package contains no .cs source files."]); }
        var inferredAlias = AppPackageArchiveHelpers.InferStateAlias(code.Values);
        var alias = !string.IsNullOrWhiteSpace(inferredAlias) ? inferredAlias! : (aliasOverride?.Trim() ?? "");
        if (string.IsNullOrWhiteSpace(alias)) { return new(false, "", files, ["Could not determine unit [State(\"<alias>\")] from .cs source files."]); }
        var skillTitle = files.TryGetValue(AppPackageArchiveHelpers.SkillFileName, out var skillMd) && !string.IsNullOrWhiteSpace(skillMd)
            ? AppPackageArchiveHelpers.ExtractSkillTitle(alias, skillMd) : null;
        BehaviorMountResult? mountResult = null;
        if (behaviorHost is not null)
        {
            var csharpSource = string.Join("\n\n", code.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => kv.Value));
            mountResult = await behaviorHost.Mount(alias, csharpSource, CanonicalSha256.Hex(csharpSource), ct: ct).ConfigureAwait(false);
            if (!mountResult.Succeeded) { return new(false, alias, files, mountResult.Errors, skillTitle, mountResult); }
        }
        return new(true, alias, files, [], skillTitle, mountResult);
    }
}
