using IntoChat.Sdk.Settings;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Ai;

internal sealed record CloudBillingSyncSnapshot(
    string Tier,
    string Status,
    long UsedMicros,
    long MonthlyAllowanceMicros,
    long RemainingMicros,
    double UtilizationRatio,
    bool SoftWarningReached,
    bool HardStopReached,
    string? ComputeEntitlementToken,
    DateTimeOffset? TokenExpiresAt);

internal sealed class CloudBillingSyncClient(HttpClient httpClient)
{
    public async Task<CloudBillingSyncSnapshot> SyncAsync(
        Uri cloudBaseUri,
        string? authToken = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cloudBaseUri);
        var usageUri = new Uri(cloudBaseUri.AbsoluteUri.TrimEnd('/') + "/billing/v1/usage", UriKind.Absolute);
        using var usageReq = new HttpRequestMessage(HttpMethod.Get, usageUri);
        AttachBearer(usageReq, authToken);
        using var usageRes = await httpClient.SendAsync(usageReq, ct).ConfigureAwait(false);
        usageRes.EnsureSuccessStatusCode();
        var snapshot = ParseUsage(await usageRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (snapshot.HardStopReached || !IsEntitledStatus(snapshot.Status))
        {
            return snapshot;
        }

        return await MintIntoSnapshotAsync(cloudBaseUri, authToken, snapshot, ct).ConfigureAwait(false);
    }

    internal static async Task<ModelsBillingSettingsState> TrySyncIfConfiguredAsync(
        IConfiguration? configuration,
        ModelsBillingSettingsState baseline,
        CancellationToken ct)
    {
        var rawBase = configuration?["IntoChatOS:Cloud:BaseUrl"];
        if (string.IsNullOrWhiteSpace(rawBase) || !Uri.TryCreate(rawBase.Trim(), UriKind.Absolute, out var baseUri))
        {
            return baseline;
        }

        try
        {
            using var http = IntoChat.Sdk.Connectors.Http.Egress.OwnedClient(
                IntoChat.Sdk.Connectors.Http.EgressPolicy.LoopbackAllowed,
                IntoChat.Sdk.Connectors.Http.EgressHost.OwnMachine);
            http.Timeout = TimeSpan.FromSeconds(5);
            var client = new CloudBillingSyncClient(http);
            var snapshot = await client.SyncAsync(baseUri, configuration?["IntoChatOS:Cloud:AuthToken"], ct).ConfigureAwait(false);
            return baseline with { Variables = ApplyToVariables(baseline.Variables, snapshot) };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException)
        {
            return baseline;
        }
    }

    public static UserVariableEntry[] ApplyToVariables(
        IReadOnlyList<UserVariableEntry>? existing,
        CloudBillingSyncSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var map = (existing ?? []).ToDictionary(static v => v.Key, static v => v.Value, StringComparer.Ordinal);
        map["cloud.billing.tier"] = snapshot.Tier;
        map["cloud.billing.status"] = snapshot.Status;
        map["cloud.billing.quota_remaining_micros"] = snapshot.RemainingMicros.ToString(CultureInfo.InvariantCulture);
        map["cloud.billing.usage_ratio"] = snapshot.UtilizationRatio.ToString("0.####", CultureInfo.InvariantCulture);
        map["cloud.billing.soft_warning"] = snapshot.SoftWarningReached ? "true" : "false";
        map["cloud.billing.hard_stop"] = snapshot.HardStopReached ? "true" : "false";
        if (!string.IsNullOrWhiteSpace(snapshot.ComputeEntitlementToken))
        {
            map["cloud.billing.entitlement_token"] = snapshot.ComputeEntitlementToken;
        }

        return [.. map.Select(static kv => new UserVariableEntry(kv.Key, kv.Value))];
    }

    private async Task<CloudBillingSyncSnapshot> MintIntoSnapshotAsync(
        Uri cloudBaseUri,
        string? authToken,
        CloudBillingSyncSnapshot snapshot,
        CancellationToken ct)
    {
        var mintUri = new Uri(cloudBaseUri.AbsoluteUri.TrimEnd('/') + "/billing/v1/entitlements/mint", UriKind.Absolute);
        using var mintReq = new HttpRequestMessage(HttpMethod.Post, mintUri)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        AttachBearer(mintReq, authToken);
        using var mintRes = await httpClient.SendAsync(mintReq, ct).ConfigureAwait(false);
        if (!mintRes.IsSuccessStatusCode)
        {
            return snapshot;
        }

        using var doc = JsonDocument.Parse(await mintRes.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        var token = root.TryGetProperty("token", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null;
        DateTimeOffset? exp = root.TryGetProperty("expiresAt", out var eEl) && eEl.TryGetDateTimeOffset(out var dt) ? dt : null;
        return snapshot with { ComputeEntitlementToken = token, TokenExpiresAt = exp };
    }

    private static CloudBillingSyncSnapshot ParseUsage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new CloudBillingSyncSnapshot(
            ReadString(root, "tier", "free"),
            ReadString(root, "status", "Active"),
            ReadInt64(root, "usedMicros"),
            ReadInt64(root, "monthlyAllowanceMicros"),
            ReadInt64(root, "remainingMicros"),
            root.TryGetProperty("utilizationRatio", out var u) && u.TryGetDouble(out var uv) ? uv : 0d,
            ReadBool(root, "softWarningReached"),
            ReadBool(root, "hardStopReached"),
            null,
            null);
    }

    private static void AttachBearer(HttpRequestMessage req, string? authToken)
    {
        if (!string.IsNullOrWhiteSpace(authToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken.Trim());
        }
    }

    private static bool IsEntitledStatus(string status)
        => string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Trialing", StringComparison.OrdinalIgnoreCase);

    private static string ReadString(JsonElement root, string name, string fallback)
        => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() ?? fallback : fallback;

    private static long ReadInt64(JsonElement root, string name)
        => root.TryGetProperty(name, out var el) && el.TryGetInt64(out var val) ? val : 0L;

    private static bool ReadBool(JsonElement root, string name)
        => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.True;
}