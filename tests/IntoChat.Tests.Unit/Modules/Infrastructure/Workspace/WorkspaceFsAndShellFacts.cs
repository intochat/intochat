using IntoChat.Access;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Host;
using IntoChat.Host.Machine;
using IntoChat.Modules.Infrastructure.Workspace;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.Infrastructure.Workspace;

public sealed class WorkspaceFsAndShellFacts : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ws-fs-facts-" + Guid.NewGuid().ToString("N"));

    public WorkspaceFsAndShellFacts() => _ = Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task FsWriteEditReadGlobAndGrepOperateInsideConsentedRoot()
    {
        await using var os = await CreateHostAsync(_root);
        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-1"));
        var fs = os.Get<IWorkspaceFs>(new NeuronId(new BrainId("owner"), "fs", IWorkspaceFs.DefaultKey));

        var file = Path.Combine(_root, "src", "hello.txt");
        _ = await fs.Write(file, "line1\nline2\nline3\n", createDirs: true, TestContext.Current.CancellationToken);

        var edit = await fs.Edit(file, "line2", "updated2", replaceAll: false, TestContext.Current.CancellationToken);
        Assert.Equal(1, edit.Replacements);
        Assert.Contains("-line2", edit.DiffPreview, StringComparison.Ordinal);
        Assert.Contains("+updated2", edit.DiffPreview, StringComparison.Ordinal);

        var read = await fs.Read(file, startLine: 2, lineCount: 1, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(read.IsBinary);
        Assert.Equal("updated2", read.Content);

        var globbed = await fs.Glob("**/*.txt", cancellationToken: TestContext.Current.CancellationToken);
        _ = Assert.Single(globbed);

        var grepped = await fs.Grep("updated2", cancellationToken: TestContext.Current.CancellationToken);
        var match = Assert.Single(grepped.Matches);
        Assert.Equal(2, match.LineNumber);
    }

    [Fact]
    public async Task FsAndShellRejectCallsOutsideConsentedRootsWhenEmpty()
    {
        await using var os = await CreateHostAsync();
        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-3"));
        var fs = os.Get<IWorkspaceFs>(new NeuronId(new BrainId("owner"), "fs", IWorkspaceFs.DefaultKey));
        var shell = os.Get<IShell>(new NeuronId(new BrainId("owner"), "os.shell", IShell.DefaultKey));

        _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
            fs.Read(Path.Combine(_root, "missing.txt"), cancellationToken: TestContext.Current.CancellationToken));
        _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
            shell.Run("echo hi", cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ShellRunExecAndWhichExecuteWithSessionLease()
    {
        await using var os = await CreateHostAsync();
        using (os.Edge.EnterKernel(new BrainId("owner")))
        {
            await GetHostAccess(os).GrantSessionLease("conv-4", _root, singleUseReadOnly: false);
        }

        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-4"));
        var shell = os.Get<IShell>(new NeuronId(new BrainId("owner"), "os.shell", IShell.DefaultKey));

        var which = await shell.Which("dotnet", TestContext.Current.CancellationToken);
        Assert.True(which.Found);
        Assert.False(string.IsNullOrWhiteSpace(which.ResolvedPath));

        var exec = await shell.Run("dotnet --version", shell: "exec", workingDirectory: _root, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(0, exec.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(exec.StandardOutput));
    }

    [Fact]
    public async Task SingleUseLeaseIsDeniedForShellAndWriteAndConsumedByGlob()
    {
        await using var os = await CreateHostAsync();
        var sampleFile = Path.Combine(_root, "once.txt");
        await File.WriteAllTextAsync(sampleFile, "line1\nline2", TestContext.Current.CancellationToken);
        using (os.Edge.EnterKernel(new BrainId("owner")))
        {
            await GetHostAccess(os).GrantSessionLease("conv-once", _root, singleUseReadOnly: true);
        }

        using var scope = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), new BrainId("owner"), "conv-once"));
        var fs = os.Get<IWorkspaceFs>(new NeuronId(new BrainId("owner"), "fs", IWorkspaceFs.DefaultKey));
        var shell = os.Get<IShell>(new NeuronId(new BrainId("owner"), "os.shell", IShell.DefaultKey));

        _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
            shell.Run("echo nope", workingDirectory: _root, cancellationToken: TestContext.Current.CancellationToken));
        _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
            fs.Write(Path.Combine(_root, "w.txt"), "x", cancellationToken: TestContext.Current.CancellationToken));

        var globbed = await fs.Glob("*.txt", cancellationToken: TestContext.Current.CancellationToken);
        _ = Assert.Single(globbed);
        _ = await Assert.ThrowsAsync<ConfinementDenied>(() =>
            fs.Read(sampleFile, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static IHostAccess GetHostAccess(TestHost os)
        => os.Get<IHostAccess>(new NeuronId(new BrainId("owner"), "host.access", $"owner:{os.Services.GetRequiredService<MachineId>().Value}"));

    private static async Task<TestHost> CreateHostAsync(params string[] roots)
    {
        var machineRoot = roots.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "ws-fs-machine-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(machineRoot);
        var machine = new MachineId(Path.Combine(machineRoot, ".machine-id"));
        var services = new ServiceCollection();
        _ = services.AddSingleton(machine);
        var provider = services.BuildServiceProvider();
        var os = TestHost.Local(options => options.Services = provider).Register(typeof(IntoChat.Provisioning.ProvisioningModule).Assembly);
        using (os.Edge.EnterKernel(new BrainId("owner")))
        {
            var access = GetHostAccess(os);
            foreach (var root in roots)
            {
                await access.AllowRoot(root);
            }
        }

        return os;
    }
}
