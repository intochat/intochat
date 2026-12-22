using System.Threading.Channels;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps.Signals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Polly;

namespace IntoChat.OS.Modules.Apps.Routing;

internal sealed partial class AppMenuHost(
    IServiceProvider plain,
    ILogger<AppMenuHost> logger) : BackgroundService
{
    private readonly HashSet<string> _scanned = new(StringComparer.Ordinal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (plain.GetService<DigitalBrain.IBrain>() is not { } brain) { return; }
        var changes = Channel.CreateBounded<(string Key, string Version)>(new BoundedChannelOptions(256)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        var pump = PumpChangesAsync(brain, changes.Writer, stoppingToken);
        await foreach (var (key, version) in changes.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try { await Refresh(key, version, stoppingToken).ConfigureAwait(false); }
            catch (Exception error) when (error is not OperationCanceledException) { LogApplyFailed(logger, error, key); }
        }
        await pump.ConfigureAwait(false);
    }

    private static async Task PumpChangesAsync(
        DigitalBrain.IBrain brain, ChannelWriter<(string Key, string Version)> writer, CancellationToken ct)
    {
        try
        {
            await foreach (var impulse in brain.On<AppChanged>(ct).ConfigureAwait(false))
            {
                if (impulse.Source is { } publisher)
                {
                    writer.TryWrite(($"{publisher.Brain.Value}/{publisher.Key}", impulse.Signal.Version));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { writer.TryComplete(); }
    }

    private async Task Refresh(string key, string version, CancellationToken cancellationToken)
    {
        if (!Host.Primitives.AppRef.TryParse(key, out var appRef)) { return; }
        var brain = appRef.Brain.Value;
        var edge = plain.GetService<DigitalBrain.Access.EdgeAuthority>();
        using var module = edge?.Enter(edge.Module("ai.app-menu", appRef.Brain));
        if (!_scanned.Contains(brain)) { await Scan(brain, key, version, cancellationToken); return; }
        var name = appRef.Name;
        if (await Operations(key, name, version, cancellationToken) is { } operations)
        {
            await Publish(brain, context => CapabilitiesContextWriter.Upsert(context, name, operations));
        }
    }

    private async Task Publish(string brain, Func<IAgentContext, Task> write)
    {
        try { await write(SiloNeurons.Get<IAgentContext>(plain, ContextKeys.Of(brain, "apps.capabilities"))); }
        catch (Exception error) when (error is not OperationCanceledException) { LogPublishFailed(logger, error, brain); }
    }

    private async Task Scan(string brain, string changed, string version, CancellationToken cancellationToken)
    {
        List<(string App, MenuOperation[] Operations)> apps = [];
        HashSet<string> keys = new(StringComparer.Ordinal);
        if (plain.GetService<IKernel>() is { } kernel)
        {
            await foreach (var instance in kernel.InstancesIn(brain, kernel.TypeOf(typeof(IApp)), cancellationToken)) { keys.Add(instance.Key); }
        }
        keys.Add(changed);
        foreach (var key in keys)
        {
            if (!Host.Primitives.AppRef.TryParse(new DigitalBrain.BrainId(brain), key, out var appRef)) { continue; }
            var name = appRef.Name;
            if (await Operations(key, name, key == changed ? version : null, cancellationToken) is not { } operations) { return; }
            apps.Add((name, operations));
        }
        _scanned.Add(brain);
        await Publish(brain, context => CapabilitiesContextWriter.Replace(context, apps));
    }

    private async Task<MenuOperation[]?> Operations(string key, string name, string? version, CancellationToken cancellationToken)
    {
        try
        {
            var pipeline = BuildVersionPipeline(version);
            var snapshot = await pipeline.ExecuteAsync(
                async ct => await SiloNeurons.Get<IApp>(plain, key).Read().WaitAsync(ct),
                cancellationToken);
            if (snapshot.Manifest is null) { return []; }
            return [.. CatalogEntry.FromSnapshot(name, snapshot, "").ToMenuOperations()];
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogReadFailed(logger, error, name);
            return null;
        }
    }

    private ResiliencePipeline<AppSnapshot> BuildVersionPipeline(string? version)
    {
        var timeProvider = plain.GetService<TimeProvider>() ?? TimeProvider.System;
        var builder = new ResiliencePipelineBuilder<AppSnapshot> { TimeProvider = timeProvider };
        if (version is not null)
        {
            builder.AddRetry(new Polly.Retry.RetryStrategyOptions<AppSnapshot>
            {
                MaxRetryAttempts = 20,
                Delay = TimeSpan.FromMilliseconds(50),
                BackoffType = DelayBackoffType.Constant,
                ShouldHandle = new PredicateBuilder<AppSnapshot>().HandleResult(s => s.Version != version),
            });
        }
        return builder.Build();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app menu could not apply {App}.")]
    private static partial void LogApplyFailed(ILogger logger, Exception error, string app);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app menu could not write the capabilities of {Brain}.")]
    private static partial void LogPublishFailed(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app menu could not read {App}.")]
    private static partial void LogReadFailed(ILogger logger, Exception error, string app);
}
