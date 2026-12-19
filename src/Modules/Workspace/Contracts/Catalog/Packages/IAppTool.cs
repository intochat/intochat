using System.Text.Json.Serialization;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Tools;

[GenerateSerializer, Alias("apps.tool-metadata")]
public sealed record AppToolMetadata(
    [property: Id(0), JsonPropertyName("id")] string Id,
    [property: Id(1), JsonPropertyName("name")] string Name,
    [property: Id(2), JsonPropertyName("description")] string Description,
    [property: Id(3), JsonPropertyName("category")] string Category = "Utilities");

[GenerateSerializer, Alias("apps.tool-invocation-request")]
public sealed record AppToolInvocationRequest(
    [property: Id(0), JsonPropertyName("input")] string Input,
    [property: Id(1), JsonPropertyName("arguments")] string[]? Arguments = null,
    [property: Id(2), JsonPropertyName("settings")] KeyValuePair<string, string>[]? Settings = null);

[GenerateSerializer, Alias("apps.tool-invocation-result")]
public sealed record AppToolInvocationResult(
    [property: Id(0), JsonPropertyName("succeeded")] bool Succeeded,
    [property: Id(1), JsonPropertyName("output")] string Output,
    [property: Id(2), JsonPropertyName("exitCode")] int ExitCode = 0,
    [property: Id(3), JsonPropertyName("error")] string? Error = null);

public interface IAppTool
{
    AppToolMetadata Metadata { get; }

    ValueTask<AppToolInvocationResult> ExecuteAsync(AppToolInvocationRequest request, CancellationToken cancellationToken = default);
}

public interface ICommandLineTool
{
    string CommandName { get; }

    string Description { get; }

    ValueTask<AppToolInvocationResult> InvokeAsync(string[] args, CancellationToken cancellationToken = default);
}
