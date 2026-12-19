using System.Diagnostics;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI;

internal sealed partial class LlmWarmupHostedService(
    IServiceProvider services,
    IOptions<AIOptions> options,
    ILogger<LlmWarmupHostedService> logger) : IHostedService
{
    private static readonly TimeSpan WarmBudget = TimeSpan.FromMinutes(3);
    private static readonly ChatMessage WarmPrompt = new(ChatRole.User, " ");
    private CancellationTokenSource? _warmup;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _warmup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = WarmConfiguredModelsAsync(_warmup.Token);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => _warmup is null ? Task.CompletedTask : _warmup.CancelAsync();

    private async Task WarmConfiguredModelsAsync(CancellationToken cancellationToken)
    {
        var runtimes = services.GetServices<ILocalRuntime>().ToArray();
        var targets = ConfiguredTargets().Distinct().ToArray();
        if (runtimes.Length == 0 || targets.Length == 0) { return; }

        foreach (var runtime in runtimes)
        {
            if (cancellationToken.IsCancellationRequested) { return; }
            var installedIds = await ReadInstalledIdsAsync(runtime, cancellationToken).ConfigureAwait(false);
            if (installedIds is null) { continue; }
            foreach (var modelId in targets)
            {
                if (cancellationToken.IsCancellationRequested) { return; }
                if (installedIds.Contains(modelId.Value))
                {
                    await WarmOneAsync(runtime, modelId, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<HashSet<string>?> ReadInstalledIdsAsync(ILocalRuntime runtime, CancellationToken cancellationToken)
    {
        var installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var status = await runtime.Probe(cancellationToken).ConfigureAwait(false);
            if (!status.Reachable) { return null; }
            await foreach (var card in runtime.Installed(cancellationToken).ConfigureAwait(false))
            {
                installedIds.Add(card.Id.Value);
            }
            return installedIds;
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogWarmFailed(logger, runtime.Id.Value, failure);
            return null;
        }
    }

    private IEnumerable<ModelId> ConfiguredTargets()
    {
        var ai = options.Value;
        var topology = services.GetService<IConfiguration>()?[IntoChatOSNames.TopologyKey];
        if (!string.Equals(topology, "cloud", StringComparison.OrdinalIgnoreCase)
            && ai.Roles.ToRoleMap().Device.TryGetValue(ModelRole.Chat, out var chatId)
            && !string.IsNullOrWhiteSpace(chatId.Value))
        {
            yield return chatId;
        }

        foreach (var pair in ai.Ollama.Models)
        {
            if (!string.IsNullOrWhiteSpace(pair.Value?.Model))
            {
                yield return KnownModels.Find(pair.Key)?.Id ?? new ModelId(pair.Key);
            }
        }
    }

    private async Task WarmOneAsync(ILocalRuntime runtime, ModelId modelId, CancellationToken cancellationToken)
    {
        var name = modelId.Value;
        try
        {
            using var client = runtime.Chat(modelId);
            if (client is null) { return; }
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(WarmBudget);
            var clock = Stopwatch.StartNew();
            _ = await client.GetResponseAsync([WarmPrompt], cancellationToken: budget.Token).ConfigureAwait(false);
            LogWarmed(logger, name, clock.ElapsedMilliseconds);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogWarmFailed(logger, name, failure);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Warmed LLM {Model} in {ElapsedMs}ms.")]
    private static partial void LogWarmed(ILogger logger, string model, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "LLM warmup failed for {Model}; first chat may still pay cold start.")]
    private static partial void LogWarmFailed(ILogger logger, string model, Exception exception);
}
