using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Infrastructure.HostEdge;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using IntoChat.OS.Modules.Workspace;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Modules.AI;

public sealed class M3NonGitDelegationAndConsentFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _nonGitRoot = PathConfinement.Normalize(Directory.CreateTempSubdirectory("m3-nongit-").FullName);

    [Fact]
    public async Task InoWorkbenchNeuron_DelegateMission_SupportsConsentedNonGitFolder()
    {
        var brain = new BrainId("b-nongit");
        var probe = new StaticEnvProbe(new ToolEnvironmentSnapshot("Windows 11", "X64", "pwsh", [_nonGitRoot], [], DateTimeOffset.UtcNow));
        await using var os = TestOS.Local(o => o.Services = new ServiceCollection()
            .AddSingleton<IToolEnvironmentProbe>(probe)
            .AddSingleton<ILocalDevBoxExecutor>(new NoopDevBoxExecutor())
            .AddSingleton<IProcessRunner>(new NoopProcessRunner())
            .BuildServiceProvider())
            .Register<InoWorkbenchNeuron>();

        var owner = TestCallers.Stand(os.Edge.Person("alice", "alice", brain), Standing.Owner);
        using (os.Edge.Enter(owner))
        {
            var workbench = os.Get<IInoWorkbench>(new NeuronId(brain, "ino.workbench", IInoWorkbench.DefaultKey));
            var result = await workbench.DelegateMission("Inspect files without git", "software-engineering", "main", Ct);

            Assert.True(result.Routed);
            Assert.Contains("non-git", result.Summary, StringComparison.OrdinalIgnoreCase);
            var page = await os.Journal(brain).Read(0, 20, Ct);
            var routed = Assert.Single(page.Signals.Select(static s => s.Signal).OfType<ExperienceRequestRouted>());
            Assert.Contains("non-git consented-folder", routed.Text, StringComparison.Ordinal);
            Assert.Contains(_nonGitRoot, routed.Text, StringComparison.Ordinal);
        }
    }

    public void Dispose() => TempDirectory.DeleteIfPresent(_nonGitRoot);

    private sealed class StaticEnvProbe(ToolEnvironmentSnapshot snapshot) : IToolEnvironmentProbe
    {
        public Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken cancellationToken = default) => Task.FromResult(snapshot);
        public void InvalidateCache(string? brainId = null) { }
    }

    private sealed class NoopDevBoxExecutor : ILocalDevBoxExecutor
    {
        public Task<DevBoxAgentResponse> ExecuteAsync(DevBoxAgentRequest request, CancellationToken ct = default)
            => Task.FromResult(new DevBoxAgentResponse(true));
    }

    private sealed class NoopProcessRunner : IProcessRunner
    {
        public Task<HostProcessResult> RunAsync(string executable, string[] args, string workingDirectory, IReadOnlyDictionary<string, string>? environment = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new HostProcessResult(0, string.Empty, string.Empty));
        public int Detach(string file, string[] args, string workingDirectory) => 0;
    }
}
