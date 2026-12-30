using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Cloud.Organisations;

public static class CloudInviteRoutes
{
    public const string InvitesPath = "/organisation/invites";

    public static string RevokePath(Guid inviteId) => $"{InvitesPath}/{inviteId:D}";
}

[GenerateSerializer, Alias("cloud.organisations.invite-result")]
public sealed record CloudInviteResult(
    [property: Id(0)] string EmailMasked,
    [property: Id(1)] Guid? InviteId,
    [property: Id(2)] string Outcome,
    [property: Id(3)] DateTimeOffset? RetryAt);

[GenerateSerializer, Alias("cloud.organisations.pending-invite")]
public sealed record CloudPendingInvite(
    [property: Id(0)] Guid InviteId,
    [property: Id(1)] string EmailMasked,
    [property: Id(2)] string Role,
    [property: Id(3)] DateTimeOffset CreatedAt,
    [property: Id(4)] DateTimeOffset ExpiresAt,
    [property: Id(5)] DateTimeOffset LastSentAt,
    [property: Id(6)] bool LastSendFailed);

public sealed class CloudInviteException(string code, int statusCode, string? message = null)
    : Exception(string.IsNullOrWhiteSpace(message) ? code : message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public interface ICloudInvitePort
{
    Task<CloudInviteResult[]> SendInvitesAsync(string[] emails, string role, CancellationToken ct = default);

    Task<CloudPendingInvite[]> ListPendingInvitesAsync(CancellationToken ct = default);

    Task RevokeInviteAsync(Guid inviteId, CancellationToken ct = default);
}

public sealed record CloudInviteMembersRequest(string[] Emails, string Role);

public sealed record CloudInviteErrorBody(string? Code);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CloudInviteMembersRequest))]
[JsonSerializable(typeof(CloudInviteResult))]
[JsonSerializable(typeof(CloudInviteResult[]))]
[JsonSerializable(typeof(CloudPendingInvite))]
[JsonSerializable(typeof(CloudPendingInvite[]))]
[JsonSerializable(typeof(CloudInviteErrorBody))]
public sealed partial class CloudInviteJsonContext : JsonSerializerContext;

public sealed class CloudInviteHttpClient(HttpClient http) : ICloudInvitePort
{
    private readonly HttpClient _http = http ?? throw new ArgumentNullException(nameof(http));

    public async Task<CloudInviteResult[]> SendInvitesAsync(string[] emails, string role, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(emails);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        using var response = await _http.PostAsJsonAsync(
            CloudInviteRoutes.InvitesPath,
            new CloudInviteMembersRequest(emails, role),
            CloudInviteJsonContext.Default.CloudInviteMembersRequest,
            ct).ConfigureAwait(false);

        await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(
            CloudInviteJsonContext.Default.CloudInviteResultArray,
            ct).ConfigureAwait(false) ?? [];
    }

    public async Task<CloudPendingInvite[]> ListPendingInvitesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(CloudInviteRoutes.InvitesPath, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(
            CloudInviteJsonContext.Default.CloudPendingInviteArray,
            ct).ConfigureAwait(false) ?? [];
    }

    public async Task RevokeInviteAsync(Guid inviteId, CancellationToken ct = default)
    {
        if (inviteId == Guid.Empty)
        {
            throw new CloudInviteException("INVITE_ID_INVALID", 400, "Invite ID is invalid.");
        }

        using var response = await _http.DeleteAsync(CloudInviteRoutes.RevokePath(inviteId), ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) { return; }

        var statusCode = (int)response.StatusCode;
        string? code = null;
        try
        {
            var raw = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = JsonSerializer.Deserialize(raw, CloudInviteJsonContext.Default.CloudInviteErrorBody);
                code = parsed?.Code;
            }
        }
        catch (JsonException)
        {
            // Fall through to status-derived error code.
        }

        code ??= statusCode switch
        {
            401 => "UNAUTHORIZED",
            403 => "FORBIDDEN",
            404 or 501 => "ENDPOINT_UNAVAILABLE",
            409 => "MEMBERSHIP_CONFLICT",
            _ => $"HTTP_{statusCode}",
        };

        throw new CloudInviteException(code, statusCode);
    }
}
