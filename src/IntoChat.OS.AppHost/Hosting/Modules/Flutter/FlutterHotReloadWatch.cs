using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

internal sealed class FlutterHotReloadWatch : IDisposable
{
    private static readonly object Gate = new();
    private static FlutterHotReloadWatch? Active;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Lock _reloadGate = new();
    private readonly ILogger _logger;
    private readonly int _ddsPort;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _debounce;
    private bool _reloadQueued;
    private int _disposed;

    private FlutterHotReloadWatch(int ddsPort, ILogger logger, TimeProvider? timeProvider)
    {
        _ddsPort = ddsPort;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static void Arm(IDistributedApplicationBuilder appHost, IResourceBuilder<ExecutableResource> host, string resourceName, string workingDirectory)
    {
        var ddsPort = ShellNames.FlutterDdsPort;
        var vmCheck = resourceName + "-vm";
        appHost.Services.AddHealthChecks().Add(new HealthCheckRegistration(vmCheck, sp => new FlutterVmHealthCheck(ddsPort, sp.GetService<ILogger<FlutterVmHealthCheck>>()), null, null));
        host.WithHealthCheck(vmCheck)
            .WithArgs($"--dds-port={ddsPort}", $"--host-vmservice-port={ShellNames.FlutterVmServicePort}", "--disable-service-auth-codes")
            .WithUrl("http://127.0.0.1:" + ddsPort + "/devtools", "DevTools")
            .WithGovernedCommand("hot-reload", "Hot Reload", CommandAudience.GuardedConfirmation, context => RunHotReloadCommandAsync(ddsPort, context), new CommandOptions
            {
                IconName = "ArrowSync",
                UpdateState = static context => string.Equals(context.ResourceSnapshot.State?.Text, "Running", StringComparison.Ordinal) ? ResourceCommandState.Enabled : ResourceCommandState.Disabled,
            });
        var watchRoots = ResolveWatchRoots(workingDirectory);
        host.OnResourceReady((_, evt, _) =>
        {
            Start(watchRoots, ddsPort, evt.Services.GetRequiredService<ILoggerFactory>().CreateLogger("IntoChat.OS.FlutterHotReload"), evt.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
            return Task.CompletedTask;
        });
    }

    public static void Start(IReadOnlyList<string> watchRoots, int ddsPort, ILogger logger, CancellationToken applicationStopping, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(watchRoots);
        ArgumentNullException.ThrowIfNull(logger);
        lock (Gate)
        {
            Active?.Dispose();
            var watch = new FlutterHotReloadWatch(ddsPort, logger, timeProvider);
            applicationStopping.Register(watch.Dispose);
            watch.ArmWatchers(watchRoots);
            Active = watch;
            _ = watch.RunAsync();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _lifetime.Cancel();
        _debounce?.Cancel();
        _debounce?.Dispose();
        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }

        _watchers.Clear();
        _lifetime.Dispose();
    }

    private static async Task<ExecuteCommandResult> RunHotReloadCommandAsync(int ddsPort, ExecuteCommandContext context)
    {
        try
        {
            await FlutterVmService.ReloadAsync(ddsPort, context.CancellationToken).ConfigureAwait(false);
            return CommandResults.Success();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException or System.Net.WebSockets.WebSocketException or System.Net.Sockets.SocketException)
        {
            context.Logger.LogWarning(ex, "Flutter hot reload command failed.");
            return CommandResults.Failure(ex.Message);
        }
    }

    private static string[] ResolveWatchRoots(string workingDirectory)
    {
        for (var directory = new DirectoryInfo(workingDirectory); directory is not null; directory = directory.Parent)
        {
            var manifest = Path.Combine(directory.FullName, "pubspec.yaml");
            if (File.Exists(manifest) && File.ReadLines(manifest).Any(static line => line.TrimEnd() == "workspace:"))
            {
                return [directory.FullName];
            }
        }

        return [Path.Combine(workingDirectory, "lib")];
    }

    private void ArmWatchers(IReadOnlyList<string> watchRoots)
    {
        foreach (var root in watchRoots.Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(root)
            {
                Filter = "*.dart",
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Size,
            };
            watcher.Changed += (_, args) => Queue(args.FullPath);
            watcher.Created += (_, args) => Queue(args.FullPath);
            watcher.Renamed += (_, args) => Queue(args.FullPath);
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
            _logger.LogInformation("Watching Flutter sources at {Root}", root);
        }
    }

    private async Task RunAsync()
    {
        try
        {
            await FlutterVmService.WaitUntilReadyAsync(_ddsPort, TimeSpan.FromMinutes(2), _lifetime.Token, _logger, _timeProvider).ConfigureAwait(false);
            _logger.LogInformation("Flutter hot reload is armed on 127.0.0.1:{Port}. Dart edits under lib/ reload the running window.", _ddsPort);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Flutter VM service did not become ready; file-watch hot reload is idle.");
        }
    }

    private void Queue(string path)
    {
        if (!path.EndsWith(".dart", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.DirectorySeparatorChar}.dart_tool{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            || path.Contains($"{Path.DirectorySeparatorChar}build{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            return;
        }

        lock (_reloadGate)
        {
            _debounce?.Cancel();
            _debounce?.Dispose();
            _debounce = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _ = DebounceAsync(_debounce.Token);
        }
    }

    private async Task DebounceAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(400), _timeProvider, token).ConfigureAwait(false);
            await ReloadAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _logger.LogTrace("Flutter hot reload debounce superseded.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Flutter hot reload failed.");
        }
    }

    private async Task ReloadAsync(CancellationToken cancellationToken)
    {
        lock (_reloadGate)
        {
            if (_reloadQueued)
            {
                return;
            }

            _reloadQueued = true;
        }

        try
        {
            await FlutterVmService.ReloadAsync(_ddsPort, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Flutter hot reload applied.");
        }
        finally
        {
            lock (_reloadGate)
            {
                _reloadQueued = false;
            }
        }
    }

    private sealed class FlutterVmHealthCheck(int ddsPort, ILogger<FlutterVmHealthCheck>? logger = null) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
            => await FlutterVmService.IsReadyAsync(ddsPort, cancellationToken, logger).ConfigureAwait(false)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Waiting for the Flutter desktop window and Dart VM service.");
    }
}
