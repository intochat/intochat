using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Infrastructure.Workspace;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

[Neuron("fs")]
internal sealed class HostEdgeWorkspaceFsNeuron(
    HostEdgeRootResolver rootResolver) : Neuron, IWorkspaceFs
{
    private const int DefaultMaxReadLines = 400;

    [ReadOnlyCall, Interleaves]
    public async Task<WorkspaceFileReadResult> Read(
        string path,
        int? startLine = null,
        int? lineCount = null,
        string? encoding = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var caller = RequireSameBrain();
        var resolved = await rootResolver.ResolvePathAsync(Id.Brain.Value, caller.Conversation, path, writeAccess: false, cancellationToken).ConfigureAwait(true);
        try
        {
            return await ReadResolvedFileAsync(resolved, startLine, lineCount, encoding, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            rootResolver.ConsumeReadLeaseIfSingleUse(Id.Brain.Value, caller.Conversation, resolved);
        }
    }

    public async Task<string> Write(
        string path,
        string content,
        bool createDirs = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(content);
        var caller = RequireSameBrain();
        var resolved = await rootResolver.ResolvePathAsync(Id.Brain.Value, caller.Conversation, path, writeAccess: true, cancellationToken).ConfigureAwait(true);
        var parent = Path.GetDirectoryName(resolved);
        if (!string.IsNullOrWhiteSpace(parent) && !Directory.Exists(parent))
        {
            if (!createDirs)
            {
                throw new DirectoryNotFoundException($"Parent folder does not exist: '{parent}'.");
            }

            _ = Directory.CreateDirectory(parent);
        }

        await File.WriteAllTextAsync(resolved, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(true);
        return resolved;
    }

    public async Task<WorkspaceFileEditResult> Edit(
        string path,
        string oldText,
        string newText,
        bool replaceAll = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrEmpty(oldText);
        ArgumentNullException.ThrowIfNull(newText);
        var caller = RequireSameBrain();
        var resolved = await rootResolver.ResolvePathAsync(Id.Brain.Value, caller.Conversation, path, writeAccess: true, cancellationToken).ConfigureAwait(true);
        if (!File.Exists(resolved))
        {
            throw new FileNotFoundException($"File not found: '{resolved}'.", resolved);
        }

        var original = await File.ReadAllTextAsync(resolved, cancellationToken).ConfigureAwait(true);
        var (updated, replacements) = ApplyExactReplacement(original, oldText, newText, replaceAll);
        await File.WriteAllTextAsync(resolved, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(true);
        return new WorkspaceFileEditResult(resolved, replacements, WorkspaceDiffAndGrep.BuildUnifiedDiff(resolved, original, updated));
    }

    [ReadOnlyCall, Interleaves]
    public async Task<string[]> Glob(
        string pattern,
        string? root = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var caller = RequireSameBrain();
        var roots = await rootResolver.GetEffectiveRootsAsync(Id.Brain.Value, caller.Conversation, cancellationToken).ConfigureAwait(true);
        var searchRoot = string.IsNullOrWhiteSpace(root)
            ? (roots.Length > 0 ? roots[0] : throw new ConfinementDenied(ConfinementReason.Outside))
            : await rootResolver.ResolvePathAsync(Id.Brain.Value, caller.Conversation, root, writeAccess: false, cancellationToken).ConfigureAwait(true);
        try
        {
            return WorkspaceGlobMatcher.MatchFiles(searchRoot, pattern, roots, rootResolver.Configuration);
        }
        finally
        {
            rootResolver.ConsumeReadLeaseIfSingleUse(Id.Brain.Value, caller.Conversation, searchRoot);
        }
    }

    [ReadOnlyCall, Interleaves]
    public async Task<WorkspaceGrepResult> Grep(
        string pattern,
        string? path = null,
        string? glob = null,
        int maxMatches = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var caller = RequireSameBrain();
        var roots = await rootResolver.GetEffectiveRootsAsync(Id.Brain.Value, caller.Conversation, cancellationToken).ConfigureAwait(true);
        var target = string.IsNullOrWhiteSpace(path)
            ? (roots.Length > 0 ? roots[0] : throw new ConfinementDenied(ConfinementReason.Outside))
            : await rootResolver.ResolvePathAsync(Id.Brain.Value, caller.Conversation, path, writeAccess: false, cancellationToken).ConfigureAwait(true);
        try
        {
            return await WorkspaceDiffAndGrep.GrepAsync(target, pattern, glob, maxMatches, roots, rootResolver.Configuration, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            rootResolver.ConsumeReadLeaseIfSingleUse(Id.Brain.Value, caller.Conversation, target);
        }
    }

    private static async Task<WorkspaceFileReadResult> ReadResolvedFileAsync(
        string resolved,
        int? startLine,
        int? lineCount,
        string? encodingName,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(resolved))
        {
            throw new FileNotFoundException($"File not found: '{resolved}'.", resolved);
        }

        var byteCount = new FileInfo(resolved).Length;
        if (BinaryInspectionHelper.TryInspectBinaryHeader(resolved, byteCount, encodingName) is { } binary)
        {
            return binary;
        }

        if (byteCount == 0)
        {
            return new WorkspaceFileReadResult(resolved, false, 0, null, null, string.Empty, 0, 1, 0, false);
        }

        return await StreamTextLinesAsync(resolved, byteCount, ResolveEncoding(encodingName), startLine, lineCount, cancellationToken).ConfigureAwait(true);
    }

    private static async Task<WorkspaceFileReadResult> StreamTextLinesAsync(
        string resolved,
        long byteCount,
        Encoding encoding,
        int? startLine,
        int? lineCount,
        CancellationToken cancellationToken)
    {
        var start = Math.Max(1, startLine ?? 1);
        var count = Math.Clamp(lineCount ?? DefaultMaxReadLines, 1, 2000);
        var selected = new List<string>(Math.Min(count, 128));
        var totalLines = 0;

        using var stream = new FileStream(resolved, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true);
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(true) is { } line)
        {
            totalLines++;
            if (totalLines >= start && selected.Count < count)
            {
                selected.Add(line);
            }
        }

        var truncated = totalLines >= start + count;
        return new WorkspaceFileReadResult(resolved, false, byteCount, null, null, string.Join('\n', selected), totalLines, start, selected.Count, truncated);
    }

    private static Encoding ResolveEncoding(string? encodingName)
    {
        if (string.IsNullOrWhiteSpace(encodingName)
            || string.Equals(encodingName, "utf-8", StringComparison.OrdinalIgnoreCase)
            || string.Equals(encodingName, "utf8", StringComparison.OrdinalIgnoreCase))
        {
            return Encoding.UTF8;
        }

        return Encoding.GetEncoding(encodingName.Trim());
    }

    private static (string Updated, int Replacements) ApplyExactReplacement(
        string original,
        string oldText,
        string newText,
        bool replaceAll)
    {
        var firstIndex = original.IndexOf(oldText, StringComparison.Ordinal);
        if (firstIndex < 0)
        {
            throw new InvalidOperationException("Target text was not found in the file.");
        }

        if (!replaceAll)
        {
            var secondIndex = original.IndexOf(oldText, firstIndex + oldText.Length, StringComparison.Ordinal);
            if (secondIndex >= 0)
            {
                throw new InvalidOperationException("Target text matched multiple locations; provide more context or set replaceAll=true.");
            }

            return (string.Concat(original.AsSpan(0, firstIndex), newText, original.AsSpan(firstIndex + oldText.Length)), 1);
        }

        var count = CountOccurrences(original, oldText);
        return (original.Replace(oldText, newText, StringComparison.Ordinal), count);
    }

    private static int CountOccurrences(string source, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
