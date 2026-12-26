namespace IntoChat.Sdk.Tools.Confirmation;

public sealed record ConfirmationRequest(
    string Id,
    string Title,
    string Body,
    string? Subject = null,
    string[]? Options = null,
    int? RecommendedOption = null,
    TimeSpan? Timeout = null,
    string ApproveLabel = "Approve",
    string DenyLabel = "Deny")
{
    public const int MaxIdLength = 128;

    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromMinutes(5);

    public static bool IsValidId(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Length <= MaxIdLength;
}

public sealed record ConfirmationAnswer(
    string Id,
    bool Approved,
    int? SelectedOption = null,
    string? SelectedOptionText = null);

[Signal("confirmation.requested")]
public sealed record ConfirmationRequested(
    ConfirmationRequest Request,
    DateTimeOffset ExpiresAt) : Signal;

[Signal("confirmation.answered")]
public sealed record ConfirmationAnswered(
    ConfirmationAnswer Answer,
    DateTimeOffset At) : Signal;
