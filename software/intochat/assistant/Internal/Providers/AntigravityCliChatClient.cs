using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class AntigravityCliChatClient(string modelId, AntigravityCliDiscovery cli) : IChatClient
{
    private readonly string _rawModelId = modelId.StartsWith("antigravity/", StringComparison.OrdinalIgnoreCase)
        ? modelId["antigravity/".Length..]
        : modelId;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                sb.Append(update.Text);
            }
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, sb.ToString())) { ModelId = $"antigravity/{_rawModelId}" };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var exe = cli.ResolveExecutable()
            ?? throw new InvalidOperationException("Antigravity CLI ('agy') is not installed on PATH.");

        var prompt = BuildPrompt(messages, options);
        using var folder = new EmptyWorkingFolder();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                ArgumentList = { "--print", "--model", _rawModelId, "--output-format", "stream-json", "--disable-slash-commands" },
                WorkingDirectory = folder.Path,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start Antigravity CLI process.");
        }

        try
        {
            using var cancelReg = cancellationToken.Register(() => Stop(process));

            await process.StandardInput.WriteAsync(prompt.AsMemory(), cancellationToken).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();

            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (TryParseStreamLine(trimmed, out var reasoning, out var text))
                {
                    if (!string.IsNullOrEmpty(reasoning))
                    {
                        yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent(reasoning)]) { ModelId = $"antigravity/{_rawModelId}" };
                    }

                    if (!string.IsNullOrEmpty(text))
                    {
                        yield return new ChatResponseUpdate(ChatRole.Assistant, text) { ModelId = $"antigravity/{_rawModelId}" };
                    }
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The reader may stop early. The program must be gone before its folder is deleted.
            Stop(process);
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(TimeSpan.FromSeconds(2));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            _ = ex;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }

    private static string BuildPrompt(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            sb.AppendLine(options.Instructions);
            sb.AppendLine();
        }

        foreach (var msg in messages)
        {
            if (string.IsNullOrWhiteSpace(msg.Text))
            {
                continue;
            }

            sb.Append(msg.Role.Value).Append(": ").AppendLine(msg.Text);
        }

        return sb.ToString();
    }

    private static bool TryParseStreamLine(string line, out string? reasoning, out string? text)
    {
        reasoning = null;
        text = null;
        if (!line.StartsWith('{'))
        {
            text = line;
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("thinking", out var th) && th.ValueKind == JsonValueKind.String)
            {
                reasoning = th.GetString();
            }

            if (root.TryGetProperty("text", out var tx) && tx.ValueKind == JsonValueKind.String)
            {
                text = tx.GetString();
            }
            else if (root.TryGetProperty("delta", out var d) && d.ValueKind == JsonValueKind.String)
            {
                text = d.GetString();
            }

            return !string.IsNullOrEmpty(reasoning) || !string.IsNullOrEmpty(text);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
