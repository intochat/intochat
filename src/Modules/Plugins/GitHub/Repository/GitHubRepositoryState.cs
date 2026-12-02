using DigitalBrain.Capabilities.Connections;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[GenerateSerializer, Alias("github.repository-state")]
internal sealed record GitHubRepositoryState : ConnectionState
{
    [Id(8)] public long AppId { get; set; }
    [Id(9)] public long InstallationId { get; set; }
    [Id(10)] public long RepositoryId { get; set; }
    [Id(11)] public string Owner { get; set; } = "";
    [Id(12)] public string Name { get; set; } = "";
    [Id(13)] public GitHubPrSummary[] PullRequests { get; set; } = [];
    [Id(14)] public string[] ProcessedDeliveries { get; set; } = [];
    [Id(15)] public DateTimeOffset? LastWebhookAt { get; set; }
    [Id(16)] public string AuthKind { get; set; } = "app";
    [Id(17)] public GitHubIssueSummary[] Issues { get; set; } = [];
    [Id(20)] public string? HookId { get; set; }
    [Id(21)] public long? BrokerInstallationId { get; set; }
    [Id(22)] public long? RepositoryHookId { get; set; }
    [Id(23)] public string? HookUrl { get; set; }
}
