using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.Muncly.Screens;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class MunclyJsonContext : JsonSerializerContext;

public sealed record MunclyAppState(
    string BaseUrl,
    string Path,
    bool IsConfiguredEndpoint,
    bool NavigationLocked,
    int ReloadRevision,
    string LastTransition,
    string Status)
{
    public const string DefaultBaseUrl = "https://mcpdemo-crm.munc.ly";
    public const string ConfiguredUrlKey = "IntoChatOS:Modules:muncly:Options:BaseUrl";

    [JsonIgnore] public ConnectionStatus ConnectionStatus { get; init; } = ConnectionStatus.Disconnected;
    [JsonIgnore] public int ToolCount { get; init; }
    [JsonIgnore] public string? ConnectionDetail { get; init; }
    public bool EmbedBlocked { get; init; }
    public string? EmbedCheckedFor { get; init; }

    public MunclyAppState() : this(DefaultBaseUrl, "/", false, false, 0, ViewTransition.None, "Muncly CRM") { }

    [Invariant("BaseUrl is always a well-formed absolute https URL (or loopback http) without credentials."), JsonIgnore]
    public bool ValidBaseUrlInvariant => IsValidEndpoint(BaseUrl);

    [Invariant("Path always starts with '/' and never escapes the CRM origin."), JsonIgnore]
    public bool ValidPathInvariant => !string.IsNullOrEmpty(Path) && Path.StartsWith('/') && !Path.StartsWith("//", StringComparison.Ordinal);

    [Invariant("ReloadRevision stays within bounded toggle range [0, 1]."), JsonIgnore]
    public bool BoundedReloadInvariant => ReloadRevision is 0 or 1;

    [Invariant("LastTransition is always a canonical ViewTransition token."), JsonIgnore]
    public bool ValidTransitionInvariant => ViewTransition.IsValid(LastTransition);

    [JsonIgnore]
    public string CurrentUrl
    {
        get
        {
            var root = NormalizeBaseUrlOrFallback(BaseUrl);
            var cleanPath = NormalizePath(Path);
            var target = cleanPath == "/" ? root : $"{root}{cleanPath}";
            if (ReloadRevision == 0) { return target; }
            var separator = target.Contains('?', StringComparison.Ordinal) ? '&' : '?';
            return $"{target}{separator}reload={ReloadRevision}";
        }
    }

    public static Rule ValidBaseUrlRule(string? baseUrl) => Decision.Rule(
        "invalid_crm_url",
        baseUrl,
        static raw => !IsValidEndpoint(raw),
        "Muncly CRM URL must be an absolute https URL (http allowed only for loopback) without credentials.");

    public Decision<MunclyAppState> ConnectEndpoint(string? baseUrl)
    {
        if (Decision.Check("connect", ValidBaseUrlRule(baseUrl)) is { } refusal) { return refusal; }
        var normalized = NormalizeBaseUrlOrFallback(baseUrl);
        return Decision.Accept(this with { BaseUrl = normalized, IsConfiguredEndpoint = true, ReloadRevision = 0, Status = $"Muncly CRM · {new Uri(normalized).Host}" });
    }

    public Decision<MunclyAppState> OpenPath(string? path, string? objectName = null, string? recordId = null, string? baseUrl = null)
    {
        var current = this;
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            var connected = current.ConnectEndpoint(baseUrl);
            if (!connected.IsAccepted) { return connected; }
            current = connected.Next!;
        }

        var targetPath = ResolvePath(path, objectName, recordId);
        return Decision.Accept(current with { Path = targetPath, ReloadRevision = 0, Status = targetPath == "/" ? "Muncly CRM" : $"Muncly CRM · {targetPath}" });
    }

    public Decision<MunclyAppState> Reload()
        => Decision.Accept(this with { ReloadRevision = ReloadRevision == 0 ? 1 : 0, Status = "Muncly CRM · Reloaded" });

    public Decision<MunclyAppState> ApplyNavigation(BrowserNavArgs args, string transition)
    {
        ArgumentNullException.ThrowIfNull(args);
        var normalizedTransition = ViewTransition.IsValid(transition) ? transition : ViewTransition.None;
        var next = this with { LastTransition = normalizedTransition };
        if (!string.IsNullOrWhiteSpace(args.BaseUrl))
        {
            var connected = next.ConnectEndpoint(args.BaseUrl);
            if (!connected.IsAccepted) { return connected; }
            next = connected.Next!;
        }

        if (!string.IsNullOrWhiteSpace(args.Section)) { next = next with { Path = NormalizePath(args.Section) }; }
        return Decision.Accept(next);
    }

    public Rule CanDepartRule(NavigationDeparture departure)
        => Decision.Rule("navigation_locked", NavigationLocked && !departure.Force, static locked => locked, "Muncly CRM navigation is currently locked.");

    public static bool IsValidEndpoint(string? raw)
        => !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && HttpHosts.IsAllowedEndpoint(uri, requireHttps: false)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback);

    public static string NormalizeBaseUrlOrFallback(string? raw)
        => IsValidEndpoint(raw) ? new Uri(raw!.Trim(), UriKind.Absolute).GetLeftPart(UriPartial.Authority).TrimEnd('/') : DefaultBaseUrl;

    public static string BuildMcpEndpointUrl(string rawBaseUrl)
    {
        var uri = new Uri(rawBaseUrl.Trim(), UriKind.Absolute);
        return string.IsNullOrEmpty(uri.AbsolutePath) || string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal)
            ? uri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/api/mcp"
            : uri.ToString().TrimEnd('/');
    }

    public static string NormalizePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return "/"; }
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { return "/"; }
        while (trimmed.StartsWith("//", StringComparison.Ordinal)) { trimmed = trimmed[1..]; }
        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    private static string ResolvePath(string? path, string? objectName, string? recordId)
        => !string.IsNullOrWhiteSpace(objectName)
            ? string.IsNullOrWhiteSpace(recordId) ? $"/objects/{Uri.EscapeDataString(objectName.Trim())}" : $"/objects/{Uri.EscapeDataString(objectName.Trim())}/{Uri.EscapeDataString(recordId.Trim())}"
            : NormalizePath(path);
}
