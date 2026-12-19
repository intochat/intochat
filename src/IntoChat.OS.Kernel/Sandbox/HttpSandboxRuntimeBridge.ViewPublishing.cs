using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed partial class HttpSandboxRuntimeBridge
{
    private async Task PublishViewAsync(DeployedAppEntry entry, View? view, CancellationToken cancellationToken)
    {
        if (view is null || _services.GetService<Orleans.IGrainFactory>() is null)
        {
            return;
        }

        try
        {
            await PublishViewCoreAsync(entry, view, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Optional_UI_view_publication_skipped(_logger, error, entry.BrainId, entry.AppKey);
        }
    }

    private async Task PublishViewCoreAsync(DeployedAppEntry entry, View view, CancellationToken cancellationToken)
    {
        var generation = entry.NextViewGeneration();
        var brainId = new BrainId(entry.BrainId);
        var appRef = IntoChat.OS.Host.Primitives.AppRef.TryParse(brainId, entry.AppKey, out var parsed)
            ? parsed
            : IntoChat.OS.Host.Primitives.AppRef.Of(brainId, entry.AppKey);
        var identityClient = _services.GetService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>();
        var stamp = await IntoChat.OS.Modules.Identity.Contracts.Accounts.BrainOwners
            .ResolveOrFallbackStampAsync(identityClient, brainId, cancellationToken).ConfigureAwait(false);
        var edge = _services.GetService<DigitalBrain.Access.EdgeAuthority>();
        using var inProc = edge?.EnterInProcess();
        using var callerScope = edge?.Enter(stamp.ToAppCaller(edge, appRef.Key));
        var viewId = new NeuronId(brainId, IntoChat.OS.Modules.Flutter.UIVocabulary.ViewType, appRef.ViewPath);
        await SiloNeurons.Get<IView>(_services, viewId).Publish(generation, view).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static View? DeserializeView(string? viewJson)
        => string.IsNullOrWhiteSpace(viewJson) ? null : JsonSerializer.Deserialize(viewJson, SandboxEdgeJsonContext.Default.View);

    private sealed partial class DeployedAppEntry(
        string brainId, string appKey, AppPackage package, string[] signals, string[] schedules,
        string[] commands, string? stateJson, string? settingsJson, string[]? allowedContracts = null)
    {
        private long _viewGeneration;
        public string BrainId { get; } = brainId;
        public string AppKey { get; } = appKey;
        public AppPackage Package { get; } = package;
        public string[] Signals { get; } = signals;
        public string[] Schedules { get; } = schedules;
        public string[] Commands { get; } = commands;
        public string? StateJson { get; set; } = stateJson;
        public string? SettingsJson { get; set; } = settingsJson;
        public string[]? AllowedContracts { get; } = allowedContracts;
        public long NextViewGeneration() => Interlocked.Increment(ref _viewGeneration);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox unload failed for '{brainId}/{appKey}'.")]
    private static partial void Warn_Sandbox_unload_failed_for(ILogger logger, Exception exception, string brainId, string appKey);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional UI view publication skipped for '{Value0}/{Value1}'.")]
    private static partial void Warn_Optional_UI_view_publication_skipped(ILogger logger, Exception exception, object Value0, object Value1);
}
