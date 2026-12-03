using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.DevBox;

[Signal("devbox.roslyn.edits-applied")]
public sealed record DevBoxRoslynEditsApplied(
    string DevBoxKey,
    string? WorktreeId,
    bool Succeeded,
    string[] TouchedFiles,
    int DiagnosticCount,
    DateTimeOffset ObservedAt) : Signal;

[JsonConverter(typeof(JsonStringEnumConverter<DevBoxRoslynEditKind>))]
[GenerateSerializer, Alias("devbox.roslyn.edit-kind")]
public enum DevBoxRoslynEditKind
{
    [JsonStringEnumMemberName("replace-file-text")]
    ReplaceFileText = 0,

    [JsonStringEnumMemberName("add-or-replace-member")]
    AddOrReplaceMember = 1,

    [JsonStringEnumMemberName("remove-member")]
    RemoveMember = 2,

    [JsonStringEnumMemberName("add-using")]
    AddUsing = 3,

    [JsonStringEnumMemberName("create-type-file")]
    CreateTypeFile = 4,

    [JsonStringEnumMemberName("replace-line-range")]
    ReplaceLineRange = 5,
}

[GenerateSerializer, Alias("devbox.roslyn.state")]
public sealed record DevBoxRoslynState(
    [property: Id(0)] string DevBoxKey,
    [property: Id(1)] string? WorktreeId,
    [property: Id(2)] string? SolutionOrProjectPath,
    [property: Id(3)] bool Ready,
    [property: Id(4)] int ProjectCount,
    [property: Id(5)] int DocumentCount,
    [property: Id(6)] int LoadedReferencesCount,
    [property: Id(7)] int ErrorCount,
    [property: Id(8)] int WarningCount,
    [property: Id(9)] long SnapshotVersion,
    [property: Id(10)] string? Detail,
    [property: Id(11)] DateTimeOffset UpdatedAt)
{
    public DevBoxRoslynState() : this("main", null, null, false, 0, 0, 0, 0, 0, 0, null, DateTimeOffset.MinValue) { }
}

[GenerateSerializer, Alias("devbox.roslyn.symbol-hit")]
public sealed record DevBoxSymbolHit(
    [property: Id(0)] string SymbolId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Name,
    [property: Id(3)] string DisplayName,
    [property: Id(4)] string ProjectName,
    [property: Id(5)] string RelativePath,
    [property: Id(6)] int Line)
{
    public DevBoxSymbolHit() : this("", "", "", "", "", "", 0) { }
}

[GenerateSerializer, Alias("devbox.roslyn.outline-item")]
public sealed record DevBoxOutlineItem(
    [property: Id(0)] string SymbolId,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Signature,
    [property: Id(3)] int Line,
    [property: Id(4)] int Depth)
{
    public DevBoxOutlineItem() : this("", "", "", 0, 0) { }
}

[GenerateSerializer, Alias("devbox.roslyn.caller-hit")]
public sealed record DevBoxCallerHit(
    [property: Id(0)] string CallerSymbolId,
    [property: Id(1)] string CallerDisplayName,
    [property: Id(2)] string RelativePath,
    [property: Id(3)] int Line,
    [property: Id(4)] string ProjectName)
{
    public DevBoxCallerHit() : this("", "", "", 0, "") { }
}

[GenerateSerializer, Alias("devbox.roslyn.diagnostic-hit")]
public sealed record DevBoxDiagnosticHit(
    [property: Id(0)] string Id,
    [property: Id(1)] string Severity,
    [property: Id(2)] string Message,
    [property: Id(3)] string RelativePath,
    [property: Id(4)] int Line,
    [property: Id(5)] int Column,
    [property: Id(6)] bool IsSemantic)
{
    public DevBoxDiagnosticHit() : this("", "", "", "", 0, 0, true) { }
}

[GenerateSerializer, Alias("devbox.roslyn.edit")]
public sealed record DevBoxRoslynEdit(
    [property: Id(0)] DevBoxRoslynEditKind Kind,
    [property: Id(1)] string RelativePath,
    [property: Id(2)] string? TypeName = null,
    [property: Id(3)] string? MemberName = null,
    [property: Id(4)] string? NamespaceName = null,
    [property: Id(5)] string? Source = null,
    [property: Id(6)] string? TypeKind = null,
    [property: Id(7)] string? BaseTypes = null,
    [property: Id(8)] int? StartLine = null,
    [property: Id(9)] int? EndLine = null)
{
    public DevBoxRoslynEdit() : this(DevBoxRoslynEditKind.ReplaceFileText, "") { }
}

[GenerateSerializer, Alias("devbox.roslyn.edit-result")]
public sealed record DevBoxRoslynEditResult(
    [property: Id(0)] bool Succeeded,
    [property: Id(1)] string[] TouchedFiles,
    [property: Id(2)] DevBoxDiagnosticHit[] Diagnostics,
    [property: Id(3)] string Diff,
    [property: Id(4)] string? Detail = null)
{
    public DevBoxRoslynEditResult() : this(false, [], [], "", null) { }
}

[NeuronAlias("devbox.roslyn"), DefaultNeuronType("devbox.roslyn")]
public interface IRoslynSolution
{
    [ReadOnlyCall] Task<DevBoxRoslynState> State(CancellationToken ct = default);
    [ReadOnlyCall] Task<DevBoxSymbolHit[]> SearchSymbols(string query, int limit = 50, CancellationToken ct = default);
    [ReadOnlyCall] Task<DevBoxOutlineItem[]> Outline(string relativePath, CancellationToken ct = default);
    [ReadOnlyCall] Task<DevBoxCallerHit[]> CallersOf(string symbolId, int limit = 50, CancellationToken ct = default);
    [ReadOnlyCall] Task<DevBoxDiagnosticHit[]> Diagnostics(string? relativePath = null, string? projectName = null, int limit = 100, CancellationToken ct = default);
    Task<DevBoxRoslynEditResult> ApplyEdits(DevBoxRoslynEdit[] edits, CancellationToken ct = default);
}
