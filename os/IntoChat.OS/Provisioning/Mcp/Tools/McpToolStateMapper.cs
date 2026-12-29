using System.Text.Json;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Tools;
using IntoChat.Tools;
using Microsoft.Extensions.Logging;

namespace IntoChat.Mcp;

internal sealed record McpApprovedSingleCall(string SessionKey, string Tool);

internal sealed record McpPendingConfirmationEntry(
    string PlanId,
    string SessionKey,
    string Tool,
    McpConfirmationMode Mode);

internal sealed partial record McpToolConnectionState : ConnectionState
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public bool Connected { get; set; }
    public ToolDescriptor[] Tools { get; set; } = [];
    public string? LastError { get; set; }
    public DateTimeOffset? ProbedAt { get; set; }
    public string? HeaderName { get; set; }
    public string? HeaderPrefix { get; set; }
    public string[]? AllowedTools { get; set; }
    public McpConfirmationMode ConfirmationMode { get; set; } = McpConfirmationMode.None;
    public int? MaxRecordsWithoutConfirmation { get; set; }
    public string[] ApprovedSessions { get; set; } = [];
    public McpApprovedSingleCall[] ApprovedSingleCalls { get; set; } = [];
    public McpPendingConfirmationEntry[] PendingConfirmations { get; set; } = [];
    public string? Command { get; set; }
    public string[]? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
}

internal sealed record McpNormalizedConfig(string Url, string Title, string? HeaderName, string? HeaderPrefix, string[]? AllowedTools, McpConfirmationMode ConfirmationMode, int? MaxRecordsWithoutConfirmation);

internal static partial class McpToolStateMapper
{
    public static McpToolConnectionState WithoutConfirmationState(McpToolConnectionState state)
        => state with { ApprovedSessions = [], ApprovedSingleCalls = [], PendingConfirmations = [] };

    public static McpToolConnectionState BuildPendingState(McpToolConnectionState snapshot, McpNormalizedConfig normalized, DateTimeOffset now)
        => WithoutConfirmationState(snapshot) with
        {
            Url = normalized.Url,
            Title = normalized.Title,
            HeaderName = normalized.HeaderName,
            HeaderPrefix = normalized.HeaderPrefix,
            AllowedTools = normalized.AllowedTools,
            ConfirmationMode = normalized.ConfirmationMode,
            MaxRecordsWithoutConfirmation = normalized.MaxRecordsWithoutConfirmation,
            LastError = null,
            ProbedAt = now,
        };

    public static McpToolConnectionState BuildConnectedState(
        McpToolConnectionState snapshot, McpNormalizedConfig normalized, McpConnectionConfig config, ToolDescriptor[] tools, DateTimeOffset now, bool fromNeuronConnect)
        => WithoutConfirmationState(snapshot) with
        {
            Url = normalized.Url,
            Title = normalized.Title,
            HeaderName = normalized.HeaderName,
            HeaderPrefix = normalized.HeaderPrefix,
            AllowedTools = normalized.AllowedTools,
            ConfirmationMode = normalized.ConfirmationMode,
            MaxRecordsWithoutConfirmation = normalized.MaxRecordsWithoutConfirmation,
            Command = config.Command,
            Arguments = config.Arguments,
            WorkingDirectory = config.WorkingDirectory,
            Connected = true,
            Tools = tools,
            LastError = null,
            ProbedAt = now,
            Status = fromNeuronConnect ? snapshot.Status : ConnectionStatus.Connected,
            AuthMethodId = fromNeuronConnect ? snapshot.AuthMethodId : (string.IsNullOrEmpty(snapshot.AuthMethodId) ? "none" : snapshot.AuthMethodId),
            Detail = fromNeuronConnect ? snapshot.Detail : null,
        };

    public static McpToolConnectionState BuildFailedState(
        McpToolConnectionState snapshot, McpNormalizedConfig normalized, McpConnectionConfig? config, string errorMessage, DateTimeOffset now)
        => WithoutConfirmationState(snapshot) with
        {
            Url = normalized.Url,
            Title = normalized.Title,
            HeaderName = normalized.HeaderName,
            HeaderPrefix = normalized.HeaderPrefix,
            AllowedTools = normalized.AllowedTools,
            ConfirmationMode = normalized.ConfirmationMode,
            MaxRecordsWithoutConfirmation = normalized.MaxRecordsWithoutConfirmation,
            Command = config?.Command ?? snapshot.Command,
            Arguments = config?.Arguments ?? snapshot.Arguments,
            WorkingDirectory = config?.WorkingDirectory ?? snapshot.WorkingDirectory,
            Connected = false,
            Tools = [],
            LastError = errorMessage,
            ProbedAt = now,
            Status = config is not null ? ConnectionStatus.Failing : snapshot.Status,
            Detail = config is not null ? errorMessage : snapshot.Detail,
        };

    public static McpToolConnectionState BuildValidationFailedState(McpToolConnectionState snapshot, McpConnectionConfig config, string errorMessage, DateTimeOffset now)
        => WithoutConfirmationState(snapshot) with
        {
            Url = config.Url,
            Title = config.Title ?? string.Empty,
            HeaderName = config.HeaderName,
            HeaderPrefix = config.HeaderPrefix,
            AllowedTools = config.AllowedTools,
            ConfirmationMode = config.ConfirmationMode,
            MaxRecordsWithoutConfirmation = config.MaxRecordsWithoutConfirmation,
            Connected = false,
            Tools = [],
            LastError = errorMessage,
            ProbedAt = now,
        };

    public static McpServerState ToServerState(McpToolConnectionState state) => new(
        state.Title, state.Url, state.Connected, [.. state.Tools], state.LastError, state.ProbedAt,
        state.HeaderName, state.HeaderPrefix, state.AllowedTools is not null ? [.. state.AllowedTools] : null, state.ConfirmationMode, state.MaxRecordsWithoutConfirmation);

    public static McpNormalizedConfig NormalizeConfig(McpConnectionConfig config, Uri endpoint)
    {
        var title = string.IsNullOrWhiteSpace(config.Title) ? (!string.IsNullOrWhiteSpace(endpoint.Host) ? endpoint.Host : "MCP Server") : config.Title.Trim();
        var headerName = string.IsNullOrWhiteSpace(config.HeaderName) ? null : config.HeaderName.Trim();
        var allowedTools = config.AllowedTools?.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        return new McpNormalizedConfig(endpoint.ToString(), title, headerName, config.HeaderPrefix, allowedTools, config.ConfirmationMode, config.MaxRecordsWithoutConfirmation);
    }

    public static void ValidateHeaderName(string? headerName)
    {
        if (!string.IsNullOrWhiteSpace(headerName) && headerName.Trim().Any(static c => char.IsWhiteSpace(c) || c == ':' || c == '\r' || c == '\n'))
        {
            throw new ArgumentException($"Header name '{headerName}' is not a valid HTTP header name.", nameof(headerName));
        }
    }

    public static bool TryParseAddress(NeuronId id, out string connectorId, out string connectionId)
    {
        var segments = id.Key.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length >= 3 && string.Equals(segments[0], "connection", StringComparison.Ordinal))
        {
            connectorId = segments[1];
            connectionId = string.Join('/', segments.Skip(2));
            return string.Equals(connectorId, id.Type, StringComparison.Ordinal);
        }
        connectorId = string.Empty;
        connectionId = string.Empty;
        return false;
    }

    public static McpConnectionConfig ParseConfigOnly(string? raw, McpToolConnectionState existing, ILogger log)
    {
        var trimmed = (raw ?? "").Trim();
        if (trimmed.StartsWith('{'))
        {
            try { return ParseJsonConfig(trimmed, existing); }
            catch (JsonException error) { WarnFallbackRawUrl(log, error); }
        }
        var url = Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? trimmed : existing.Url;
        return new McpConnectionConfig(url, string.IsNullOrWhiteSpace(existing.Title) ? null : existing.Title, existing.HeaderName, existing.HeaderPrefix, existing.AllowedTools, existing.ConfirmationMode, MaxRecordsWithoutConfirmation: existing.MaxRecordsWithoutConfirmation);
    }

    public static string? ExtractToken(string? raw)
    {
        var trimmed = (raw ?? "").Trim();
        if (trimmed.Length == 0) { return null; }
        if (trimmed.StartsWith('{'))
        {
            try { using var doc = JsonDocument.Parse(trimmed); return ReadString(doc.RootElement, "token") ?? ReadString(doc.RootElement, "bearerToken"); }
            catch (JsonException) { return null; }
        }
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? null : trimmed;
    }

    private static McpConnectionConfig ParseJsonConfig(string trimmed, McpToolConnectionState existing)
    {
        using var doc = JsonDocument.Parse(trimmed);
        var root = doc.RootElement;
        return new McpConnectionConfig(
            ReadString(root, "url") ?? existing.Url,
            ReadString(root, "title") ?? (string.IsNullOrWhiteSpace(existing.Title) ? null : existing.Title),
            ReadString(root, "header") ?? ReadString(root, "headerName") ?? existing.HeaderName,
            ReadString(root, "prefix") ?? ReadString(root, "headerPrefix") ?? existing.HeaderPrefix,
            ReadStringArray(root, "allowedTools") ?? existing.AllowedTools,
            ReadConfirmationMode(root, "confirmationMode") ?? existing.ConfirmationMode,
            MaxRecordsWithoutConfirmation: ReadInt32(root, "maxRecordsWithoutConfirmation") ?? existing.MaxRecordsWithoutConfirmation);
    }

    private static int? ReadInt32(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) ? val : null;

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static string[]? ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Array) { return null; }
        return [.. prop.EnumerateArray().Where(static i => i.ValueKind == JsonValueKind.String).Select(static i => i.GetString()!).Where(static v => v.Length > 0)];
    }

    private static McpConfirmationMode? ReadConfirmationMode(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var prop)) { return null; }
        if (prop.ValueKind == JsonValueKind.String && Enum.TryParse<McpConfirmationMode>(prop.GetString(), ignoreCase: true, out var parsed)) { return parsed; }
        return prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var num) && Enum.IsDefined(typeof(McpConfirmationMode), num) ? (McpConfirmationMode)num : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falling back to raw MCP connection string as URL.")]
    private static partial void WarnFallbackRawUrl(ILogger logger, Exception exception);
}
