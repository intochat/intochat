using IntoChat.State;

namespace IntoChat.Modules.Flutter.Workspace;

[GenerateSerializer, Alias("ui.problem-reports-state")]
[ExportableState]
internal sealed record ProblemReportsState
{
    [Id(0)] public ProblemReport[] Reports { get; init; } = [];
}
