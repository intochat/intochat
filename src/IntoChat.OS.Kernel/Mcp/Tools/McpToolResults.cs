using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal static class McpToolResults
{
    private const int MaxMappedErrorLength = 500;

    internal static CallToolResult Text(string text)
        => new() { Content = [new TextContentBlock { Text = text }] };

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
