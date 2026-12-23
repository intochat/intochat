using IntoChat.Host.Strategies;
using IntoChat.Kernel;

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
