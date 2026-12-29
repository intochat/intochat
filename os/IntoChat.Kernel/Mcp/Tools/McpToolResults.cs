using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;

namespace IntoChat.Kernel.Mcp.Tools;

internal static partial class McpToolResults
{
    private const int MaxMappedErrorLength = 500;

    private static readonly KernelMcpJsonContext RelaxedContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    internal static CallToolResult Text(string text)
        => new() { Content = [new TextContentBlock { Text = text }] };

    internal static CallToolResult Json<T>(T value, JsonTypeInfo<T> typeInfo)
    {
        var resolved = RelaxedContext.Options.TryGetTypeInfo<T>(out var found) && found is not null ? found : typeInfo;
        return Text(JsonSerializer.Serialize(value, resolved));
    }

    internal static async Task<CallToolResult> ExecuteAsync<TTool>(Func<Task<CallToolResult>> action, ILogger? logger = null)
    {
        var log = logger ?? NullLogger<TTool>.Instance;
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (Mapped(error))
        {
            Warn_MCP_tool_invocation_failed(log, error);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP tool invocation failed.")]
    private static partial void Warn_MCP_tool_invocation_failed(ILogger logger, Exception exception);
}
