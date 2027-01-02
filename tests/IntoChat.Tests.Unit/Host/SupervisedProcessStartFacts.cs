using System.Diagnostics;
using IntoChat.OS.Supervisor;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Host;

public sealed class SupervisedProcessStartFacts
{
    private static readonly KernelEndpoints Endpoints = new(null, "/run/endpoint.txt", "http://127.0.0.1:1", "token");

    [Fact]
    public void TheKernelAndTheShellGetTheSameHome()
    {
        var home = TestSovereignHome.Temporary();

        Assert.Equal(home.RootPath, HomeOf(Kernel(home)));
        Assert.Equal(home.RootPath, HomeOf(Shell(home)));
    }

    [Theory]
    [InlineData(SovereignHome.AmnesicToken)]
    [InlineData(SovereignHome.MemoryToken)]
    public void AnAmnesicHomeIsPassedOnAsItsToken(string token)
    {
        var home = TestSovereignHome.At(token);

        Assert.Equal(token, HomeOf(Kernel(home)));
        Assert.Equal(token, HomeOf(Shell(home)));
    }

    [Fact]
    public void AHomeOnTheKernelsCommandLineIsTheSupervisorsHomeToo()
    {
        var path = TestSovereignHome.Temporary().RootPath;

        Assert.Equal(path, SupervisedProcessStart.ResolveHome([$"--IntoChatOS:Home={path}"]).RootPath);
    }

    private static ProcessStartInfo Kernel(SovereignHome home)
        => SupervisedProcessStart.Kernel("/bundle/IntoChat.Kernel", [], home, Endpoints, "hash", postgresConnectionString: null);

    private static ProcessStartInfo Shell(SovereignHome home)
        => SupervisedProcessStart.Shell("/bundle/shell", home, "http://127.0.0.1:2", "presence");

    private static string? HomeOf(ProcessStartInfo start)
        => start.Environment.TryGetValue("IntoChatOS__Home", out var value) ? value : null;
}
