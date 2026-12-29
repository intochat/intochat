using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Tools;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Agents;

internal static class TregPreset
{
    public const string ConnectionName = "treg";
    public const string SlotName = "treg";
    public const string CapabilityId = "tool@1";
    public const string StandardEndpoint = "https://treg.to/mcp/";
    public const string RestrictedV2Endpoint = "https://treg.to/mcp/v2/";
    public const string AuthHeaderName = "Authorization";
    public const string AuthHeaderPrefix = "Bearer ";

    private static readonly string[] StandardTools = ["catalog_search", "catalog_get", "call", "call_result", "balance"];
    private static readonly string[] RestrictedV2Tools = ["catalog_search", "catalog_get", "catalog_call_read", "catalog_call_write", "balance"];

    public static IReadOnlyList<string> StandardAllowedTools => StandardTools;
    public static IReadOnlyList<string> RestrictedV2AllowedTools => RestrictedV2Tools;

    public static McpConnectionConfig Default(McpConfirmationMode confirmationMode = McpConfirmationMode.OncePerSession, string? title = null)
        => new(StandardEndpoint, string.IsNullOrWhiteSpace(title) ? "treg" : title.Trim(), AuthHeaderName, AuthHeaderPrefix, [.. StandardTools], confirmationMode);

    public static McpConnectionConfig RestrictedV2(McpConfirmationMode confirmationMode = McpConfirmationMode.OncePerSession, string? title = null)
        => new(RestrictedV2Endpoint, string.IsNullOrWhiteSpace(title) ? "treg (v2)" : title.Trim(), AuthHeaderName, AuthHeaderPrefix, [.. RestrictedV2Tools], confirmationMode);

    public static AppSlot Slot(bool required = true) => new(SlotName, "", CapabilityId, required);
}
