namespace DigitalBrain.Deployment.Pulumi;

public sealed record PreflightValidationOptions
{
    public required string Environment { get; init; }
    public IReadOnlyList<string> CoreRequiredSettings { get; init; } = [];
    public IReadOnlyList<string> CoreRequiredSecrets { get; init; } = [];
    public IReadOnlyList<string> EnabledIntegrations { get; init; } = [];
    public IntegrationRegistry Registry { get; init; } = new();
    public IReadOnlyDictionary<string, string?> Variables { get; init; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlySet<string>? ExistingVaultSecretNames { get; init; }
    public string? GitHubRepository { get; init; }
    public bool FailOnUnknownIntegration { get; init; } = true;
}

public sealed record PreflightMissingItem(
    string Kind,
    string Scope,
    string Name,
    string VaultSecretName,
    string Command);

public sealed record PreflightValidationResult(
    bool IsValid,
    IReadOnlyList<PreflightMissingItem> MissingItems,
    string MarkdownReport,
    string SummaryMessage,
    TimeSpan Elapsed);
