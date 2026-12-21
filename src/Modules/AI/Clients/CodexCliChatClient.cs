using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Agents;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Clients;

internal sealed class CodexCliChatClient(
    string modelId = CodexCliChatClient.DefaultModelId,
    string? effort = null,
    string? workingDirectory = null,
    Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>>? processRunner = null,
    Func<string, string>? executableResolver = null) : IChatClient
{
    public const string BinaryName = "codex";
    public const string DefaultModelId = "codex-cli";
    private const int MaxInlinePromptChars = 8_000;
    private static readonly TimeSpan DefaultTurnTimeout = TimeSpan.FromSeconds(300);

    private readonly ChatClientMetadata _metadata = new("CodexCli", new Uri("cli://codexcli"), modelId);
    private readonly Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>> _runner = processRunner ?? ((req, ct) => HostProcess.RunAsync(req, ct));
    private readonly Func<string, string> _resolveExecutable = executableResolver ?? (static name => ExecutableLocator.Resolve(name));
    private readonly HashSet<string> _sentToolNames = new(StringComparer.Ordinal);
    private string? _warmThreadId;
    private bool _sentBaseContext;

    internal sealed record CodexCliReply(string Text, string? ThreadId, UsageDetails? Usage);

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var activeModel = ResolveEffectiveModel(options?.ModelId);
        var msgList = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var isWarm = !string.IsNullOrWhiteSpace(_warmThreadId) && _sentBaseContext;
        var prompt = AntigravityPromptEnvelope.Build(msgList, options, isWarm, isWarm ? _sentToolNames : null);
        var reply = await InvokeCliAsync(prompt, activeModel, cancellationToken).ConfigureAwait(false);
        RecordSessionState(reply.ThreadId, options);
        var assistant = new ChatMessage(ChatRole.Assistant, reply.Text);
        var retryReply = await TryRecoverToolCallsAsync(msgList, assistant, activeModel, options, cancellationToken).ConfigureAwait(false);
        if (retryReply is not null)
        {
            reply = retryReply;
            assistant = new ChatMessage(ChatRole.Assistant, retryReply.Text);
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

    internal static string[] BuildArguments(string prompt, string? model, string? workingDir, string? threadId, bool useStdin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var args = new List<string>(10) { "exec" };
        if (!string.IsNullOrWhiteSpace(threadId)) { args.Add("resume"); }
        args.Add("--json");
        if (!string.IsNullOrWhiteSpace(model) && !IsPlaceholderModel(model)) { args.AddRange(["--model", model.Trim()]); }
        if (!string.IsNullOrWhiteSpace(workingDir) && string.IsNullOrWhiteSpace(threadId)) { args.AddRange(["--cd", workingDir.Trim()]); }
        if (!string.IsNullOrWhiteSpace(threadId)) { args.Add(threadId.Trim()); }
        args.Add(useStdin ? "-" : prompt);
        return [.. args];
    }

    internal static CodexCliReply ParseOutput(HostProcessResult raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (raw.ExitCode != 0)
        {
            var detail = raw.Detail;
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail) ? "Codex CLI exited with an error." : detail);
        }

        var trimmed = raw.Output.Trim();
        if (string.IsNullOrEmpty(trimmed)) { return new CodexCliReply(string.Empty, null, null); }
        return ParseJsonLinesOrObject(trimmed);
    }

    private async Task<CodexCliReply> InvokeCliAsync(string prompt, string activeModel, CancellationToken ct)
    {
        var useStdin = prompt.Length > MaxInlinePromptChars;
        var args = BuildArguments(prompt, activeModel, workingDirectory, _warmThreadId, useStdin);
        var request = new HostProcessRequest(_resolveExecutable(BinaryName), args)
        {
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim(),
            Timeout = DefaultTurnTimeout,
            KillWithParent = true,
            StandardInput = useStdin ? prompt : null,
            RemoveVariables = ["SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS"],
        };
        if (!string.IsNullOrWhiteSpace(effort))
        {
            request = request with { Environment = new Dictionary<string, string> { ["CODEX_REASONING_EFFORT"] = effort.Trim() } };
        }

        return ParseOutput(await _runner(request, ct).ConfigureAwait(false));
    }

    private async Task<CodexCliReply?> TryRecoverToolCallsAsync(
        IReadOnlyList<ChatMessage> msgList, ChatMessage assistant, string activeModel, ChatOptions? options, CancellationToken ct)
    {
        if (options?.Tools is not { Count: > 0 } tools) { return null; }
        if (ApplyToolRecovery(assistant, tools)) { return null; }
        if (!ToolCallRecoveryParser.IsBareToolNameOrPseudoCall(assistant.Text, tools)) { return null; }

        var retryMessages = new List<ChatMessage>(msgList.Count + 2);
        retryMessages.AddRange(msgList);
        retryMessages.Add(assistant);
        retryMessages.Add(ToolCallRecoveryParser.Feedback(tools));
        var retryPrompt = AntigravityPromptEnvelope.Build(retryMessages, options, !string.IsNullOrWhiteSpace(_warmThreadId), _sentToolNames);
        var retryReply = await InvokeCliAsync(retryPrompt, activeModel, ct).ConfigureAwait(false);
        RecordSessionState(retryReply.ThreadId, options);
        return retryReply;
    }

    private static bool ApplyToolRecovery(ChatMessage assistant, IList<AITool>? tools)
    {
        if (tools is not { Count: > 0 }) { return false; }
        if (!ToolCallRecoveryParser.TryRecover(assistant.Text, tools, static _ => { }, out var calls, out var clean)) { return false; }
        ToolCallRecoveryParser.Apply(assistant, calls, clean);
        return true;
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

    private static CodexCliReply ParseJsonLinesOrObject(string trimmed)
    {
        string? threadId = null;
        UsageDetails? usage = null;
        var messages = new StringBuilder();
        var anyJson = false;
        foreach (var rawLine in trimmed.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith('{')) { continue; }
            if (TryConsumeJsonLine(line, ref threadId, ref usage, messages)) { anyJson = true; }
        }

        if (!anyJson) { return new CodexCliReply(trimmed, null, null); }
        var text = messages.Length > 0 ? messages.ToString().Trim() : trimmed;
        return new CodexCliReply(text, threadId, usage);
    }

    private static bool TryConsumeJsonLine(string line, ref string? threadId, ref UsageDetails? usage, StringBuilder messages)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { return false; }
            threadId ??= ReadString(root, "thread_id") ?? ReadString(root, "threadId") ?? ReadString(root, "session_id");
            usage ??= ReadUsage(root);
            AppendMessageText(root, messages);
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static void AppendMessageText(JsonElement root, StringBuilder messages)
    {
        if (root.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object
            && string.Equals(ReadString(item, "type"), "agent_message", StringComparison.OrdinalIgnoreCase)
            && ReadString(item, "text") is { Length: > 0 } itemText)
        {
            if (messages.Length > 0) { _ = messages.AppendLine(); }
            _ = messages.Append(itemText);
            return;
        }

        var direct = ReadString(root, "result") ?? ReadString(root, "response") ?? ReadString(root, "message") ?? ReadString(root, "text");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            if (messages.Length > 0) { _ = messages.AppendLine(); }
            _ = messages.Append(direct);
        }
    }

    private string ResolveEffectiveModel(string? requested)
        => string.IsNullOrWhiteSpace(requested) ? modelId : requested.Trim();

    private void RecordSessionState(string? threadId, ChatOptions? options)
    {
        if (string.IsNullOrWhiteSpace(threadId)) { return; }
        _warmThreadId = threadId;
        _sentBaseContext = true;
        AntigravityPromptEnvelope.TrackSentTools(_sentToolNames, options);
    }

    private static bool IsPlaceholderModel(string model)
        => string.Equals(model.Trim(), "codex-cli", StringComparison.OrdinalIgnoreCase)
            || string.Equals(model.Trim(), "default", StringComparison.OrdinalIgnoreCase);

    private static UsageDetails? ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) { return null; }
        var input = (ReadLong(usage, "input_tokens") ?? 0) + (ReadLong(usage, "cached_input_tokens") ?? 0);
        var output = ReadLong(usage, "output_tokens") ?? 0;
        var total = ReadLong(usage, "total_tokens") ?? (input + output);
        return input == 0 && output == 0 && total == 0 ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = total };
    }

    private static long? ReadLong(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val) ? val : null;

    private static string? ReadString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
}
