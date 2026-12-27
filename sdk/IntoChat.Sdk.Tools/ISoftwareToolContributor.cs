using System.Text.Json;

namespace IntoChat.Sdk.Tools;

public sealed record SoftwareToolDescriptor(
    string Name,
    string Description,
    bool RequiresApproval = false,
    string? ParametersSchemaJson = null);

public interface ISoftwareToolContributor
{
    IReadOnlyList<SoftwareToolDescriptor> DescribeTools();

    Task<string> InvokeAsync(
        BrainId brain,
        string toolName,
        JsonElement arguments,
        CancellationToken ct = default);
}
