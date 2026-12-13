using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;

WebApplication? app = null;
Pid1Bootstrap? pid1 = null;
var cleanShutdown = false;
try
{
    pid1 = Pid1Bootstrap.TryInitializeForArgs(args);
    var builder = WebApplication.CreateBuilder(args);

    if (pid1 is not null)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(pid1.RingJournal);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
            [IntoChatOSNames.SocketPathKey] = IntoChatOSNames.DefaultSovereignSocketPath,
            ["IntoChatOS:BootMode"] = pid1.Cmdline.Mode.ToToken(),
        });
        builder.Services.AddSingleton(pid1);
        builder.Services.AddSingleton(pid1.SignalSupervisor);
        builder.Services.AddSingleton(pid1.WatchdogAndCommitter);
        builder.Services.AddHostedService(sp => new Pid1DaemonSupervisor(
            pid1.Cmdline,
            pid1.SignalSupervisor,
            builder.Configuration[IntoChatOSNames.SocketPathKey] ?? IntoChatOSNames.DefaultSovereignSocketPath));
    }

    var manifestArg = args.FirstOrDefault(a => a.StartsWith("--manifest=", StringComparison.OrdinalIgnoreCase));
    if (manifestArg is not null)
    {
        var manifest = KernelBootManifest.Read(manifestArg["--manifest=".Length..]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.HomeKey] = manifest.HomeDirectory,
            [IntoChatOSNames.MasterKeyConfigurationKey] = manifest.MasterKey,
            ["IntoChatOS:Security:PresenceTokenFile"] = manifest.PresenceTokenFile,
            ["IntoChatOS:Security:PresenceTokenHash"] = manifest.PresenceTokenHash,
            ["IntoChatOS:Auth:Posture"] = manifest.AuthPosture,
            [IntoChatOSNames.TopologyKey] = string.IsNullOrWhiteSpace(manifest.SocketPath)
                ? IntoChatOSNames.TopologyLocal
                : (builder.Configuration[IntoChatOSNames.TopologyKey] ?? IntoChatOSNames.TopologyLocal),
            [IntoChatOSNames.BindKey] = manifest.AllowLanMobile ? "0.0.0.0" : null,
            [IntoChatOSNames.SocketPathKey] = manifest.SocketPath,
        });
        if (string.IsNullOrWhiteSpace(manifest.SocketPath) || manifest.AllowLanMobile)
        {
            builder.WebHost.UseUrls(manifest.BindUrl);
        }
    }

    builder.AddIntoChatOSKernel();

    app = builder.Build();
    app.MapIntoChatOSKernel();

    if (pid1 is not null)
    {
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        pid1.SignalSupervisor.ArmPosixSignals(lifetime.StopApplication);
        _ = pid1.WatchdogAndCommitter.UpdateHealthAndTryCommit(static h => h with
        {
            OrleansSiloReady = true,
            CustodyValidated = true,
            GpuProbeCompleted = true,
        });
    }

    Environment.ExitCode = await app.RunIntoChatOSKernelAsync(args);
    cleanShutdown = true;
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    // Return a clean non-zero exit code instead of letting an unhandled exception hit CoreCLR's
    // PROCAbort -> glibc abort() path, which on Linux x86_64 PID 1 degrades into SIGSEGV (exit 139).
    await Console.Error.WriteLineAsync($"Fatal startup error: {ex}");
    await Console.Error.FlushAsync();
    try
    {
        app?.Logger.LogCritical(ex, "IntoChat OS kernel terminated with a fatal startup error.");
    }
    catch (Exception logEx) when (logEx is not OutOfMemoryException)
    {
        await Console.Error.WriteLineAsync($"Startup logger already disposed: {logEx.Message}");
    }
    Environment.ExitCode = 1;
}
finally
{
    if (app is not null)
    {
        await app.DisposeAsync();
    }

    if (pid1 is not null)
    {
        if (cleanShutdown)
        {
            pid1.WatchdogAndCommitter.DisarmForIntentionalShutdown();
            await pid1.SignalSupervisor.ExecuteFinalShutdownAsync();
        }

        await pid1.DisposeAsync();
    }
}
