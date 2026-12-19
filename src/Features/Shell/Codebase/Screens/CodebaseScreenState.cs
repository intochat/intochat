using System.Text.Json.Serialization;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Session;

namespace IntoChat.OS.Apps.Codebase;

[Signal("codebase.open")]
public sealed record CodebaseOpen(string Repository = "", string? SolutionPath = null, string? Value = null) : Signal;

[Signal("codebase.select")]
public sealed record CodebaseSelect(string Kind, string? Path = null, int? Line = null, string? SymbolId = null, string? Symbol = null, string? Detail = null) : Signal;

[Signal("codebase.expand")]
public sealed record CodebaseExpand(string Path, bool IsExpanded) : Signal;

[Signal("codebase.search")]
public sealed record CodebaseSearch(string Query) : Signal;

[Signal("codebase.refresh")]
public sealed record CodebaseRefresh : Signal;

[Signal("codebase.trash")]
public sealed record CodebaseTrash(string? Path = null) : Signal;

[Signal("codebase.cancel-task")]
public sealed record CodebaseCancelTask(string WorkId, string? Reason = null) : Signal;

[Signal("codebase.complete-task")]
public sealed record CodebaseCompleteTask(string WorkId) : Signal;

[Signal("codebase.select-task")]
public sealed record CodebaseSelectTask(string WorkId) : Signal;

[Signal("codebase.gi-feedback")]
public sealed record CodebaseGiFeedback(
    string? TurnId = null,
    string? Domain = null,
    string? ContextText = null,
    string? Action = null,
    double Score = 1.0) : Signal;

[GenerateSerializer, Alias("codebase.screen-state")]
public sealed record CodebaseScreenState(
    [property: Id(0)] string Status = "",
    [property: Id(1)] string? Repository = null,
    [property: Id(2)] string? SolutionPath = null,
    [property: Id(3)] string[] TreeFiles = null!,
    [property: Id(4)] string[] ExpandedPaths = null!,
    [property: Id(5)] CodebaseSelection Selection = null!,
    [property: Id(6)] CodebaseTaskItem[] Tasks = null!,
    [property: Id(7)] CodebaseSymbolHit[] Symbols = null!,
    [property: Id(8)] CodebaseFileLine[] Excerpt = null!,
    [property: Id(9)] string? LastTrashPlanId = null,
    [property: Id(10)] string? LastTrashOutcome = null)
{
    public CodebaseScreenState()
        : this("", null, null, [], [], CodebaseSelection.None, [], [], [], null, null)
    {
    }

    [Id(11)] public GiTurnReceipt[] RecentGiReceipts { get; init; } = [];
    [Id(12)] public string? LastOutcomeStatus { get; init; }

    public CodebaseScreenState Snapshot(CodebaseSessionInfo info)
        => this with
        {
            Repository = info.Repository,
            SolutionPath = info.SolutionPath,
            TreeFiles = info.TreeNodes ?? [],
            ExpandedPaths = info.ExpandedPaths ?? [],
            Selection = info.Selection ?? CodebaseSelection.None,
            Tasks = info.Tasks ?? [],
            RecentGiReceipts = info.RecentGiReceipts ?? [],
        };
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CodebaseScreenState))]
[JsonSerializable(typeof(CodebaseOpen))]
[JsonSerializable(typeof(CodebaseSelect))]
[JsonSerializable(typeof(CodebaseExpand))]
[JsonSerializable(typeof(CodebaseSearch))]
[JsonSerializable(typeof(CodebaseRefresh))]
[JsonSerializable(typeof(CodebaseTrash))]
[JsonSerializable(typeof(CodebaseCancelTask))]
[JsonSerializable(typeof(CodebaseCompleteTask))]
[JsonSerializable(typeof(CodebaseSelectTask))]
[JsonSerializable(typeof(CodebaseGiFeedback))]
[JsonSerializable(typeof(GiTurnReceipt))]
[JsonSerializable(typeof(GiTurnReceipt[]))]
public sealed partial class CodebaseScreenJsonContext : JsonSerializerContext;
