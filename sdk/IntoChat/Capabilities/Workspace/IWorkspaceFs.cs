using System.ComponentModel;
using IntoChat.Contracts;

namespace IntoChat.Modules.Infrastructure.Workspace;

[GenerateSerializer, Alias("workspace.fs.read-result")]
public sealed record WorkspaceFileReadResult(
    [property: Id(0)] string Path,
    [property: Id(1)] bool IsBinary,
    [property: Id(2)] long ByteCount,
    [property: Id(3)] string? HeaderSummary,
    [property: Id(4)] string? Guidance,
    [property: Id(5)] string Content,
    [property: Id(6)] int TotalLines,
    [property: Id(7)] int StartLine,
    [property: Id(8)] int ReturnedLines,
    [property: Id(9)] bool Truncated)
{
    public WorkspaceFileReadResult() : this("", false, 0, null, null, "", 0, 0, 0, false) { }
}

[GenerateSerializer, Alias("workspace.fs.edit-result")]
public sealed record WorkspaceFileEditResult(
    [property: Id(0)] string Path,
    [property: Id(1)] int Replacements,
    [property: Id(2)] string DiffPreview)
{
    public WorkspaceFileEditResult() : this("", 0, "") { }
}

[GenerateSerializer, Alias("workspace.fs.grep-match")]
public sealed record WorkspaceGrepMatch(
    [property: Id(0)] string Path,
    [property: Id(1)] int LineNumber,
    [property: Id(2)] string LineText)
{
    public WorkspaceGrepMatch() : this("", 0, "") { }
}

[GenerateSerializer, Alias("workspace.fs.grep-result")]
public sealed record WorkspaceGrepResult(
    [property: Id(0)] WorkspaceGrepMatch[] Matches,
    [property: Id(1)] bool Truncated,
    [property: Id(2)] string Engine)
{
    public WorkspaceGrepResult() : this([], false, "") { }
}

[NeuronAlias("fs"), DefaultNeuronType("fs"), DefaultNeuronKey(DefaultKey)]
[Description("Workspace filesystem operations confined to consented host roots.")]
public interface IWorkspaceFs
{
    const string DefaultKey = "local";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    [Description("Read UTF-8 text lines from a file inside consented roots, or detect binary files with CLI inspection guidance.")]
    Task<WorkspaceFileReadResult> Read(
        string path,
        int? startLine = null,
        int? lineCount = null,
        string? encoding = null,
        CancellationToken cancellationToken = default);

    [Description("Create or overwrite a UTF-8 text file inside consented roots.")]
    Task<string> Write(
        string path,
        string content,
        bool createDirs = false,
        CancellationToken cancellationToken = default);

    [Description("Apply an exact-match replacement inside a file inside consented roots and return a unified diff preview.")]
    Task<WorkspaceFileEditResult> Edit(
        string path,
        string oldText,
        string newText,
        bool replaceAll = false,
        CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    [Description("Find files matching a glob pattern inside consented roots while honoring .gitignore and hard-deny rules.")]
    Task<string[]> Glob(
        string pattern,
        string? root = null,
        CancellationToken cancellationToken = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    [Description("Search file contents by regex pattern inside consented roots using ripgrep with a streaming C# fallback.")]
    Task<WorkspaceGrepResult> Grep(
        string pattern,
        string? path = null,
        string? glob = null,
        int maxMatches = 100,
        CancellationToken cancellationToken = default);
}
