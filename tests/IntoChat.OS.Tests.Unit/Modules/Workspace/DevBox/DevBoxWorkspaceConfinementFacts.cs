using System.Security;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.DevBox;

public sealed class DevBoxWorkspaceConfinementFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/etc")]
    [InlineData("/etc/passwd")]
    [InlineData("../../etc")]
    [InlineData("../outside")]
    [InlineData("/")]
    public void RemoteModeRejectsEscapingOrRootedWorkspaceRootOutsideBase(string escapingRoot)
    {
        var req = new DevBoxAgentRequest("job-1", "owner", "main", "status", WorkspaceRoot: escapingRoot);

        Assert.Throws<SecurityException>(() => DevBoxWorkspaceCore.ResolveRepoRoot(req, allowExplicitLocalOwnerRoot: false));
    }

    [Fact]
    public async Task RemoteCoreExecuteAsyncRefusesEtcAndTraversalRoots()
    {
        var core = CreateRemoteCore();

        var etcResponse = await core.ExecuteAsync(
            new DevBoxAgentRequest("job-etc", "owner", "main", "list-files", WorkspaceRoot: "/etc"),
            Ct);
        var relResponse = await core.ExecuteAsync(
            new DevBoxAgentRequest("job-rel", "owner", "main", "list-files", WorkspaceRoot: "../../etc"),
            Ct);

        Assert.False(etcResponse.Ok);
        Assert.False(relResponse.Ok);
        Assert.Contains("escape", etcResponse.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("escape", relResponse.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LocalOwnerModeAllowsNonSystemWorkspaceAndRejectsSystemDirectories()
    {
        var tempOwnerRoot = Path.Combine(Path.GetTempPath(), "devbox-owner-root-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var validReq = new DevBoxAgentRequest("job-ok", "owner", "main", "status", WorkspaceRoot: tempOwnerRoot);
            var resolved = DevBoxWorkspaceCore.ResolveRepoRoot(validReq, allowExplicitLocalOwnerRoot: true);
            Assert.Equal(PathConfinement.Normalize(tempOwnerRoot), resolved);

            var sshDir = Path.Combine(tempOwnerRoot, ".ssh");
            foreach (var badRoot in new[] { "/etc", "/proc", "/sys", "/root", @"C:\Windows\System32", @"C:\Program Files\Demo", sshDir })
            {
                var badReq = new DevBoxAgentRequest("job-bad", "owner", "main", "status", WorkspaceRoot: badRoot);
                Assert.Throws<SecurityException>(() => DevBoxWorkspaceCore.ResolveRepoRoot(badReq, allowExplicitLocalOwnerRoot: true));
            }
        }
        finally
        {
            CleanupDirectory(tempOwnerRoot);
        }
    }

    [Fact]
    public async Task DevBoxNeuronForwardsWorkspaceRootToExecReadFileAndRoslynAndEmitsSignals()
    {
        var tempWorkspace = Path.Combine(Path.GetTempPath(), "devbox-neuron-root-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempWorkspace);
        var processRunner = new RecordingProcessRunner();

        try
        {
            await using var os = CreateDevBoxTestOs(processRunner);

            // Non-person/kernel/module callers cannot bind a custom WorkspaceRoot.
            var ownerPerson = new Actor.Person("owner", "owner");
            using (os.Edge.Enter(os.Edge.App("app-1", ownerPerson, OwnerBrain)))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    os.Brain.DevBox().EnsureReady(
                        new DevBoxSpec(PreferredPlacement: DevBoxPlacementKind.LocalDirect, WorkspaceRoot: tempWorkspace),
                        Ct));
            }

            using (os.Edge.Enter(os.Edge.Agent(ownerPerson, OwnerBrain)))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    os.Brain.DevBox().EnsureReady(
                        new DevBoxSpec(PreferredPlacement: DevBoxPlacementKind.LocalDirect, WorkspaceRoot: tempWorkspace),
                        Ct));
            }

            using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
            {
                var devBox = os.Brain.DevBox();
                var ready = await devBox.EnsureReady(
                    new DevBoxSpec(PreferredPlacement: DevBoxPlacementKind.LocalDirect, WorkspaceRoot: tempWorkspace),
                    Ct);

                var expectedRoot = PathConfinement.Normalize(tempWorkspace);
                Assert.Equal(DevBoxLifecycleState.Ready, ready.Lifecycle);
                Assert.Equal(expectedRoot, ready.Placement.WorkspaceRoot);

                await devBox.WriteFile("Program.cs", "Console.WriteLine(\"hello\");", ct: Ct);
                var readBack = await devBox.ReadFile("Program.cs", ct: Ct);
                Assert.Contains("hello", readBack, StringComparison.Ordinal);

                var files = await devBox.ListFiles(".", ct: Ct);
                Assert.Contains("Program.cs", files);

                var execResult = await devBox.Exec("dotnet", ["build"], ct: Ct);
                Assert.Equal(0, execResult.ExitCode);
                Assert.Equal(expectedRoot, processRunner.LastWorkingDirectory);
                Assert.Equal("dotnet", processRunner.LastExecutable);

                var roslynState = await os.Brain.DevBoxRoslyn().State(Ct);
                Assert.Equal("main", roslynState.DevBoxKey);

                var neuronId = new NeuronId(OwnerBrain, "devbox", "main");
                var readySignals = os.Journal(OwnerBrain).Signals(neuronId).Select(static e => e.Signal).OfType<DevBoxReadyChanged>().ToArray();
                Assert.Contains(readySignals, s => s.Lifecycle == DevBoxLifecycleState.Ready && s.WorkspaceRoot == expectedRoot);

                var mutationSignals = os.Journal(OwnerBrain).Signals(neuronId).Select(static e => e.Signal).OfType<DevBoxWorkspaceMutated>().ToArray();
                Assert.Contains(mutationSignals, s => s.Operation == "write-file" && s.Target == "Program.cs");
                Assert.Contains(mutationSignals, s => s.Operation == "exec" && s.Target == "dotnet" && s.ExitCode == 0);
            }
        }
        finally
        {
            CleanupDirectory(tempWorkspace);
        }
    }

    private static DevBoxWorkspaceCore CreateRemoteCore()
        => new(
            allowExplicitLocalOwnerRoot: false,
            runProcess: static (_, _, _, _, _, _) => Task.FromResult(new HostProcessResult(0, string.Empty, string.Empty)),
            getRoslynEngine: static () => throw new InvalidOperationException("Not used in path confinement check."),
            aspire: new DevBoxAspireHooks(
                static (_, _, _, _, _) => throw new InvalidOperationException("Not used"),
                static _ => throw new InvalidOperationException("Not used"),
                static _ => [],
                static (_, _, _) => [],
                static (_, _, _) => []),
            clock: TimeProvider.System,
            logger: NullLogger.Instance);

    private static TestOS CreateDevBoxTestOs(RecordingProcessRunner processRunner)
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        DevBoxModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        services.RemoveAll<IProcessRunner>();
        services.AddSingleton<IProcessRunner>(processRunner);
        var provider = services.BuildServiceProvider();

        var os = TestOS.Local(options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = provider;
        });
        os.Register(typeof(DevBoxModule).Assembly);
        return os;
    }

    private static void CleanupDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp directory.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp directory.
        }
    }

    private sealed class RecordingProcessRunner : IProcessRunner
    {
        public string? LastExecutable { get; private set; }
        public string? LastWorkingDirectory { get; private set; }

        public Task<HostProcessResult> RunAsync(
            string file,
            string[] args,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct)
        {
            LastExecutable = file;
            LastWorkingDirectory = workingDirectory;
            return Task.FromResult(new HostProcessResult(0, "ok", string.Empty));
        }

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }
}
