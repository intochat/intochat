using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Apps.DevBox;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal static class DevContainerSlotPoolHelpers
{
    public static string NormalizeBrainHolder(string holder)
    {
        if (string.IsNullOrWhiteSpace(holder))
        {
            throw new ArgumentException("Holder is required and must obey '--holder-prefix brain/{brainId}'.", nameof(holder));
        }
        var trimmed = holder.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid holder '{holder}'.", nameof(holder));
        }
        if (!trimmed.StartsWith("brain/", StringComparison.Ordinal) || trimmed.Length <= "brain/".Length)
        {
            throw new ArgumentException($"Holder '{holder}' violates brain isolation (--holder-prefix brain/{{brainId}}).", nameof(holder));
        }
        if (string.IsNullOrWhiteSpace(trimmed["brain/".Length..].Split('/')[0]))
        {
            throw new ArgumentException($"Holder '{holder}' must include a non-empty brainId after 'brain/'.", nameof(holder));
        }
        return trimmed;
    }

    public static bool IsEphemeralSlotHolder(string normalizedHolder)
        => !string.IsNullOrWhiteSpace(normalizedHolder)
        && normalizedHolder.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(static seg => seg.StartsWith("gym-", StringComparison.OrdinalIgnoreCase) || seg.StartsWith("ephemeral-", StringComparison.OrdinalIgnoreCase));

    public static string ValidateBranchName(string branchName)
    {
        var trimmed = branchName.Trim();
        if (trimmed.StartsWith('-') || trimmed.Contains("..", StringComparison.Ordinal) || trimmed.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException($"Invalid branch name '{branchName}'.", nameof(branchName));
        }
        return trimmed;
    }

    public static CompartmentSlotState ParseSlotState(string? raw)
        => raw?.Trim().ToLowerInvariant() switch
        {
            "creating" => CompartmentSlotState.Creating,
            "active" => CompartmentSlotState.Active,
            "parked" => CompartmentSlotState.Parked,
            "releasing" => CompartmentSlotState.Releasing,
            "evicting" => CompartmentSlotState.Evicting,
            "removed" => CompartmentSlotState.Removed,
            _ => CompartmentSlotState.Failed,
        };

    public static string ResolveWorkspacePath(Dictionary<string, string>? workspacePaths)
        => workspacePaths?.Values.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v)) ?? DevContainerSlotPoolClient.DefaultWorkspacePath;

    public static int? ExtractMappedPort(Dictionary<string, string>? forwardPorts)
    {
        if (forwardPorts is null) { return null; }
        foreach (var raw in forwardPorts.Values)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var candidate = raw.Trim();
            var colon = candidate.LastIndexOf(':');
            if (colon >= 0) { candidate = candidate[(colon + 1)..]; }
            if (int.TryParse(candidate, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port > 0) { return port; }
        }
        return null;
    }

    public static string RedactLeaseTokens(string text, string leaseToken)
        => string.IsNullOrEmpty(text) || string.IsNullOrEmpty(leaseToken) ? text : text.Replace(leaseToken, "[REDACTED]", StringComparison.Ordinal);

    public static JsonElement SerializePayload<T>(T value, JsonTypeInfo<T> typeInfo)
        => JsonSerializer.SerializeToElement(value, typeInfo);

    public static T DeserializePayload<T>(OrchestratorIpcEnvelopeResponse resp, JsonTypeInfo<T> typeInfo, string method)
    {
        if (resp.Payload is not { ValueKind: JsonValueKind.Object } payload)
        {
            throw new InvalidOperationException($"Orchestrator method '{method}' returned an empty payload.");
        }
        return JsonSerializer.Deserialize(payload.GetRawText(), typeInfo)
            ?? throw new InvalidOperationException($"Failed to decode orchestrator '{method}' payload.");
    }
}
