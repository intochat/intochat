using System.Runtime.CompilerServices;
using IntoChat.Host.Execution;
using IntoChat.Modules.AI.Agents;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Models.Cli;

internal sealed record CliReply(string Text, string? SessionId, UsageDetails? Usage);

internal interface ICliSpec
{
    string ProviderName { get; }
    string BinaryName { get; }
    string DefaultModelId { get; }
    HostProcessRequest BuildRequest(string executable, string prompt, string model, string? effort, string? workingDirectory, string? sessionId);
    CliReply ParseOutput(HostProcessResult raw);
}

internal sealed class CliChatClient(
    ICliSpec spec,
    string? modelId = null,
    string? effort = null,
    string? workingDirectory = null,
    Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>>? processRunner = null,
    Func<string, string>? executableResolver = null) : IChatClient
{
    private readonly string _modelId = string.IsNullOrWhiteSpace(modelId) ? spec.DefaultModelId : modelId.Trim();
    private readonly ChatClientMetadata _metadata = new(spec.ProviderName, new Uri($"cli://{spec.BinaryName}"), string.IsNullOrWhiteSpace(modelId) ? spec.DefaultModelId : modelId.Trim());
    private readonly Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>> _runner = processRunner ?? ((req, ct) => HostProcess.RunAsync(req, ct));
    private readonly Func<string, string> _resolveExecutable = executableResolver ?? (static name => ExecutableLocator.Resolve(name));
    private readonly HashSet<string> _sentToolNames = new(StringComparer.Ordinal);
    private string? _warmSessionId;

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var activeModel = string.IsNullOrWhiteSpace(options?.ModelId) ? _modelId : options.ModelId.Trim();
        var msgList = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        var isWarm = !string.IsNullOrWhiteSpace(_warmSessionId);
        var prompt = AntigravityPromptEnvelope.Build(msgList, options, isWarm, isWarm ? _sentToolNames : null);
        var request = spec.BuildRequest(_resolveExecutable(spec.BinaryName), prompt, activeModel, effort, workingDirectory, _warmSessionId);
        var reply = spec.ParseOutput(await _runner(request, cancellationToken).ConfigureAwait(false));
        if (!string.IsNullOrWhiteSpace(reply.SessionId))
        {
            _warmSessionId = reply.SessionId;
            AntigravityPromptEnvelope.TrackSentTools(_sentToolNames, options);
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, reply.Text))
        {
            ModelId = activeModel,
            FinishReason = ChatFinishReason.Stop,
            Usage = reply.Usage,
        };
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
}
