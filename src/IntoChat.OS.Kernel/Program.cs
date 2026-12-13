using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel;

WebApplication? app = null;
try
{
    var builder = WebApplication.CreateBuilder(args);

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

    Environment.ExitCode = await app.RunIntoChatOSKernelAsync(args);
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
}
