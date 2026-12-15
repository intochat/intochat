using System.Reflection;
using System.Text;

namespace IntoChat.OS.Architecture.Tests.Unit;

// D-014/A7A: the script-facing contract ABI is frozen. Every contract project a script can `#:project`, the
// exported types it may bind through brain.Get<T>/brain.On<TSignal>, their signatures, attributes, aliases and
// signal names are snapshotted in ContractSurface.json. Additions pass and are pinned when the snapshot is
// recaptured (UPDATE_CONTRACT_SURFACE=1); a removal, rename, signature or alias change fails until the owner
// approves an ABI exception.
public sealed class ContractSurfaceFacts
{
    internal const string FileName = "ContractSurface.json";

    internal static string BaselinePath => Path.Combine(Repository.ProjectNamed("IntoChat.OS.Architecture.Tests.Unit").Directory, FileName);

    private static string Current => ContractSurface.Normalize(ContractSurface.Capture());

    private static string Loaded => ContractSurface.Normalize(File.ReadAllText(BaselinePath));

    [Fact]
    public void EveryContractProjectPathAndAssemblyStaysStable()
    {
        foreach (var (projectPath, assemblyName) in ContractSurface.Projects)
        {
            Assert.True(File.Exists(Path.Combine(Repository.Root, projectPath.Replace('/', Path.DirectorySeparatorChar))),
                $"A script `#:project` path is part of the frozen ABI (D-014): {projectPath} must stay at this path.");
            var assembly = Assembly.Load(assemblyName);
            Assert.Equal(assemblyName, assembly.GetName().Name);
        }
    }

    [Fact]
    public void TheScriptFacingContractProjectsDeclareTheNamedContracts()
    {
        var exported = ContractSurface.Assemblies.SelectMany(static assembly => assembly.GetExportedTypes()).ToHashSet();
        foreach (var type in ContractSurface.Named)
        {
            Assert.True(exported.Contains(type), $"{type.FullName} is script-facing and must stay exported in its contract assembly.");
        }

        // The sample scripts bind these shapes directly; a rename here breaks them without changing a contract path.
        Assert.NotNull(typeof(IntoChat.OS.Modules.Microsoft.GitHub.GitHubPullRequestKey).GetMethod(nameof(IntoChat.OS.Modules.Microsoft.GitHub.GitHubPullRequestKey.Of), [typeof(string), typeof(int)]));
        Assert.Contains(typeof(IntoChat.OS.Modules.Microsoft.GitHub.Signals.GitHubPrOpened).GetCustomAttributes(),
            attribute => attribute.GetType().Name == "SignalAttribute");
        Assert.NotNull(typeof(IntoChat.OS.Modules.Apps.Tasks.ITasks).GetMethod("Read", [typeof(string)]));
        Assert.NotNull(typeof(IntoChat.OS.Modules.Apps.Tasks.TasksChanged).GetProperty("Status"));
        Assert.NotNull(typeof(IntoChat.OS.Modules.RelateDb.IRelateGraph).GetMethod("QueryRead"));
        Assert.NotNull(typeof(IntoChat.OS.Modules.RelateDb.IRelateGraph).GetMethod("Mutate"));
        Assert.NotNull(typeof(IntoChat.OS.Modules.Flutter.Conversations.IConversation).GetMethod("KeyOf", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(IntoChat.OS.Modules.AI.Agents.IAgentAsk).GetMethod("Ask"));
    }

    [Fact]
    public void TheContractSurfaceSnapshotRecordsEveryAliasAndSignalName()
    {
        var snapshot = Loaded;

        // The specific markers the plan names are present in the snapshot, so it cannot pass vacuously.
        Assert.Contains("type IntoChat.OS.Modules.Microsoft.GitHub.IGitHubRepo", snapshot);
        Assert.Contains("neuron-alias github.repo", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.Microsoft.GitHub.IGitHubPullRequest", snapshot);
        Assert.Contains("neuron-alias github.pr", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.Microsoft.GitHub.IGitHubIssue", snapshot);
        Assert.Contains("neuron-alias github.issue", snapshot);
        Assert.Contains("signal-alias github.pr.opened", snapshot);
        Assert.Contains("signal-alias github.pr.synchronized", snapshot);
        Assert.Contains("signal-alias github.pr.ready-for-review", snapshot);
        Assert.Contains("signal-alias tasks.changed", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.Apps.Tasks.ITasks", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.RelateDb.IRelateGraph", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.Flutter.Conversations.IConversation", snapshot);
        Assert.Contains("type IntoChat.OS.Modules.AI.Agents.IAgentAsk", snapshot);
        Assert.Contains("method System.Threading.Tasks.Task`1[System.String] Ask(System.String instructions, System.String question, System.String model = null", snapshot);
    }

    [Fact]
    public void TheContractSurfaceOnlyShrinksOrChangesWithAnExplicitUpdate()
    {
        var current = Current;
        if (Environment.GetEnvironmentVariable("UPDATE_CONTRACT_SURFACE") == "1")
        {
            File.WriteAllText(BaselinePath, current);
            return;
        }

        var baseline = Loaded;
        if (baseline == current)
        {
            return;
        }

        var baselineLines = baseline.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var currentLines = current.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var removed = baselineLines.Except(currentLines).Order(StringComparer.Ordinal).ToArray();
        var added = currentLines.Except(baselineLines).Order(StringComparer.Ordinal).ToArray();

        Assert.True(removed.Length == 0,
            "Script-facing contract ABI changed (D-014); restore the removed/renamed lines or get an owner-approved ABI exception "
            + "and recapture ContractSurface.json with UPDATE_CONTRACT_SURFACE=1:\n" + string.Join('\n', removed));
        Assert.True(added.Length == 0,
            "Contract surface has new entries; recapture ContractSurface.json with UPDATE_CONTRACT_SURFACE=1 in the same change:\n"
            + string.Join('\n', added));
    }
}
