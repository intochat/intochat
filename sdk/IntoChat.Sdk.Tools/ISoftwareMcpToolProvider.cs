using IntoChat.Software;
namespace IntoChat.Sdk.Tools;

public sealed record SoftwareMcpToolInfo(
    string Name,
    string Description,
    string InputSchemaJson);

public sealed record SoftwareMcpCallResult(
    bool Succeeded,
    string Content,
    string? Error = null,
    ToolBlob[]? Blobs = null);

public interface ISoftwareMcpToolProvider
{
    IReadOnlyList<SoftwareDescriptor> ListMcpSoftware();

    Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
        SoftwareId softwareId,
        IReadOnlyDictionary<string, string>? authHeaders = null,
        CancellationToken ct = default);

    Task<SoftwareMcpCallResult> InvokeToolAsync(
        SoftwareId softwareId,
        string toolName,
        string argumentsJson = "{}",
        IReadOnlyDictionary<string, string>? authHeaders = null,
        CancellationToken ct = default);
}
