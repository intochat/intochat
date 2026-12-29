namespace IntoChat.Sdk.Cloud.Compute;

public sealed record RtcTokenRequest(string RoomName, string? ParticipantName, int? TtlSeconds = null);

public sealed record RtcTokenResponse(
    string Token,
    string ServerUrl,
    string RoomName,
    string ParticipantIdentity,
    DateTimeOffset ExpiresAtUtc,
    bool SoftWarningReached,
    DateTimeOffset? ResetAt = null,
    string? PeriodKey = null);
