using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Kernel;
using IntoChat.OS.Kernel.Composition.Kernel;

if (args.Length > 0 && string.Equals(args[0], PinVaultCliLauncher.CustodyWrapFlag, StringComparison.Ordinal))
{
    Environment.ExitCode = await PinVaultCliLauncher.RunCustodyWrapAsync(
        args,
        Console.OpenStandardInput(),
        Console.OpenStandardOutput(),
        config: null,
        CancellationToken.None);
    return;
}

if (args.Length > 0 && string.Equals(args[0], PinVaultCliLauncher.PinReceiverFlag, StringComparison.Ordinal))
{
    Environment.ExitCode = await PinVaultCliLauncher.RunPinReceiverAsync(
        args,
        Console.OpenStandardInput(),
        config: null,
        CancellationToken.None);
    return;
}

WebApplication? app = null;
IBootstrapStrategy? bootstrap = null;
try
{
    bootstrap = KernelBootstrapHosting.SelectBootstrapStrategy(args);
    var builder = WebApplication.CreateBuilder(args);
    _ = builder.RegisterEnvironmentProfile(bootstrap);
    builder.AddIntoChatOSKernel();

    app = builder.Build();
    app.MapIntoChatOSKernel();
    bootstrap.OnApplicationBuilt(app);

    Environment.ExitCode = await app.RunIntoChatOSKernelAsync(args);
    bootstrap.MarkIntentionalShutdown();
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

    if (bootstrap is not null)
    {
        await bootstrap.DisposeAsync();
    }
}
