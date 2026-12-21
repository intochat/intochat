using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Agents;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Clients;

internal sealed class ClaudeCliChatClient(
    string modelId = ClaudeCliChatClient.DefaultModelId,
    string? effort = null,
    string? workingDirectory = null,
    Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>>? processRunner = null,
    Func<string, string>? executableResolver = null) : IChatClient
{
    public const string BinaryName = "claude";
    public const string DefaultModelId = "claude-sonnet-4-6";
    private const int MaxInlinePromptChars = 8_000;
    private static readonly TimeSpan DefaultTurnTimeout = TimeSpan.FromSeconds(300);

    private readonly ChatClientMetadata _metadata = new("ClaudeCli", new Uri("cli://claudecli"), modelId);
    private readonly Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>> _runner = processRunner ?? ((req, ct) => HostProcess.RunAsync(req, ct));
    private readonly Func<string, string> _resolveExecutable = executableResolver ?? (static name => ExecutableLocator.Resolve(name));
    private readonly HashSet<string> _sentToolNames = new(StringComparer.Ordinal);
    private string? _warmSessionId;
    private bool _sentBaseContext;

    internal sealed record ClaudeCliReply(string Text, string? SessionId, UsageDetails? Usage);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var activeModel = ResolveEffectiveModel(options?.ModelId);
        var msgList = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var isWarm = !string.IsNullOrWhiteSpace(_warmSessionId) && _sentBaseContext;
        var prompt = AntigravityPromptEnvelope.Build(msgList, options, isWarm, isWarm ? _sentToolNames : null);
        var reply = await InvokeCliAsync(prompt, activeModel, cancellationToken).ConfigureAwait(false);
        RecordSessionState(reply.SessionId, options);
        var assistant = BuildAssistantMessage(reply.Text);
        var retryReply = await TryRecoverToolCallsAsync(msgList, assistant, activeModel, options, cancellationToken).ConfigureAwait(false);
        if (retryReply is not null)
        {
            reply = retryReply;
            assistant = BuildAssistantMessage(retryReply.Text);
            _ = ApplyToolRecovery(assistant, options?.Tools);
        }

        return BuildChatResponse(assistant, activeModel, reply.Usage);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata : null;

    public void Dispose() { }

    internal static string[] BuildArguments(string prompt, string? model, string? effort, string? sessionId, bool useStdin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var args = useStdin
            ? new List<string>(8) { "-p", "--output-format", "json" }
            : new List<string>(8) { "-p", prompt, "--output-format", "json" };
        if (!string.IsNullOrWhiteSpace(model) && !IsPlaceholderModel(model))
        {
            args.AddRange(["--model", model.Trim()]);
        }

        if (!string.IsNullOrWhiteSpace(effort))
        {
            args.AddRange(["--effort", effort.Trim()]);
        }

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            args.AddRange(["--resume", sessionId.Trim()]);
        }

        return [.. args];
    }

    internal static ClaudeCliReply ParseOutput(HostProcessResult raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (raw.ExitCode != 0)
        {
            var detail = raw.Detail;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Claude CLI exited with an error." : detail);
        }

        var trimmed = raw.Output.Trim();
        if (!TryExtractJsonObject(trimmed, out var json)) { return new ClaudeCliReply(trimmed, null, null); }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("is_error", out var errProp) && errProp.ValueKind == JsonValueKind.True)
        {
            var msg = ReadString(root, "result") ?? ReadString(root, "error") ?? trimmed;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(msg) ? "Claude CLI reported an error." : msg);
        }

        var text = ReadString(root, "result") ?? ReadString(root, "response") ?? ReadString(root, "text") ?? ReadString(root, "content") ?? trimmed;
        var sessionId = ReadString(root, "session_id") ?? ReadString(root, "sessionId") ?? ReadString(root, "conversation_id");
        return new ClaudeCliReply(text, sessionId, ReadUsage(root));
    }

    private async Task<ClaudeCliReply> InvokeCliAsync(string prompt, string activeModel, CancellationToken ct)
    {
        var useStdin = prompt.Length > MaxInlinePromptChars;
        var args = BuildArguments(prompt, activeModel, effort, _warmSessionId, useStdin);
        var request = new HostProcessRequest(_resolveExecutable(BinaryName), args)
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim(),
            Timeout = DefaultTurnTimeout,
            KillWithParent = true,
            StandardInput = useStdin ? prompt : null,
            RemoveVariables = ["SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS"],
        };
        var result = await _runner(request, ct).ConfigureAwait(false);
        return ParseOutput(result);
    }

    private async Task<ClaudeCliReply?> TryRecoverToolCallsAsync(
        IReadOnlyList<ChatMessage> msgList, ChatMessage assistant, string activeModel, ChatOptions? options, CancellationToken ct)
    {
        if (options?.Tools is not { Count: > 0 } tools) { return null; }
        if (ApplyToolRecovery(assistant, tools)) { return null; }
        if (!ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(assistant.Text, tools)) { return null; }

        var retryMessages = new List<ChatMessage>(msgList.Count + 2);
        retryMessages.AddRange(msgList);
        retryMessages.Add(assistant);
        retryMessages.Add(ToolCallRecoveryParser.Feedback(tools));
        var retryPrompt = AntigravityPromptEnvelope.Build(retryMessages, options, !string.IsNullOrWhiteSpace(_warmSessionId), _sentToolNames);
        var retryReply = await InvokeCliAsync(retryPrompt, activeModel, ct).ConfigureAwait(false);
        RecordSessionState(retryReply.SessionId, options);
        return retryReply;
    }

    private static bool ApplyToolRecovery(ChatMessage assistant, IList<AITool>? tools)
    {
        if (tools is not { Count: > 0 }) { return false; }
        if (!ToolCallRecoveryParser.TryRecover(assistant.Text, tools, static _ => { }, out var calls, out var clean)) { return false; }
        ToolCallRecoveryParser.Apply(assistant, calls, clean);
        return true;
    }

    private static ChatMessage BuildAssistantMessage(string text)
    {
        var msg = new ChatMessage(ChatRole.Assistant, text);
        return msg;
    }

    private static ChatResponse BuildChatResponse(ChatMessage assistant, string activeModel, UsageDetails? usage)
    {
        var hasCalls = assistant.Contents.OfType<FunctionCallContent>().Any();
        if (!hasCalls && assistant.Text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase))
        {
            assistant = new ChatMessage(ChatRole.Assistant, AntigravityChatClient.StripToolCallMarkup(assistant.Text));
        }

        return new ChatResponse(assistant)
        {
            ModelId = activeModel,
            FinishReason = hasCalls ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
            Usage = usage,
        };
    }

    private string ResolveEffectiveModel(string? requested)
        => string.IsNullOrWhiteSpace(requested) ? modelId : requested.Trim();

    private void RecordSessionState(string? sessionId, ChatOptions? options)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) { return; }
        _warmSessionId = sessionId;
        _sentBaseContext = true;
        AntigravityPromptEnvelope.TrackSentTools(_sentToolNames, options);
    }

    private static bool IsPlaceholderModel(string model)
        => string.Equals(model.Trim(), "claude-cli", StringComparison.OrdinalIgnoreCase)
            || string.Equals(model.Trim(), "default", StringComparison.OrdinalIgnoreCase);

    private static bool TryExtractJsonObject(string text, out string json)
    {
        json = string.Empty;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }
        var candidate = text[start..(end + 1)];
        try { using var _ = JsonDocument.Parse(candidate); json = candidate; return true; }
        catch (JsonException) { return false; }
    }

    private static UsageDetails? ReadUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) { return null; }
        var input = (ReadLong(usage, "input_tokens") ?? 0) + (ReadLong(usage, "cache_read_input_tokens") ?? 0) + (ReadLong(usage, "cache_creation_input_tokens") ?? 0);
        var output = ReadLong(usage, "output_tokens") ?? 0;
        var total = ReadLong(usage, "total_tokens") ?? (input + output);
        return input == 0 && output == 0 && total == 0 ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = total };
    }

    private static long? ReadLong(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val) ? val : null;

    private static string? ReadString(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
}
