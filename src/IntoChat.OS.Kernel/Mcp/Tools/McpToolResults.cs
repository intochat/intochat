using System.Text.Json;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal static class McpToolResults
{
    private const int MaxMappedErrorLength = 500;

    internal static CallToolResult Text(string text)
        => new() { Content = [new TextContentBlock { Text = text }] };

    internal static CallToolResult Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
        => Text(JsonSerializer.Serialize(value, typeInfo));

    internal static async Task<CallToolResult> ExecuteAsync<TTool>(Func<Task<CallToolResult>> action, ILogger? logger = null)
    {
        var log = logger ?? NullLogger<TTool>.Instance;
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (Mapped(error))
        {
            log.LogSwallowed(error, "MCP tool invocation failed.");
            return Failure(error);
        }
    }

    internal static bool Mapped(Exception error)
        => error is not OperationCanceledException;

    internal static CallToolResult Failure(Exception error)
    {
        var cause = error;
        for (var candidate = error; candidate is not null; candidate = candidate.InnerException)
        {
            if (candidate is System.Reflection.TargetInvocationException && candidate.InnerException is not null)
            {
                continue;
            }

            if (candidate is ArgumentException or InvalidOperationException or KeyNotFoundException or JsonException or UnauthorizedAccessException)
            {
                cause = candidate;
                break;
            }

            cause = candidate;
        }

        var text = $"{cause.GetType().Name}: {cause.Message}";
        if (text.Length > MaxMappedErrorLength)
        {
            text = text[..MaxMappedErrorLength];
        }

        return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = text }] };
    }
}
