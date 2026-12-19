using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubAuthBinder
{
    public static string NormalizeAuthKind(string? authKind) => authKind?.ToLowerInvariant() switch
    {
        "pat" => "pat",
        "user-oauth" => "user-oauth",
        _ => "app",
    };

    public static GitHubRepositoryState BuildConnectedState(
        GitHubRepositoryState snapshot,
        GitHubRepository resolved,
        string authKind,
        Dictionary<string, SealedSecret>? updatedSecrets = null)
    {
        var isApp = string.Equals(authKind, "app", StringComparison.Ordinal);
        var baseState = snapshot.RepositoryId != resolved.RepositoryId
            ? snapshot with { PullRequests = [], LastWebhookAt = null }
            : snapshot;
        var next = baseState with
        {
            AuthKind = authKind,
            AppId = isApp ? resolved.AppId : 0,
            InstallationId = isApp ? resolved.InstallationId : 0,
            RepositoryId = resolved.RepositoryId,
            Owner = resolved.Owner,
            Name = resolved.Name,
            Account = $"{resolved.Owner}/{resolved.Name}",
        };
        return updatedSecrets is not null ? next with { Secrets = updatedSecrets } : next;
    }

    public static string? ExistingOrDerivedTarget(GitHubRepositoryState snapshot, string connectionId)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.Owner) && !string.IsNullOrWhiteSpace(snapshot.Name))
        {
            return $"{snapshot.Owner}/{snapshot.Name}";
        }

        var decoded = Uri.UnescapeDataString(connectionId);
        return decoded.Contains('/', StringComparison.Ordinal) ? decoded : null;
    }

    public static (string Token, string? Target) ParseDirectConnectPayload(string rawValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawValue);
        var trimmed = rawValue.Trim();
        if (trimmed.StartsWith('{'))
        {
            return ParseDirectConnectJson(trimmed);
        }

        var pipeIdx = trimmed.IndexOf('|');
        if (pipeIdx > 0 && pipeIdx < trimmed.Length - 1)
        {
            var left = trimmed[..pipeIdx].Trim();
            var right = trimmed[(pipeIdx + 1)..].Trim();
            if (left.Contains('/', StringComparison.Ordinal) && right.Length > 0)
            {
                return (right, left);
            }
        }

        return (trimmed, null);
    }

    private static (string Token, string? Target) ParseDirectConnectJson(string trimmed)
    {
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return (trimmed, null); }
            var token = TryReadJsonString(doc.RootElement, "token", "access_token", "accessToken", "pat");
            if (string.IsNullOrWhiteSpace(token)) { throw new GitHubUnavailableException("Provide a non-empty GitHub personal access token."); }
            var target = TryReadJsonString(doc.RootElement, "repo", "repository", "target");
            return (token.Trim(), target?.Trim());
        }
        catch (JsonException)
        {
            throw new GitHubUnavailableException("Invalid JSON payload for GitHub PAT connection.");
        }
    }

    public static bool IsGitHubUserOrPatToken(string? token) => !string.IsNullOrWhiteSpace(token)
        && (token.StartsWith("gho_", StringComparison.Ordinal)
            || token.StartsWith("ghu_", StringComparison.Ordinal)
            || token.StartsWith("github_pat_", StringComparison.Ordinal)
            || token.StartsWith("ghp_", StringComparison.Ordinal));

    public static bool IsUserOAuthGrant(OAuthGrant grant)
        => string.Equals(grant.AuthMethodId, "user-oauth", StringComparison.OrdinalIgnoreCase)
        || string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "user-oauth", StringComparison.OrdinalIgnoreCase);

    public static bool IsPersonalAccessTokenGrant(OAuthGrant grant)
        => string.Equals(grant.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase)
        || grant.AccessToken.StartsWith("github_pat_", StringComparison.Ordinal)
        || grant.AccessToken.StartsWith("ghp_", StringComparison.Ordinal)
        || string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "pat", StringComparison.OrdinalIgnoreCase);

    public static string? TryExtractTargetFromResponse(string? response)
        => TryExtractJsonProperty(response, "target", "repository", "repo");

    private static string? TryExtractJsonProperty(string? json, params string[] keys)
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? TryReadJsonString(doc.RootElement, keys) : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? TryReadJsonString(JsonElement obj, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String) { return val.GetString(); }
        }
        return null;
    }
}
