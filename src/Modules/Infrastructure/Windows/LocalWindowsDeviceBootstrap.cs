using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal sealed partial class LocalWindowsDeviceBootstrap(
    IServiceProvider services,
    MachineId thisMachine,
    IOptions<WindowsOptions> options,
    IHostApplicationLifetime? lifetime = null,
    IBrainObserver? brains = null,
    TimeProvider? clock = null,
    ILogger<LocalWindowsDeviceBootstrap>? logger = null) : IHostedService, IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenRegistration _startedRegistration;
    private Task? _bootstrapTask;
    private bool _disposed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows() || !options.Value.AutoEnrollThisPc) { return Task.CompletedTask; }
        if (lifetime is not null) { _startedRegistration = lifetime.ApplicationStarted.Register(BeginBootstrap); }
        else { BeginBootstrap(); }
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _startedRegistration.Dispose();
        Task? bootstrapTask;
        CancellationTokenSource? cts;
        lock (_lock)
        {
            cts = _cts;
            bootstrapTask = _bootstrapTask;
            _cts = null;
            _bootstrapTask = null;
        }
        if (cts is not null) { await cts.CancelAsync().ConfigureAwait(false); cts.Dispose(); }
        if (bootstrapTask is not null)
        {
            try { await bootstrapTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    public async Task<bool> EnsureEnrolledAsync(string brainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (!OperatingSystem.IsWindows()) { return false; }

        var edge = services.GetService<EdgeAuthority>();
        var hasHumanUser = edge?.Current is { Actor: Actor.Person person, Brain.Value: var currentBrain }
            && !DigitalBrain.Capabilities.AppPrincipal.IsApp(person.Principal)
            && string.Equals(currentBrain, brainId, StringComparison.Ordinal);
        using var edgeScope = hasHumanUser ? null : edge?.Enter(edge.Module(WindowsModule.ManifestName, new BrainId(brainId)));
        var key = ConnectionKeys.For(brainId, WindowsModule.ManifestName, thisMachine.Value);
        var connection = SiloNeurons.Get<IConnection>(services, ConnectionKeys.IdFor(key));
        if ((await connection.Read().ConfigureAwait(false)).Status == ConnectionStatus.Connected) { return false; }
        _ = await SiloNeurons.Get<IConnectionRequests>(services, IConnectionRequests.Key(brainId)).ListConnections().ConfigureAwait(false);
        var result = await connection.Connect("device", thisMachine.Value).ConfigureAwait(false);
        return result.Status == ConnectionStatus.Connected;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _startedRegistration.Dispose();
        CancellationTokenSource? cts;
        lock (_lock)
        {
            cts = _cts;
            _cts = null;
            _bootstrapTask = null;
        }
        if (cts is not null) { cts.Cancel(); cts.Dispose(); }
    }

    private void BeginBootstrap()
    {
        lock (_lock)
        {
            if (_disposed || _bootstrapTask is not null) { return; }
            _cts = lifetime is not null
                ? CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping)
                : new CancellationTokenSource();
            var token = _cts.Token;
            _bootstrapTask = Task.Run(() => RunBootstrapAsync(token), token);
        }
    }

    private async Task RunBootstrapAsync(CancellationToken cancellationToken)
    {
        if (brains is not { } observer) { return; }
        const int maxAttempts = 5;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await TryEnrollAllBrainsAsync(observer, attempt, maxAttempts, cancellationToken).ConfigureAwait(false)) { return; }
            try { await Task.Delay(TimeSpan.FromMilliseconds(500), _clock, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<bool> TryEnrollAllBrainsAsync(IBrainObserver observer, int attempt, int maxAttempts, CancellationToken ct)
    {
        try
        {
            string[] brainIds;
            var edge = services.GetService<EdgeAuthority>();
            using (edge?.Enter(edge.RelayedPerson(IntoChatOSNames.DefaultOwnerBrainId, IntoChatOSNames.DefaultOwnerBrainId, new BrainId(IntoChatOSNames.DefaultOwnerBrainId))))
            {
                brainIds = await observer.Brains(ct).ConfigureAwait(false);
            }
            foreach (var brainId in brainIds.Where(static b => !string.IsNullOrWhiteSpace(b)))
            {
                await EnsureEnrolledAsync(brainId, ct).ConfigureAwait(false);
            }
            return true;
        }
        catch (OperationCanceledException) { return true; }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or DigitalBrain.Errors.ServiceUnavailableException)
        {
            if (attempt == maxAttempts && logger is not null) { WarnAutoEnrollExhausted(logger, thisMachine.Value, maxAttempts, error); }
            else if (logger is not null) { DebugAutoEnrollDeferred(logger, attempt, error); }
            return attempt == maxAttempts;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not auto-enroll Windows device '{MachineId}' after {Attempts} attempts.")]
    private static partial void WarnAutoEnrollExhausted(ILogger logger, string machineId, int attempts, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Windows device auto-enroll attempt {Attempt} deferred; retrying.")]
    private static partial void DebugAutoEnrollDeferred(ILogger logger, int attempt, Exception exception);
}
