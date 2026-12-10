using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

public sealed class LocalResetFacts
{
    private const string Hash = "5ef44d53ff0123456789";
    private static readonly string Repo = Path.GetFullPath("/fake/repo");
    private static readonly string Local = Path.GetFullPath("/fake/local");
    private static readonly string Secrets = Path.GetFullPath("/fake/secrets/id");
    private static readonly string WorkDir = Path.Combine(Repo, ".intochat-os");
    private static readonly string Home = Path.GetFullPath("/fake/home");
    // reset clears <Home>/state, never the rest of the Home.
    private static readonly string Runtime = Path.Combine(Home, "state");

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "x";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class FakeFileSystem : IResetFileSystem
    {
        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase) { WorkDir, Runtime, Secrets };
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase) { Path.Combine(Local, "IntoChatOS", "machine-id") };
        public HashSet<string> Reparse { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Deleted { get; } = [];
        public bool DirectoryExists(string path) => Directories.Contains(path);
        public bool FileExists(string path) => Files.Contains(path);
        public IReadOnlyList<(string Name, long Bytes)> Children(string directory) => [("brain-store", 10), ("x.log", 5)];
        public bool IsReparsePoint(string path) => Reparse.Contains(path);
        public void Delete(string path) => Deleted.Add(path);
    }

    private sealed class FakeDocker : IDockerCli
    {
        public List<string> Containers { get; } = ["Modules-storage-5ef44d53", "Modules-storage-aaaaaaaa", "unrelated"];
        public List<string> Volumes { get; } = ["intochat.os.apphost-5ef44d53ff-Modules-storage-data", "intochat.os.apphost-1111111111-Modules-storage-data", "intochat-os-csharp-cache", "other"];
        public List<string> Removed { get; } = [];
        public Task<IReadOnlyList<string>> ContainerNamesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(Containers);
        public Task<IReadOnlyList<string>> VolumeNamesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(Volumes);
        public Task RemoveContainerAsync(string name, CancellationToken cancellationToken) { Removed.Add("container:" + name); return Task.CompletedTask; }
        public Task RemoveVolumeAsync(string name, CancellationToken cancellationToken) { Removed.Add("volume:" + name); return Task.CompletedTask; }
    }

    // Docker that cannot answer, as RealDockerCli reports it: a failed command, never an empty list.
    private sealed class FailingDocker(string detail) : IDockerCli
    {
        public Task<IReadOnlyList<string>> ContainerNamesAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(detail);
        public Task<IReadOnlyList<string>> VolumeNamesAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(detail);
        public Task RemoveContainerAsync(string name, CancellationToken cancellationToken) => throw new InvalidOperationException(detail);
        public Task RemoveVolumeAsync(string name, CancellationToken cancellationToken) => throw new InvalidOperationException(detail);
    }

    private static (LocalReset Reset, FakeFileSystem Fs, FakeDocker Docker, StringWriter Out) Make(string environment = "Development", bool runMode = true, string answer = "yes", bool interactive = true)
    {
        var fs = new FakeFileSystem();
        var docker = new FakeDocker();
        var output = new StringWriter();
        return (new LocalReset(new FakeEnvironment(environment), runMode, Repo, Local, Home, Hash, Secrets, fs, docker, new StringReader(answer + "\n"), output, interactive), fs, docker, output);
    }

    [Fact]
    public async Task LocalReset_EnforcesEnvironmentSafetyCheckoutHashPlansPromptingSecretsAndReparsePoints()
    {
        var ct = TestContext.Current.CancellationToken;
        var (prod, prodFs, prodDocker, prodOut) = Make("Production");
        Assert.Equal(1, await prod.RunAsync(["--yes"], ct));
        Assert.Empty(prodFs.Deleted);
        Assert.Empty(prodDocker.Removed);
        Assert.Contains("refused", prodOut.ToString());

        var (pub, pubFs, pubDocker, _) = Make(runMode: false);
        Assert.Equal(1, await pub.RunAsync(["--yes"], ct));
        Assert.Empty(pubFs.Deleted);
        Assert.Empty(pubDocker.Removed);

        var (planReset, _, planDocker, _) = Make();
        Assert.Equal(
            ["directory:" + WorkDir, "directory:" + Runtime, "container:Modules-storage-5ef44d53",
             "volume:intochat.os.apphost-5ef44d53ff-Modules-storage-data", "volume:intochat-os-csharp-cache"],
            (await planReset.BuildPlanAsync(false, false, ct)).Select(t => t.Kind + ":" + t.Reference));

        planDocker.Containers.AddRange(["Modules-ollama-5ef44d53", "ai-ollama-5ef44d53", "ai-ollama-aaaaaaaa", "Modules-searxng-5ef44d53", "Modules-ollama-openwebui-5ef44d53", "web-searxng-5ef44d53", "ai-ollama-openwebui-5ef44d53", "web-searxng-aaaaaaaa"]);
        var containers = (await planReset.BuildPlanAsync(false, false, ct)).Where(t => t.Kind == "container").Select(t => t.Reference).ToArray();
        Assert.All(["Modules-ollama-5ef44d53", "ai-ollama-5ef44d53", "Modules-searxng-5ef44d53", "Modules-ollama-openwebui-5ef44d53", "web-searxng-5ef44d53", "ai-ollama-openwebui-5ef44d53"], n => Assert.Contains(n, containers));
        Assert.DoesNotContain("ai-ollama-aaaaaaaa", containers);
        Assert.DoesNotContain("web-searxng-aaaaaaaa", containers);

        var (dry, dryFs, dryDocker, dryOut) = Make(answer: "yes");
        Assert.Equal(0, await dry.RunAsync(["--list"], ct));
        Assert.Empty(dryFs.Deleted);
        Assert.Empty(dryDocker.Removed);
        Assert.DoesNotContain("Type yes", dryOut.ToString());

        var (aborted, abFs, abDocker, abOut) = Make(answer: "no");
        Assert.Equal(0, await aborted.RunAsync([], ct));
        Assert.Empty(abFs.Deleted);
        Assert.Contains("aborted", abOut.ToString());

        var (ok, okFs, okDocker, _) = Make();
        Assert.Equal(0, await ok.RunAsync([], ct));
        Assert.Equal([WorkDir, Runtime], okFs.Deleted);
        Assert.Equal(["container:Modules-storage-5ef44d53", "volume:intochat.os.apphost-5ef44d53ff-Modules-storage-data", "volume:intochat-os-csharp-cache"], okDocker.Removed);
        Assert.DoesNotContain(Secrets, okFs.Deleted);
        Assert.DoesNotContain(okFs.Deleted, p => p.EndsWith("machine-id"));
        Assert.DoesNotContain(okDocker.Removed, r => r.Contains("aaaaaaaa") || r.Contains("1111111111") || r.Contains("other") || r.Contains("unrelated"));

        var (inc, incFs, _, _) = Make();
        await inc.RunAsync(["--include-secrets", "--include-machine-id"], ct);
        Assert.Contains(Secrets, incFs.Deleted);
        Assert.Contains(incFs.Deleted, p => p.EndsWith("machine-id"));

        var (rep, repFs, _, repOut) = Make();
        repFs.Reparse.Add(Runtime);
        await rep.RunAsync([], ct);
        Assert.DoesNotContain(Runtime, repFs.Deleted);
        Assert.Contains("reparse point", repOut.ToString());

        var (nonIntNo, nonIntNoFs, _, _) = Make(interactive: false);
        Assert.Equal(1, await nonIntNo.RunAsync([], ct));
        Assert.Empty(nonIntNoFs.Deleted);

        var (nonIntYes, nonIntYesFs, _, _) = Make(interactive: false);
        Assert.Equal(0, await nonIntYes.RunAsync(["--yes"], ct));
        Assert.Equal(2, nonIntYesFs.Deleted.Count);
    }

    [Fact]
    public async Task LocalReset_ReportsFailureWhenDockerCannotAnswer()
    {
        var ct = TestContext.Current.CancellationToken;
        var fs = new FakeFileSystem();
        var output = new StringWriter();
        var reset = new LocalReset(
            new FakeEnvironment("Development"), true, Repo, Local, Home, Hash, Secrets, fs,
            new FailingDocker("Command 'docker ps -a' failed with exit code 1. Cannot connect to the Docker daemon."),
            new StringReader("yes\n"), output, interactive: true);

        Assert.Equal(1, await reset.RunAsync(["--yes"], ct));
        Assert.Contains("reset failed", output.ToString());
        Assert.Contains("Cannot connect to the Docker daemon", output.ToString());
        Assert.DoesNotContain("Nothing to reset.", output.ToString());
        Assert.Empty(fs.Deleted);
    }
}
