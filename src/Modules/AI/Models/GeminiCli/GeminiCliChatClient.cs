using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.GeminiCli;

public sealed class GeminiCliChatClient : IChatClient
{
    public const string DefaultExecutableName = "gemini";
    public const string ProviderPrefix = "gemini-cli/";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    private readonly string? _defaultModel;
    private readonly string _executableName;
    private readonly string? _workingDirectory;
    private readonly TimeSpan _timeout;
    private readonly Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>> _processRunner;
    private readonly ChatClientMetadata _metadata;

    public GeminiCliChatClient(
        string? defaultModel = null,
        string executableName = DefaultExecutableName,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        Func<HostProcessRequest, CancellationToken, Task<HostProcessResult>>? processRunner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        _defaultModel = string.IsNullOrWhiteSpace(defaultModel) ? null : defaultModel.Trim();
        _executableName = executableName.Trim();
        _workingDirectory = string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory.Trim();
        _timeout = timeout ?? DefaultTimeout;
        _processRunner = processRunner ?? RunHostProcessAsync;
        _metadata = new ChatClientMetadata("GeminiCli", defaultModelId: _defaultModel);
    }

    public static bool IsAvailable(string executableName = DefaultExecutableName)
        => !string.IsNullOrWhiteSpace(executableName) && File.Exists(ExecutableLocator.Resolve(executableName));

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var prompt = GeminiCliPromptBuilder.BuildPrompt(messages, options);
        var modelId = ResolveModelId(options);
        var args = GeminiCliPromptBuilder.BuildArguments(prompt, modelId, stream: false);
        var result = await ExecuteProcessAsync(CreateProcessRequest(args, onOutputLine: null), cancellationToken).ConfigureAwait(false);
        EnsureSuccess(result);

        return GeminiCliJsonParser.ParseResponse(result.Output, modelId ?? _defaultModel);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var (channel, runTask, getStreamError) = StartStreamingProcess(messages, options, cancellationToken);

        await foreach (var update in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }

        var result = await runTask.ConfigureAwait(false);
        if (getStreamError() is { Length: > 0 } streamError)
        {
            throw new InvalidOperationException($"Gemini CLI streaming error: {streamError}");
        }

        EnsureSuccess(result);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null)
        {
            return null;
        }

        return serviceType == typeof(ChatClientMetadata) ? _metadata
            : serviceType.IsInstanceOfType(this) ? this
            : null;
    }

    public void Dispose()
    {
    }

    internal static string BuildPrompt(IEnumerable<ChatMessage> messages, ChatOptions? options)
        => GeminiCliPromptBuilder.BuildPrompt(messages, options);

    internal static IReadOnlyList<string> BuildArguments(string prompt, string? modelId, bool stream)
        => GeminiCliPromptBuilder.BuildArguments(prompt, modelId, stream);

    internal static string? NormalizeModelId(string? modelId)
        => GeminiCliPromptBuilder.NormalizeModelId(modelId);

    private (Channel<ChatResponseUpdate> Channel, Task<HostProcessResult> RunTask, Func<string?> GetError) StartStreamingProcess(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken cancellationToken)
    {
        var prompt = GeminiCliPromptBuilder.BuildPrompt(messages, options);
        var modelId = ResolveModelId(options);
        var fallbackModel = modelId ?? _defaultModel;
        var args = GeminiCliPromptBuilder.BuildArguments(prompt, modelId, stream: true);

        var channel = Channel.CreateUnbounded<ChatResponseUpdate>(new UnboundedChannelOptions { SingleReader = true });
        string? streamError = null;
        var request = CreateProcessRequest(args, line =>
        {
            if (GeminiCliStreamParser.TryParseLine(line, fallbackModel, out var update, out var error) && update is not null)
            {
                _ = channel.Writer.TryWrite(update);
            }
            else if (!string.IsNullOrWhiteSpace(error))
            {
                streamError ??= error;
            }
        });

        var runTask = RunStreamingProcessAsync(request, channel.Writer, cancellationToken);
        return (channel, runTask, () => streamError);
    }

    private string? ResolveModelId(ChatOptions? options)
        => !string.IsNullOrWhiteSpace(options?.ModelId) ? options.ModelId.Trim() : _defaultModel;

    private HostProcessRequest CreateProcessRequest(IReadOnlyList<string> args, Action<string>? onOutputLine)
        => new(_executableName, args)
        {
            WorkingDirectory = _workingDirectory,
            Timeout = _timeout,
            OutputEncoding = Encoding.UTF8,
            KillWithParent = true,
            OnOutputLine = onOutputLine,
        };

    private async Task<HostProcessResult> RunStreamingProcessAsync(
        HostProcessRequest request,
        ChannelWriter<ChatResponseUpdate> writer,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await ExecuteProcessAsync(request, cancellationToken).ConfigureAwait(false);
            _ = writer.TryComplete();
            return result;
        }
        catch (Exception ex)
        {
            _ = writer.TryComplete(ex);
            throw;
        }
    }

    private async Task<HostProcessResult> ExecuteProcessAsync(HostProcessRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await _processRunner(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            throw new InvalidOperationException(
                $"Gemini CLI executable '{_executableName}' was not found or could not be started. Install '@google/gemini-cli' and ensure it is on PATH.",
                ex);
        }
    }

    private static void EnsureSuccess(HostProcessResult result)
    {
        if (result.ExitCode == 0)
        {
            return;
        }

        var detail = !string.IsNullOrWhiteSpace(result.Error) ? result.Error.Trim() : result.Output.Trim();
        if (string.IsNullOrWhiteSpace(detail))
        {
            detail = "No error output was produced.";
        }

        throw new InvalidOperationException($"Gemini CLI exited with code {result.ExitCode}: {detail}");
    }

    private static Task<HostProcessResult> RunHostProcessAsync(HostProcessRequest request, CancellationToken ct)
        => HostProcess.RunAsync(request, ct);
}
