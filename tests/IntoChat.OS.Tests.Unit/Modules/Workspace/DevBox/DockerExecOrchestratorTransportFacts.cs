using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Workspace.DevBox;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.DevBox;

public sealed class DockerExecOrchestratorTransportFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CallAsync_DiscoversAspireSuffixedContainer_AndCachesIt()
    {
        var calls = new List<(string File, string[] Args)>();
        var runner = new FakeProcessRunner((file, args) =>
        {
            calls.Add((file, args));
            if (args.Length >= 3 && args[0] == "exec" && args[2] == "devcontainer-orchestrator")
            {
                return new HostProcessResult(1, string.Empty, "Error response from daemon: No such container: devcontainer-orchestrator");
            }
            if (args.Length >= 1 && args[0] == "ps")
            {
                return new HostProcessResult(0, "other-container\ndevcontainer-orchestrator-crmhyvmx\n", string.Empty);
            }
            if (args.Length >= 3 && args[0] == "exec" && args[2] == "devcontainer-orchestrator-crmhyvmx")
            {
                return new HostProcessResult(0, "{\"ok\":true,\"result\":{\"slots\":[]}}", string.Empty);
            }
            return new HostProcessResult(1, string.Empty, "unexpected");
        });

        var transport = new DockerExecOrchestratorTransport("devcontainer-orchestrator", "/run/orch.sock", runner);

        var first = await transport.CallAsync("operator_pool", null, Ct);
        var second = await transport.CallAsync("operator_pool", null, Ct);

        Assert.True(first.Ok);
        Assert.True(second.Ok);
        Assert.Equal(4, calls.Count);
        Assert.Equal("ps", calls[1].Args[0]);
        Assert.Equal("devcontainer-orchestrator-crmhyvmx", calls[2].Args[2]);
        Assert.Equal("devcontainer-orchestrator-crmhyvmx", calls[3].Args[2]);
    }

    [Fact]
    public async Task CallAsync_ExactContainerMatch_DoesNotRunDockerPs()
    {
        var calls = new List<string[]>();
        var runner = new FakeProcessRunner((_, args) =>
        {
            calls.Add(args);
            return new HostProcessResult(0, "{\"ok\":true,\"result\":{}}", string.Empty);
        });

        var transport = new DockerExecOrchestratorTransport("devcontainer-orchestrator", "/run/orch.sock", runner);

        var resp = await transport.CallAsync("operator_pool", null, Ct);

        Assert.True(resp.Ok);
        Assert.Single(calls);
        Assert.Equal("exec", calls[0][0]);
    }

    private sealed class FakeProcessRunner(Func<string, string[], HostProcessResult> handler) : IProcessRunner
    {
        public Task<HostProcessResult> RunAsync(
            string file,
            string[] args,
            string workingDirectory,
            IReadOnlyDictionary<string, string>? environment,
            CancellationToken ct)
            => Task.FromResult(handler(file, args));

        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }
}
