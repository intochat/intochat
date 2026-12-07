using System.Reflection;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.GitHub;

namespace IntoChat.OS.Architecture.Tests.Unit;

// Wave 7 — Permanent Architectural Guardrails locking in Phases 1–6 DDD consolidations:
// 1. Zero-token 1:1 plugin aggregate twins (zero credentials, secrets, Octokit, or HttpClient custody).
// 2. Bounded IGitHubInbound & ILinearInbound RPC surfaces and zero duplicate issue-summary arrays on connection state.
// 3. Single cohesive SettingsApp screen neuron (preventing child forwarder grain re-fragmentation).
// 4. Permanent retirement of deleted dead abstractions across ProductionArchitecture.
// 5. Shared JsonMapReader usage across Flutter workspace clients (zero ad-hoc _str/_int/_bool duplicates).
public sealed partial class Wave7RefactoringGuardrailsFacts
{
    private static readonly Assembly PluginsAssembly = typeof(GitHubModule).Assembly;

    private static readonly string[] ZeroTokenTwinNames =
    [
        "GitHubRepoNeuron",
        "GitHubIssueNeuron",
        "GitHubPullRequestNeuron",
        "LinearTeamNeuron",
        "LinearProjectNeuron",
        "LinearIssueNeuron",
    ];

    private static readonly string[] RetiredDeadTypeNames =
    [
        "ConversationThreadProjection",
        "AgentHistoryCompactor",
        "BoundedToolLoop",
        "LlmExtensions",
        "ScopedLlm",
        "ModelNeurons",
        "ExternalSyncRunner",
        "BrainToolsConnection",
        "MunclyCredentialResolver",
        "IAppModule",
        "AppRegistryValidator",
        "TasksAppJsonContext",
    ];

    [GeneratedRegex(@"\b(?:String|int|bool)\s+_(?:str|int|bool)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex AdHocDartJsonReader();

    [Fact]
    public void OneToOnePluginTwinsAreZeroTokenAndNeverHoldCredentialsOrHttpClients()
    {
        var pluginTypes = PluginsAssembly.GetTypes();
        foreach (var twinName in ZeroTokenTwinNames)
        {
            var twin = Assert.Single(pluginTypes, t => !t.IsNested && t.Name == twinName);
            Assert.False(typeof(IConnection).IsAssignableFrom(twin), $"{twin.FullName} must not be a ConnectionNeuron.");

            var cursor = twin.BaseType;
            while (cursor is not null)
            {
                if (cursor.IsGenericType)
                {
                    var def = cursor.GetGenericTypeDefinition();
                    Assert.NotEqual(typeof(ConnectionNeuron<>), def);
                    Assert.DoesNotContain("HookedConnectionNeuron", def.Name, StringComparison.Ordinal);
                }

                cursor = cursor.BaseType;
            }

            var fields = twin.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var field in fields)
            {
                var ft = field.FieldType;
                Assert.False(
                    ft == typeof(HttpClient)
                    || typeof(IEgress).IsAssignableFrom(ft)
                    || ft == typeof(SealedSecret)
                    || ft == typeof(Credential)
                    || ft.Namespace?.StartsWith("DigitalBrain.Capabilities.Secrets", StringComparison.Ordinal) == true
                    || ft.Namespace?.StartsWith("Octokit", StringComparison.Ordinal) == true,
                    $"1:1 aggregate twin '{twin.FullName}' must remain zero-token and never hold field '{field.Name}' of type '{ft.FullName}'.");
            }
        }
    }

    [Fact]
    public void PluginInboundConnectionContractsRemainCompactAndFreeOfSummaryArrayDuplication()
    {
        var pluginTypes = PluginsAssembly.GetTypes();
        var githubInbound = Assert.Single(pluginTypes, static t => t.IsInterface && t.Name == "IGitHubInbound");
        var linearInbound = Assert.Single(pluginTypes, static t => t.IsInterface && t.Name == "ILinearInbound");

        var githubMethods = githubInbound.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var linearMethods = linearInbound.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.True(githubMethods.Length <= 9, $"IGitHubInbound regressed to {githubMethods.Length} methods (cap 9); route twin calls through Query/Mutate.");
        Assert.True(linearMethods.Length <= 9, $"ILinearInbound regressed to {linearMethods.Length} methods (cap 9); route twin calls through Query/Mutate.");

        var githubState = Assert.Single(pluginTypes, static t => !t.IsNested && t.Name == "GitHubRepositoryState");
        var linearState = Assert.Single(pluginTypes, static t => !t.IsNested && t.Name == "LinearWorkspaceState");

        Assert.NotNull(githubState.GetProperty("PullRequests", BindingFlags.Public | BindingFlags.Instance));
        Assert.DoesNotContain(
            githubState.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
            static p => p.PropertyType == typeof(GitHubIssueSummary[]));
        Assert.DoesNotContain(
            linearState.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
            static p => p.PropertyType == typeof(LinearIssueSummary[]));
    }

    [Fact]
    public void SettingsAppRemainsSingleCohesiveScreenNeuron()
    {
        var settingsNeurons = typeof(SettingsApp).Assembly.GetTypes()
            .Where(static t => t is { IsClass: true, IsAbstract: false }
                && (t.Namespace == "IntoChat.OS.Apps.Settings" || t.Namespace?.StartsWith("IntoChat.OS.Apps.Settings.", StringComparison.Ordinal) == true)
                && t.GetCustomAttribute<NeuronAttribute>(inherit: false) is not null)
            .ToArray();

        var single = Assert.Single(settingsNeurons);
        Assert.Equal(typeof(SettingsApp), single);
        Assert.Equal("app.settings", single.GetCustomAttribute<NeuronAttribute>(inherit: false)!.Type);
    }

    [Fact]
    public void RetiredDeadAbstractionsNeverReappear()
    {
        var existingNames = ProductionArchitecture.Types
            .Where(static t => !t.IsNested)
            .Select(static t => t.Name.IndexOf('`', StringComparison.Ordinal) is var tick and >= 0 ? t.Name[..tick] : t.Name)
            .ToHashSet(StringComparer.Ordinal);

        var reappeared = RetiredDeadTypeNames.Where(existingNames.Contains).ToArray();
        Assert.True(reappeared.Length == 0, "Retired dead abstractions reappeared in production assemblies:\n" + string.Join('\n', reappeared));
    }

    [Fact]
    public void FlutterWorkspaceClientsUseSharedJsonMapReader()
    {
        var workspaceDir = Path.Combine(Repository.Root, "ui", "lib", "workspace");
        Assert.True(Directory.Exists(workspaceDir), $"Expected Flutter workspace directory at '{workspaceDir}'.");

        var dartFiles = Directory.GetFiles(workspaceDir, "*.dart", SearchOption.AllDirectories);
        Assert.NotEmpty(dartFiles);

        var offenders = new List<string>();
        foreach (var file in dartFiles)
        {
            if (string.Equals(Path.GetFileName(file), "json_map_reader.dart", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (AdHocDartJsonReader().IsMatch(text))
            {
                offenders.Add(Repository.Relative(file).Replace('\\', '/'));
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Flutter workspace files must use shared JsonMapReader instead of local _str/_int/_bool helpers:\n" + string.Join('\n', offenders));
    }
}
