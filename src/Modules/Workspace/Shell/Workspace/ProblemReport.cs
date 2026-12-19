namespace IntoChat.OS.Modules.Flutter.Workspace;

[GenerateSerializer, Alias("ui.problem-report")]
internal sealed record ProblemReport(
    [property: Id(0)] string IntentId,
    [property: Id(1)] string WorkspaceId,
    [property: Id(2)] string Message,
    [property: Id(3)] DateTimeOffset ReportedAt);
