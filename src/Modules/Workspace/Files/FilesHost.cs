using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class FilesHost(
    IServiceProvider services,
    ILogger<FilesHost> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _ = Task.Run(() => EnsureAsync("owner"), stoppingToken);
        if (services.GetService<IBrain>() is { } brain)
        {
            await foreach (var impulse in brain.On<Activated>(stoppingToken).ConfigureAwait(false))
            {
                if (impulse.Source is { } publisher)
                {
                    var brainId = publisher.Brain.Value;
                    _ = Task.Run(() => EnsureAsync(brainId), CancellationToken.None);
                }
            }
            return;
        }
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = stoppingToken.Register(static state => ((TaskCompletionSource)state!).TrySetResult(), stopped);
        await stopped.Task.ConfigureAwait(false);
    }

    internal static async Task EnsureDefaultLocalRootsAsync(IServiceProvider services, string brain, ILogger? logger = null)
    {
        var log = logger ?? services.GetRequiredService<ILogger<FilesHost>>();
        var edge = services.GetService<EdgeAuthority>();
        using var module = edge?.Enter(edge.Module("apps.files", new BrainId(brain)));
        try
        {
            var disk = SiloNeurons.Get<ILocalDisk>(services, new NeuronId(new BrainId(brain), "local-disk", "main"));
            var workspaceRoot = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrWhiteSpace(workspaceRoot) && Directory.Exists(workspaceRoot))
            {
                await TryAllowRootAsync(disk, workspaceRoot, log);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogResolveLocalDiskFailed(log, error);
        }
    }

    private static async Task TryAllowRootAsync(ILocalDisk disk, string workspaceRoot, ILogger log)
    {
        try { await disk.AllowRoot(workspaceRoot); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogAllowDefaultRootFailed(log, error);
        }
    }

    private async Task EnsureAsync(string brain)
    {
        var gate = _gates.GetOrAdd(brain, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try { await EnsureDefaultLocalRootsAsync(services, brain, logger); }
        finally { gate.Release(); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to allow default workspace root on local disk.")]
    private static partial void LogAllowDefaultRootFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to resolve local-disk neuron for default local roots.")]
    private static partial void LogResolveLocalDiskFailed(ILogger logger, Exception exception);
}
