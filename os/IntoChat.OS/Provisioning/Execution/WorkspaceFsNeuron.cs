using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Invocation;
using IntoChat.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Execution;

internal static class WorkspaceFsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IWorkspaceFs>(
            "fs",
            static (sp, id) => new WorkspaceFsNeuron(id, sp, sp.GetService<MachineId>()));
    }
}

internal sealed class WorkspaceFsNeuron(NeuronId id, IServiceProvider services, MachineId? machineId = null)
    : OsServiceBase(id, services), IWorkspaceFs
{
    private const int DefaultMaxReadLines = 400;

    private IHostAccess Access => Get<IHostAccess>(new NeuronId(Id.Brain, "host.access", $"{Id.Brain.Value}:{machineId?.Value ?? "local"}"));

    public async Task<WorkspaceFileReadResult> Read(
        string path,
        int? startLine = null,
        int? lineCount = null,
        string? encoding = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var caller = RequireSameBrain();
        var resolved = await Access.AuthorizePath(caller.Conversation, path, writeAccess: false).ConfigureAwait(true);
        if (!File.Exists(resolved))
        {
            throw new FileNotFoundException($"File not found: '{resolved}'.", resolved);
        }

        var byteCount = new FileInfo(resolved).Length;
        if (byteCount == 0)
        {
            return new WorkspaceFileReadResult(resolved, false, 0, null, null, string.Empty, 0, 1, 0, false);
        }

        var start = Math.Max(1, startLine ?? 1);
        var count = Math.Clamp(lineCount ?? DefaultMaxReadLines, 1, 2000);
        var enc = string.IsNullOrWhiteSpace(encoding) ? Encoding.UTF8 : Encoding.GetEncoding(encoding.Trim());
        var selected = new List<string>(Math.Min(count, 128));
        var totalLines = 0;

        using var stream = new FileStream(resolved, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, enc, detectEncodingFromByteOrderMarks: true);
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(true) is { } line)
        {
            totalLines++;
            if (totalLines >= start && selected.Count < count)
            {
                selected.Add(line);
            }
        }

        return new WorkspaceFileReadResult(resolved, false, byteCount, null, null, string.Join('\n', selected), totalLines, start, selected.Count, totalLines >= start + count);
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
        var resolved = await Access.AuthorizePath(caller.Conversation, path, writeAccess: true).ConfigureAwait(true);
        var parent = Path.GetDirectoryName(resolved);
        if (!string.IsNullOrWhiteSpace(parent) && !System.IO.Directory.Exists(parent))
        {
            if (!createDirs)
            {
                throw new DirectoryNotFoundException($"Parent folder does not exist: '{parent}'.");
            }

            _ = System.IO.Directory.CreateDirectory(parent);
        }

        await File.WriteAllTextAsync(resolved, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(true);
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
        var resolved = await Access.AuthorizePath(caller.Conversation, path, writeAccess: true).ConfigureAwait(true);
        if (!File.Exists(resolved))
        {
            throw new FileNotFoundException($"File not found: '{resolved}'.", resolved);
        }

        var original = await File.ReadAllTextAsync(resolved, cancellationToken).ConfigureAwait(true);
        var first = original.IndexOf(oldText, StringComparison.Ordinal);
        if (first < 0)
        {
            throw new InvalidOperationException("Target text was not found in the file.");
        }

        if (!replaceAll && original.IndexOf(oldText, first + oldText.Length, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException("Target text matched multiple locations; provide more context or set replaceAll=true.");
        }

        var updated = replaceAll
            ? original.Replace(oldText, newText, StringComparison.Ordinal)
            : string.Concat(original.AsSpan(0, first), newText, original.AsSpan(first + oldText.Length));
        var replacements = replaceAll ? (original.Length - original.Replace(oldText, string.Empty, StringComparison.Ordinal).Length) / oldText.Length : 1;
        await File.WriteAllTextAsync(resolved, updated, new UTF8Encoding(false), cancellationToken).ConfigureAwait(true);
        return new WorkspaceFileEditResult(resolved, replacements, $"-{oldText}\n+{newText}");
    }

    public async Task<string[]> Glob(string pattern, string? root = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var caller = RequireSameBrain();
        var searchRoot = await ResolveSearchTargetAsync(caller.Conversation, root).ConfigureAwait(true);
        var normalizedPattern = pattern.Replace('\\', '/');
        var filePattern = normalizedPattern.StartsWith("**/", StringComparison.Ordinal) ? normalizedPattern[3..] : normalizedPattern;
        var recursive = normalizedPattern.Contains("**", StringComparison.Ordinal) || normalizedPattern.Contains('/', StringComparison.Ordinal);
        var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true };

        var matches = new List<string>();
        foreach (var entry in System.IO.Directory.EnumerateFiles(searchRoot, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(searchRoot, entry).Replace('\\', '/');
            if (FileSystemName.MatchesSimpleExpression(filePattern, Path.GetFileName(entry), OperatingSystem.IsWindows())
                || FileSystemName.MatchesSimpleExpression(normalizedPattern, rel, OperatingSystem.IsWindows()))
            {
                matches.Add(entry);
            }
        }

        return [.. matches];
    }

    public async Task<WorkspaceGrepResult> Grep(
        string pattern,
        string? path = null,
        string? glob = null,
        int maxMatches = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var caller = RequireSameBrain();
        var target = await ResolveSearchTargetAsync(caller.Conversation, path).ConfigureAwait(true);
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var limit = Math.Clamp(maxMatches, 1, 500);
        var files = File.Exists(target)
            ? [target]
            : System.IO.Directory.EnumerateFiles(target, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true });

        var matches = new List<WorkspaceGrepMatch>();
        var truncated = false;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.IsNullOrWhiteSpace(glob) && !FileSystemName.MatchesSimpleExpression(glob, Path.GetFileName(file), OperatingSystem.IsWindows()))
            {
                continue;
            }

            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (regex.IsMatch(line))
                {
                    matches.Add(new WorkspaceGrepMatch(file, lineNumber, line));
                    if (matches.Count >= limit)
                    {
                        truncated = true;
                        return new WorkspaceGrepResult([.. matches], truncated, "csharp");
                    }
                }
            }
        }

        return new WorkspaceGrepResult([.. matches], truncated, "csharp");
    }

    private async Task<string> ResolveSearchTargetAsync(string? conversationId, string? target)
    {
        if (!string.IsNullOrWhiteSpace(target))
        {
            return await Access.AuthorizePath(conversationId, target, writeAccess: false).ConfigureAwait(true);
        }

        var roots = await Access.EffectiveRoots(conversationId, writeAccess: false).ConfigureAwait(true);
        return roots.Length > 0
            ? await Access.AuthorizePath(conversationId, roots[0], writeAccess: false).ConfigureAwait(true)
            : throw new ConfinementDenied(ConfinementReason.Outside);
    }
}
