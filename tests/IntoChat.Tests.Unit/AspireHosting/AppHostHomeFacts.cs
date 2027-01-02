using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class AppHostHomeFacts
{
    private static readonly string Requested = Path.Combine(Path.GetTempPath(), "intochat-apphost-home");

    [Theory]
    [InlineData(SovereignHome.AmnesicToken)]
    [InlineData(SovereignHome.MemoryToken)]
    public async Task TheKernelOfAnAmnesicAppHostGetsTheToken(string token)
        => Assert.Equal(token, await KernelHomeAsync(token));

    [Fact]
    public async Task TheKernelGetsTheFullPathOfARequestedHome()
        => Assert.Equal(Requested, await KernelHomeAsync(Path.Combine(Requested, "..", "intochat-apphost-home")));

    [Fact]
    public void TheHomeKeyComesBeforeTheLauncherVariableAndBothBeforeTheAppHostsOwnFolder()
    {
        var launcher = Path.Combine(Path.GetTempPath(), "intochat-apphost-launcher");

        Assert.Equal(Requested, Resolve(Requested, launcher).RootPath);
        Assert.Equal(launcher, Resolve(null, launcher).RootPath);
        Assert.True(Resolve(null, SovereignHome.AmnesicToken).IsInMemory);

        // An AppHost that nobody gave a home must not open, or reset, the home of an installed IntoChat.
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire"),
            Resolve(null, null).ForChildProcess);
    }

    private static SovereignHome Resolve(string? key, string? launcherVariable)
        => IntoChatOSHome.Resolve(
            new ConfigurationBuilder().AddInMemoryCollection([new(IntoChatOSNames.HomeKey, key)]).Build(),
            name => name == "INTOCHAT_HOME" ? launcherVariable : null);

    private static async Task<object?> KernelHomeAsync(string home)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { Args = [], DisableDashboard = true });
        builder.Configuration[IntoChatOSNames.HomeKey] = home;
        builder.Configuration[IntoChatOSNames.ShellEnabledKey] = "false";
        var kernel = builder.AddExecutable("kernel", "unused", ".").WithHttpEndpoint(name: "http").WithIntoChatKernel(builder.AddIntoChatOS("modules"));

        var environment = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var context = new EnvironmentCallbackContext(
            builder.ExecutionContext, kernel.Resource, environment, TestContext.Current.CancellationToken);
        foreach (var callback in kernel.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        return environment.GetValueOrDefault("IntoChatOS__Home");
    }
}
