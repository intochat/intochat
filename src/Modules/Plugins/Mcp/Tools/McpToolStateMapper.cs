using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Mcp;

[GenerateSerializer, Alias("mcp.approved-single-call")]
internal sealed record McpApprovedSingleCall([property: Id(0)] string SessionKey, [property: Id(1)] string Tool);

[GenerateSerializer, Alias("mcp.pending-confirmation")]
internal sealed record McpPendingConfirmationEntry(
    [property: Id(0)] string PlanId,
    [property: Id(1)] string SessionKey,
    [property: Id(2)] string Tool,
    [property: Id(3)] McpConfirmationMode Mode);

[GenerateSerializer, Alias("mcp.tool-connection-state")]
internal sealed partial record McpToolConnectionState : ConnectionState
{
    [Id(0)] public string Title { get; set; } = "";
    [Id(1)] public string Url { get; set; } = "";
    [Id(2)] public bool Connected { get; set; }
    [Id(3)] public ToolDescriptor[] Tools { get; set; } = [];
    [Id(4)] public string? LastError { get; set; }
    [Id(5)] public DateTimeOffset? ProbedAt { get; set; }
    [Id(6)] public string? HeaderName { get; set; }
    [Id(7)] public string? HeaderPrefix { get; set; }
    [Id(8)] public string[]? AllowedTools { get; set; }
    [Id(9)] public McpConfirmationMode ConfirmationMode { get; set; } = McpConfirmationMode.None;
    [Id(10)] public string[] ApprovedSessions { get; set; } = [];
    [Id(11)] public McpApprovedSingleCall[] ApprovedSingleCalls { get; set; } = [];
    [Id(12)] public McpPendingConfirmationEntry[] PendingConfirmations { get; set; } = [];
    [Id(13)] public string? Command { get; set; }
    [Id(14)] public string[]? Arguments { get; set; }
    [Id(15)] public string? WorkingDirectory { get; set; }
}

internal sealed record McpNormalizedConfig(string Url, string Title, string? HeaderName, string? HeaderPrefix, string[]? AllowedTools, McpConfirmationMode ConfirmationMode);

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
            Connected = false,
            Tools = [],
            LastError = errorMessage,
            ProbedAt = now,
        };

    public static McpServerState ToServerState(McpToolConnectionState state) => new(
        state.Title, state.Url, state.Connected, [.. state.Tools], state.LastError, state.ProbedAt,
        state.HeaderName, state.HeaderPrefix, state.AllowedTools is not null ? [.. state.AllowedTools] : null, state.ConfirmationMode);

    public static McpNormalizedConfig NormalizeConfig(McpConnectionConfig config, Uri endpoint)
    {
        var title = string.IsNullOrWhiteSpace(config.Title) ? (!string.IsNullOrWhiteSpace(endpoint.Host) ? endpoint.Host : "MCP Server") : config.Title.Trim();
        var headerName = string.IsNullOrWhiteSpace(config.HeaderName) ? null : config.HeaderName.Trim();
        var allowedTools = config.AllowedTools?.Where(static t => !string.IsNullOrWhiteSpace(t)).Select(static t => t.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        return new McpNormalizedConfig(endpoint.ToString(), title, headerName, config.HeaderPrefix, allowedTools, config.ConfirmationMode);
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
        return new McpConnectionConfig(url, string.IsNullOrWhiteSpace(existing.Title) ? null : existing.Title, existing.HeaderName, existing.HeaderPrefix, existing.AllowedTools, existing.ConfirmationMode);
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
            ReadConfirmationMode(root, "confirmationMode") ?? existing.ConfirmationMode);
    }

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
