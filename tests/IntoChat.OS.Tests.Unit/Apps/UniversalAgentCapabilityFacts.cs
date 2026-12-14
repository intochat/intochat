using DigitalBrain.Contracts;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Apps;

// Ino, a custom specialist and a squad member act on one baseline and differ only by persona, memory scope and preferences.
public sealed class UniversalAgentCapabilityFacts
{
    private static readonly IContractAssemblySource ContractAssemblies = new ModuleInventory(OperatingSystemModules.Modules);

    private static AppManifest Specialist(string[]? preferred = null) => new(
        Title: "Analyst",
        Description: "Analyses",
        Operations: [],
        Settings: [],
        Slots: [],
        Agent: new AppAgent("You are the analyst.", AllowedContracts: preferred, MemoryScope: MemoryScope.IsolatedBotScope));

    [Fact]
    public void EveryBaselineContractIsHostedAndHasTools()
        => Assert.All(UniversalAgentCapabilities.Contracts, contract =>
            Assert.NotEmpty(ToolSchemas.Of(LoadedContracts.Find(contract, ContractAssemblies))));

    [Fact]
    public void InoAndASpecialistShareTheBaselineAndDifferOnlyByPersonaScopeAndPreference()
    {
        var ino = ChatAssistantDefinition.For(new UserSettingsState { DisplayName = "Ada" });
        var specialist = AgentAppPolicy.Definition(Specialist([typeof(IData).FullName!]), null, "analyst", "owner");

        Assert.Equal(UniversalAgentCapabilities.Contracts, specialist.Contracts);
        Assert.Subset(ino.Contracts.ToHashSet(StringComparer.Ordinal), specialist.Contracts.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(
            [
                typeof(IUserSettings).FullName!,
                typeof(IntoChat.OS.Modules.Flutter.Screens.IScreenDirectory).FullName!,
                typeof(IInstalledApps).FullName!,
                typeof(IApp).FullName!,
                typeof(IntoChat.OS.Modules.Devices.IRemotePcResource).FullName!,
                typeof(IntoChat.OS.Modules.RelateDb.IRelateGraphRead).FullName!,
                typeof(IntoChat.OS.Modules.Apps.DevBox.IInoWorkbench).FullName!,
                typeof(IntoChat.OS.Modules.Apps.DevBox.IDevBox).FullName!,
                typeof(IntoChat.OS.Modules.Apps.DevBox.IAspireHost).FullName!,
                typeof(IntoChat.OS.Modules.Apps.DevBox.IRoslynSolution).FullName!,
                typeof(IntoChat.OS.Modules.Microsoft.Roslyn.IRoslyn).FullName!,
                typeof(IntoChat.OS.Modules.AI.Resonance.IResonanceField).FullName!,
                typeof(IntoChat.OS.Modules.Microsoft.Playwright.IPlaywright).FullName!,
            ],
            ino.Contracts.Except(specialist.Contracts, StringComparer.Ordinal));
        Assert.True(ino.IncludeComponentOperations);
        Assert.True(specialist.IncludeComponentOperations);

        Assert.StartsWith("You are the analyst.", specialist.Instructions, StringComparison.Ordinal);
        Assert.Equal("memory/bots/analyst", specialist.MemoryScopeKey);
        Assert.Null(ino.MemoryScopeKey);
        Assert.Equal([typeof(IData).FullName!], specialist.PreferredContracts ?? []);
        Assert.DoesNotContain(specialist.Contexts, static key => ino_context(key));

        static bool ino_context(string key) => key is "context/memory.recall" or "context/working.memory" or "context/conversation.summary";
    }

    // The owner's interrupt kill switch is an Interrupt entry on context/security.posture; an agent that does not read that
    // context never sees it. FlowsSecurityFacts proves the interrupt; this pins that every agent still reads the context.
    [Fact]
    public void EveryAgentReadsTheSecurityPostureContextSoTheKillSwitchStaysArmed()
    {
        const string disarmed = "removing security.posture disarms the owner's interrupt kill switch";
        var ino = ChatAssistantDefinition.For(new UserSettingsState { DisplayName = "Ada" });

        Assert.True(UniversalAgentCapabilities.SharedContextNames.Contains("security.posture"), $"{disarmed}: SharedContextNames");
        Assert.True(UniversalAgentCapabilities.InoContexts.Contains("context/security.posture"), $"{disarmed}: InoContexts");
        Assert.True(ino.Contexts.Contains("context/security.posture"), $"{disarmed}: Ino's agent definition");
        Assert.True(UniversalAgentCapabilities.SpecialistContexts("analyst").Contains("context/security.posture"), $"{disarmed}: SpecialistContexts");
    }

    [Theory]
    [InlineData("IntoChat.OS.Modules.Apps.IUserSettings")]
    [InlineData("IntoChat.OS.Modules.Devices.IRemotePcResource")]
    [InlineData("DigitalBrain.Capabilities.Secrets.ISecretVault")]
    [InlineData("IntoChat.OS.Modules.Identity.Contracts.IBrainOwners")]
    public void APreferenceOutsideTheBaselineIsRefusedNotWidened(string contract)
        => Assert.Throws<UnauthorizedAccessException>(() => AgentAppPolicy.Definition(Specialist([contract]), null, "analyst", "owner"));

    [Fact]
    public void ToolNamesTheGuideTeachesExist()
    {
        var names = UniversalAgentCapabilities.Contracts
            .Select(static name => LoadedContracts.Find(name, ContractAssemblies))
            .SelectMany(ToolSchemas.Of)
            .Select(static t => t.Name)
            .Concat(["neurons_search"])
            .ToHashSet(StringComparer.Ordinal);
        var named = System.Text.RegularExpressions.Regex.Matches(UniversalAgentCapabilities.ToolGuide, @"`([a-z][a-z0-9]*(?:_[a-z0-9]+)+)`")
            .Select(static m => m.Groups[1].Value)
            .ToArray();
        Assert.NotEmpty(named);
        Assert.All(named, n => Assert.Contains(n, names));
    }

    [Fact]
    public void PreferencesAndASystemOneHintRaiseToolsWithoutRemovingAny()
    {
        static AIFunction Tool(string name) => AIFunctionFactory.Create(() => name, name);
        var routed = new[] { Tool("a"), Tool("b") };
        var pool = routed.Concat([Tool("hinted")]).ToArray();

        Assert.Same(routed, AgentTurnLoop.Boosted(routed, pool, null, null));

        var boosted = AgentTurnLoop.Boosted(routed, pool, null, new SystemOneHint("hinted", 0.97));
        Assert.Equal(["hinted", "a", "b"], boosted.Select(static t => t.Name));

        var unknown = AgentTurnLoop.Boosted(routed, pool, null, new SystemOneHint("not-offered", 0.99));
        Assert.Equal(["a", "b"], unknown.Select(static t => t.Name));
        Assert.Contains("hinted", new SystemOneHint("hinted", 0.97).Instruction, StringComparison.Ordinal);
    }
}
