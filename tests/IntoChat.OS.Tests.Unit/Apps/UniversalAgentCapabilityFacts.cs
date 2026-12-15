using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Kernel;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Agents;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Tests.Unit.Apps;

// Ino, a custom specialist and a squad member differ only by persona, memory scope and handle; the callable contract surface
// is derived per turn from the live brain catalog through the kernel access oracle for the stamped caller.
public sealed class UniversalAgentCapabilityFacts
{
    private static readonly IContractAssemblySource ContractAssemblies = new ModuleInventory(OperatingSystemModules.Modules);

    private static AppManifest Specialist() => new(
        Title: "Analyst",
        Description: "Analyses",
        Operations: [],
        Settings: [],
        Slots: [],
        Agent: new AppAgent("You are the analyst.", MemoryScope: MemoryScope.IsolatedBotScope));

    [Fact]
    public void AgentDefinitionsCarryNoStoredContractOrCapabilitySurface()
    {
        foreach (var name in new[] { "Contracts", "PreferredContracts", "Capabilities", "RoutingExamples", "OperationApps" })
        {
            Assert.Null(typeof(AgentDefinition).GetProperty(name, BindingFlags.Public | BindingFlags.Instance));
        }
    }

    [Fact]
    public void InoAndASpecialistShareTheContextBaselineAndDifferOnlyByPersonaScopeAndPreference()
    {
        var ino = ChatAssistantDefinition.For(new UserSettingsState { DisplayName = "Ada" });
        var specialist = AgentAppPolicy.Definition(Specialist(), null, "analyst", "owner");

        Assert.True(ino.IncludeComponentOperations);
        Assert.True(specialist.IncludeComponentOperations);

        Assert.StartsWith("You are the analyst.", specialist.Instructions, StringComparison.Ordinal);
        Assert.Contains(UniversalAgentCapabilities.ToolGuide.Trim(), specialist.Instructions, StringComparison.Ordinal);
        Assert.Equal("memory/bots/analyst", specialist.MemoryScopeKey);
        Assert.Null(ino.MemoryScopeKey);
        Assert.DoesNotContain(specialist.Contexts, static key => ino_context(key));
        Assert.Contains("context/security.posture", specialist.Contexts);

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

    [Fact]
    public async Task AnOwnerTrustedAgentCallerDerivesItsCallableSurfaceFromTheLiveCatalogThroughTheAccessOracle()
    {
        var ct = TestContext.Current.CancellationToken;
        var contracts = (await AgentSurfaceProbe.OwnerAgentContractsAsync(ct: ct)).Select(static type => type.FullName!).ToHashSet(StringComparer.Ordinal);

        // Owner-trusted agent: hosted non-authority contracts are offered...
        Assert.Contains(typeof(IFiles).FullName!, contracts);
        Assert.Contains(typeof(IFocus).FullName!, contracts);
        Assert.Contains(typeof(IData).FullName!, contracts);

        // ...while [PersonOnly] and [Internal] authority contracts stay off the agent surface.
        Assert.DoesNotContain(typeof(DigitalBrain.Confirmation.IConfirmationInbox).FullName!, contracts);
        Assert.DoesNotContain(typeof(DigitalBrain.Capabilities.Secrets.ISecrets).FullName!, contracts);
    }

    [Fact]
    public void ToolNamesTheGuideTeachesExist()
    {
        var names = ContractAssemblies.ContractAssemblies()
            .SelectMany(static assembly => assembly.GetExportedTypes())
            .Where(static type => PlainNeuronContracts.Is(type))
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
    public void ASystemOneHintRaisesToolsWithoutRemovingAny()
    {
        static AIFunction Tool(string name) => AIFunctionFactory.Create(() => name, name);
        var routed = new[] { Tool("a"), Tool("b") };
        var pool = routed.Concat([Tool("hinted")]).ToArray();

        Assert.Same(routed, AgentTurnLoop.Boosted(routed, pool, null));

        var boosted = AgentTurnLoop.Boosted(routed, pool, new SystemOneHint("hinted", 0.97));
        Assert.Equal(["hinted", "a", "b"], boosted.Select(static t => t.Name));

        var unknown = AgentTurnLoop.Boosted(routed, pool, new SystemOneHint("not-offered", 0.99));
        Assert.Equal(["a", "b"], unknown.Select(static t => t.Name));
        Assert.Contains("hinted", new SystemOneHint("hinted", 0.97).Instruction, StringComparison.Ordinal);
    }
}
