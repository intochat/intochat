using IntoChat.Host.Custody.PinVault;
using IntoChat.Host.Strategies;
using IntoChat.Kernel;
using IntoChat.Kernel.Composition.Kernel;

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

var isPid1 = args.Any(static a => string.Equals(a, "--pid1", StringComparison.Ordinal));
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

    if (isPid1)
    {
        RuntimeShutdownEndpoints.ExecutePid1PowerSyscallIfLinux(RuntimeShutdownEndpoints.ConsumePendingPid1PowerIntent());
    }
}
