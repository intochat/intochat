namespace DigitalBrain.Confirmation;

public enum ConfirmationAction
{
    Delete,

    Move,

    Copy,

    Rename,

    Overwrite,

    Other,
}

public sealed record ConfirmationPlan(
    string Id,
    ConfirmationAction Action,
    bool Destructive,
    string Title,
    string Body,
    string ApproveLabel,
    string DenyLabel,
    string TargetLabel)
{
    public TimeSpan Expiry { get; init; } = ConfirmationRules.DefaultExpiry;

    public bool RequiresPerson { get; init; }

    public string? Kind { get; init; }

    public string? Subject { get; init; }

    public const string SynapseInstallKind = "synapse.install";

    public const string AskKind = "confirmation.ask";

    public const string FolderRootGrantKind = "grant.folder-root";

    public string[] Options { get; init; } = [];

    public int? RecommendedOptionIndex { get; init; }

    public static ConfirmationPlan AskFolderRootConsent(
        string id,
        string folderPath,
        string? toolName = null,
        TimeSpan? expiry = null,
        bool allowReadOnlyOnce = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        var normalized = folderPath.Trim();
        var reason = string.IsNullOrWhiteSpace(toolName)
            ? $"An action needs access to '{normalized}'."
            : $"Tool '{toolName.Trim()}' needs access to '{normalized}'.";
        string[] options = allowReadOnlyOnce
            ? ["Allow once (read-only)", "Allow folder for this session", "Always allow this folder"]
            : ["Allow folder for this session", "Always allow this folder"];
        var body = allowReadOnlyOnce
            ? $"{reason}\n1. Allow once (read-only)\n2. Allow folder for this session (Recommended)\n3. Always allow this folder"
            : $"{reason}\n1. Allow folder for this session (Recommended)\n2. Always allow this folder";
        return Ask(
            id,
            $"Allow access to '{normalized}'?",
            options,
            recommended: allowReadOnlyOnce ? 1 : 0,
            body: body,
            targetLabel: normalized,
            expiry: expiry,
            kind: FolderRootGrantKind,
            subject: normalized);
    }

    public static ConfirmationPlan Ask(
        string id, string question, string[] options, int? recommended = null, string? body = null,
        string? targetLabel = null, TimeSpan? expiry = null, string? kind = null, string? subject = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Length < 2) { throw new ArgumentException("A multi-option ask requires at least two options.", nameof(options)); }
        var normalized = options.Select(o => string.IsNullOrWhiteSpace(o) ? throw new ArgumentException("Every ask option must be non-empty.", nameof(options)) : o.Trim()).ToArray();
        if (recommended is { } rec && (rec < 0 || rec >= normalized.Length)) { throw new ArgumentOutOfRangeException(nameof(recommended), rec, "Recommended option index must reference an entry in options."); }
        return new ConfirmationPlan(
            Id: id.Trim(), Action: ConfirmationAction.Other, Destructive: false, Title: question.Trim(),
            Body: body ?? string.Join("\n", normalized.Select((opt, idx) => idx == recommended ? $"{idx + 1}. {opt} (Recommended)" : $"{idx + 1}. {opt}")),
            ApproveLabel: normalized[recommended ?? 0], DenyLabel: "Cancel",
            TargetLabel: string.IsNullOrWhiteSpace(targetLabel) ? "ask" : targetLabel.Trim())
        {
            Expiry = expiry ?? ConfirmationRules.DefaultExpiry,
            RequiresPerson = true,
            Kind = kind ?? AskKind,
            Subject = subject,
            Options = normalized,
            RecommendedOptionIndex = recommended,
        };
    }
}

public sealed record ConfirmationResult(string PlanId, ConfirmationOutcome Outcome, ConfirmationDenyReason Reason, bool Skipped)
{
    public bool Approved => Outcome == ConfirmationOutcome.Approved;

    public ConfirmationPrincipal? Approver { get; init; }

    public int? SelectedOptionIndex { get; init; }

    public string? SelectedOption { get; init; }
}
