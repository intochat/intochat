using IntoChat.Host.Strategies;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Hosting;

if (args is ["skill", .. var skillArgs])
{
    Environment.ExitCode = await SkillCliCommand.RunAsync(skillArgs, CancellationToken.None);
    return;
}

WebApplication? app = null;
IBootstrapStrategy? bootstrap = null;
try
{
    bootstrap = KernelBootstrapHosting.SelectBootstrapStrategy(args);
    var builder = WebApplication.CreateSlimBuilder(args);
    builder.WebHost.UseKestrelHttpsConfiguration();
#if !INTOCHAT_OS_AOT
    if (builder.Environment.IsDevelopment())
    {
        builder.WebHost.UseStaticWebAssets();
    }
#endif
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
