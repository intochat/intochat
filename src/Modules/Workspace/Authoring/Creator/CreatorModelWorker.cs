using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IntoChat.OS.Host.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static class CreatorModel
{
    public const string AutoModel = "auto";

    private static bool IsRecoverableProviderError(Exception ex) => ex is InvalidOperationException
        or ArgumentException
        or KeyNotFoundException
        or NotSupportedException
        or HttpRequestException
        or TimeoutException
        or ProviderUnavailableException;

    // The descriptor of the model a call with this selection lands on; null when it falls back to the card's model neuron,
    // which does not say, so a caller sends no response schema to it.
    public static Task<ModelDescriptor?> Describe(IServiceProvider neurons, string brainId, string? model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return InvokeAsync(neurons, brainId, model, requiresTools: false,
            static resolved => Task.FromResult<ModelDescriptor?>(resolved.Descriptor), static _ => Task.FromResult<ModelDescriptor?>(null), cancellationToken);
    }

    public static Task<InferenceResult> Generate(IServiceProvider neurons, string brainId, string? model, InferenceRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(neurons);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);
        return InvokeAsync(neurons, brainId, model, requiresTools: request.Tools is { Count: > 0 },
            resolved => resolved.GenerateAsync(Fitted(request, resolved.Descriptor), cancellationToken),
            llm => llm.Generate(request with { Options = request.Options is { } options ? options with { ResponseSchemaJson = null } : null }, cancellationToken),
            cancellationToken);
    }

    // A fallback candidate may not take the response schema the first candidate's descriptor offered; the prompt still asks for JSON.
    private static InferenceRequest Fitted(InferenceRequest request, ModelDescriptor descriptor)
        => request.Options is { ResponseSchemaJson: not null } options && descriptor.StructuredOutput != CapabilitySupport.Supported
            ? request with { Options = options with { ResponseSchemaJson = null } }
            : request;

    private static async Task<T> InvokeAsync<T>(
        IServiceProvider neurons,
        string brainId,
        string? model,
        bool requiresTools,
        Func<IModelRoleClient, Task<T>> resolvedCall,
        Func<ILLM, Task<T>> cardCall,
        CancellationToken ct)
    {
        var explicitModel = string.IsNullOrWhiteSpace(model) || string.Equals(model.Trim(), AutoModel, StringComparison.OrdinalIgnoreCase)
            ? null
            : model.Trim();
        BrainId? brain = BrainScope.IsValidId(brainId) ? new BrainId(brainId) : null;

        // Route all Creator calls through IModelRoleClients.ResolveAsync(ModelRole.Think).
        var candidates = explicitModel is not null
            ? new ModelSelection?[] { new(explicitModel), null }
            : [null];

        foreach (var candidate in candidates)
        {
            try
            {
                using var resolved = await RoleClients(neurons).ResolveAsync(
                    brain,
                    ModelRole.Think,
                    new ModelRoleClientRequest(candidate, requiresTools),
                    ct).ConfigureAwait(false);

                return await resolvedCall(resolved).ConfigureAwait(false);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && IsRecoverableProviderError(error))
            {
                CreatorLogger(neurons).LogWarning(
                    error,
                    candidate is not null
                        ? "Explicit Creator model selection failed; retrying automatic brain code model."
                        : "Model role resolution failed for Creator.");
            }
        }

        if (explicitModel is not null && KnownModels.Find(explicitModel) is { } card)
        {
            return await cardCall(SiloNeurons.Get<ILLM>(neurons, ILLM.Key(brainId, card.Id))).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            explicitModel is null
                ? "No configured AI provider or local Ollama server is available for Creator."
                : $"Creator model '{explicitModel}' is not configured and no fallback AI provider or local Ollama server is available.");
    }

    private static IModelRoleClients RoleClients(IServiceProvider neurons)
        => neurons.GetService<IModelRoleClients>()
            ?? throw new NoProviderConfiguredException("No model role clients are registered; the AI module is not composed in this host.");

    private static ILogger CreatorLogger(IServiceProvider neurons) =>
        neurons.GetService<ILoggerFactory>()?.CreateLogger(typeof(CreatorModel)) ?? OsConsoleLog.For(typeof(CreatorModel));
}

// The Creator's model calls, as a seam: a scripted model stands here in facts.
internal interface ICreatorModel
{
    Task<ModelDescriptor?> Describe(string brainId, string model, CancellationToken ct);

    Task<InferenceResult> Generate(string brainId, string model, InferenceRequest request, CancellationToken ct);
}

internal sealed class SiloCreatorModel(IServiceProvider neurons) : ICreatorModel
{
    public Task<ModelDescriptor?> Describe(string brainId, string model, CancellationToken ct)
        => CreatorModel.Describe(neurons, brainId, model, ct);

    public Task<InferenceResult> Generate(string brainId, string model, InferenceRequest request, CancellationToken ct)
        => CreatorModel.Generate(neurons, brainId, model, request, ct);
}
