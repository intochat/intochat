using System.Diagnostics;
using IntoChat.Host.Configuration;
using IntoChat.OS.Supervisor;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;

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

    [Theory]
    [InlineData("--IntoChatOS:Home=./data")]
    [InlineData("/intochatos:home=./data")]
    [InlineData("IntoChatOS:Home=./data")]
    [InlineData("--IntoChatOS:Home", "./data")]
    public void ARelativeHomeOnTheCommandLineIsTheSameFolderForTheKernel(params string[] homeArgs)
    {
        string[] args = ["--urls=http://127.0.0.1:1", .. homeArgs, "--IntoChatOS:Topology=local"];
        var home = SupervisedProcessStart.ResolveHome(args);

        var start = Kernel(home, args);

        // The kernel reads its arguments like this, in a working folder of its own.
        var seenByTheKernel = new ConfigurationBuilder().AddCommandLine([.. start.ArgumentList]).Build();
        Assert.Equal(Path.GetFullPath("data"), home.RootPath);
        Assert.Equal(home.RootPath, seenByTheKernel[IntoChatOSNames.HomeKey]);
        Assert.Equal(home.RootPath, HomeOf(start));
        Assert.Equal("local", seenByTheKernel[IntoChatOSNames.TopologyKey]);
        Assert.Equal("http://127.0.0.1:1", seenByTheKernel["urls"]);
    }

    private static ProcessStartInfo Kernel(SovereignHome home, params string[] args)
        => SupervisedProcessStart.Kernel("/bundle/IntoChat.Kernel", args, home, Endpoints, "hash", postgresConnectionString: null);

    private static ProcessStartInfo Shell(SovereignHome home)
        => SupervisedProcessStart.Shell("/bundle/shell", home, "http://127.0.0.1:2", "presence");

    private static string? HomeOf(ProcessStartInfo start)
        => start.Environment.TryGetValue("IntoChatOS__Home", out var value) ? value : null;
}
