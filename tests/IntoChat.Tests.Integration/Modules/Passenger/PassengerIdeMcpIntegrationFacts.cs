using System.Text.Json;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Kernel;
using IntoChat.Kernel;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.Mcp;
using IntoChat.Modules.Passenger;
using IntoChat.Testing;
using Microsoft.Extensions.AI;

namespace IntoChat.Tests.Integration.Modules.Passenger;

public sealed class PassengerIdeMcpIntegrationFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PassengerIdeOpensIntoChatRepositoryViaMcpAndExposesToolsToInoAndCodebaseSession()
    {
        var repoRoot = FindIntoChatRepoRoot();
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        _ = os.Register<McpToolConnection>();
        _ = os.Register<PassengerIdeNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        await VerifyPassengerWorkspaceAsync(os, repoRoot);
        await os.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(OwnerBrain, IPassengerIde.McpConnectionName)).DisconnectServer(Ct);
    }

    private static async Task VerifyPassengerWorkspaceAsync(TestHost os, string repoRoot)
    {
        var ide = os.Get<IPassengerIde>(new NeuronId(OwnerBrain, IPassengerIde.TypeName, IPassengerIde.DefaultKey));
        var opened = await ide.Open(repoRoot, Ct);
        Assert.True(opened.Connected);
        Assert.Equal(Path.GetFullPath(repoRoot), opened.WorkspacePath);

        var toolNames = (await ide.ListTools(ct: Ct)).Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("workspace", toolNames);
        Assert.Contains("find_symbol", toolNames);
        Assert.Contains("outline", toolNames);
        Assert.Contains("diagnostics", toolNames);

        var workspaceResult = await ide.RunTool("workspace", "{}", Ct);
        Assert.False(workspaceResult.IsError, workspaceResult.Text);
        AssertIntoChatWorkspaceJson(workspaceResult.Text);
    }

    private static void AssertIntoChatWorkspaceJson(string rawText)
    {
        using var workspaceDoc = JsonDocument.Parse(ExtractFirstJsonObject(rawText));
        var solutionPath = workspaceDoc.RootElement.GetProperty("solution").GetString();
        Assert.NotNull(solutionPath);
        Assert.EndsWith("IntoChat.slnx", solutionPath!, StringComparison.OrdinalIgnoreCase);

        var projectNames = workspaceDoc.RootElement.GetProperty("projects")
            .EnumerateArray()
            .Select(static p => p.GetProperty("name").GetString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("IntoChat.Software", projectNames);
        Assert.Contains("IntoChat.OS", projectNames);
        Assert.DoesNotContain("IntoChat.Runtime", projectNames);
        Assert.DoesNotContain("IntoChat.BrainHost", projectNames);
        Assert.DoesNotContain("IntoChat.Persistence", projectNames);
        Assert.DoesNotContain("IntoChat.Custody", projectNames);
        Assert.DoesNotContain("IntoChat.Provisioning", projectNames);
        Assert.DoesNotContain("IntoChat.Worker", projectNames);
        Assert.DoesNotContain("IntoChat.Roslyn", projectNames);
    }

    private static string FindIntoChatRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx"))) { return dir.FullName; }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx from test base directory.");
    }

    private static string ExtractFirstJsonObject(string raw)
    {
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        return start >= 0 && end > start ? raw[start..(end + 1)] : raw;
    }

    private sealed class AmbientAdapter(TestHost os) : IntoChat.Access.ICallerAmbient
    {
        public IntoChat.Access.Caller? Current => os.Edge.Current;
    }

    private sealed class LocalBrainObserver(TestHost os, BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => Instances(typeof(T).FullName, cancellationToken);

        public async IAsyncEnumerable<BrainInstance> Instances(string? type, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _ = os;
            await Task.CompletedTask;
            if (string.Equals(type, typeof(IMcpToolConnection).FullName, StringComparison.Ordinal) || string.Equals(type, IMcpToolConnection.TypeName, StringComparison.Ordinal))
            {
                yield return new BrainInstance(IMcpToolConnection.NeuronIdOf(OwnerBrain, IPassengerIde.McpConnectionName).FullKey(), IMcpToolConnection.TypeName, DateTimeOffset.UtcNow, "owner");
            }
        }

        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([OwnerBrain.Value]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }
}
