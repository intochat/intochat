using IntoChat.Invocation;
using IntoChat.Modules.Apps;

namespace IntoChat.Tests.Unit.Modules.Catalog;

public sealed class AgentAppManifestFacts
{
    private static SoftwareScreenSpec ValidAgentManifest(
        AppAgent? agent = null,
        AppOperation[]? operations = null,
        AppSlot[]? slots = null,
        AppRequirements? requires = null)
        => new(
            Title: "Treg Assistant",
            Description: "Monitors treg workspace.",
            Operations: operations ?? [],
            Settings: [],
            Slots: slots ?? [new AppSlot("treg", Connector: "mcp", Required: true)],
            Requires: requires,
            Agent: agent ?? new AppAgent(
                Instructions: "You help manage treg issues."));

    [Fact]
    public void ValidAgentManifestPassesValidationAndAutoMergesRequiredSlotRequirements()
    {
        var validated = ValidAgentManifest(
            slots:
            [
                new AppSlot("treg", Connector: "mcp", Required: true),
                new AppSlot("files", Capability: "storage@1", Required: true),
            ],
            agent: new AppAgent(
                Instructions: "You help manage treg issues.")).Validated();

        Assert.NotNull(validated.Agent);
        Assert.Equal("You help manage treg issues.", validated.Agent.Instructions);
        Assert.NotNull(validated.Requires);
        Assert.Contains("mcp", validated.Requires.Connectors ?? []);
        Assert.Contains("storage@1", validated.Requires.Capabilities ?? []);
    }

    [Fact]
    public void RequiredConnectorSlotAutoMergesIntoRequiresConnectorsWithoutDuplicates()
    {
        var manifest = ValidAgentManifest(
            slots:
            [
                new AppSlot("gh", Connector: "github", Required: true),
                new AppSlot("optional_storage", Capability: "storage@1", Required: false),
            ],
            agent: new AppAgent("Help with GitHub."),
            requires: new AppRequirements(Connectors: ["github"]));

        var validated = manifest.Validated();

        Assert.NotNull(validated.Requires);
        Assert.Equal(["github"], validated.Requires.Connectors ?? []);
        Assert.Null(validated.Requires.Capabilities);
    }

    [Fact]
    public void BlankInstructionsAreRejected()
    {
        var manifest = ValidAgentManifest(agent: new AppAgent("   "));
        Assert.Throws<InvalidDataException>(manifest.Validated);
    }

    [Fact]
    public void AgentAppWithDeclaredOperationsIsRejected()
    {
        var manifest = ValidAgentManifest(operations: [new AppOperation("ping", "Ping")]);
        Assert.Throws<InvalidDataException>(manifest.Validated);
    }

    [Fact]
    public void UndefinedMemoryScopeIsRejected()
    {
        var manifest = ValidAgentManifest(agent: new AppAgent("Help", MemoryScope: (MemoryScope)99));
        Assert.Throws<InvalidDataException>(manifest.Validated);
    }

    [Fact]
    public void NonAgentManifestOmitsAgentInJsonAndAgentManifestChangesDigest()
    {
        var plain = new SoftwareScreenSpec(
            Title: "Notes",
            Description: "Plain app",
            Operations: [],
            Settings: [],
            Slots: []);

        var json = RuntimeProtocol.SerializeToElement(plain, typeof(SoftwareScreenSpec)).GetRawText();
        Assert.DoesNotContain("\"agent\"", json, StringComparison.OrdinalIgnoreCase);

        var withAgent = plain with { Agent = new AppAgent("Be helpful.") };
        var roundTripped = RuntimeProtocol.Deserialize(
            RuntimeProtocol.SerializeToElement(withAgent, typeof(SoftwareScreenSpec)),
            typeof(SoftwareScreenSpec)) as SoftwareScreenSpec;

        Assert.NotNull(roundTripped?.Agent);
        Assert.Equal("Be helpful.", roundTripped.Agent.Instructions);

        var plainBundle = new SoftwareAppPackage("notes", "1.0.0", plain, "spec", new());
        var agentBundle = new SoftwareAppPackage("notes", "1.0.0", withAgent, "spec", new());
        Assert.NotEqual(AppPublicationDigest.Of(plainBundle), AppPublicationDigest.Of(agentBundle));
    }

    [Fact]
    public void AgentJsonOmitsRemovedFieldsAndToleratesLegacyPayloads()
    {
        var agent = new AppAgent(
            Instructions: "Help.",
            Handle: "@helper",
            ToolSources: ["b1/connection/mcp/github"],
            MemoryScope: MemoryScope.IsolatedBotScope);
        var json = RuntimeProtocol.SerializeToElement(agent, typeof(AppAgent)).GetRawText();

        Assert.DoesNotContain("\"starters\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"tools\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"allowedContracts\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"handle\"", json, StringComparison.Ordinal);
        Assert.Contains("\"toolSources\"", json, StringComparison.Ordinal);
        Assert.Contains("\"memoryScope\"", json, StringComparison.Ordinal);

        // Persisted manifests from before the shrink carry the removed properties; they must deserialize without failing.
        var legacy = """{"instructions":"Legacy.","starters":["Hi"],"tools":["treg"],"allowedContracts":["IntoChat.Modules.Apps.IData"],"handle":"@legacy","toolSources":["b1/connection/mcp/github"],"memoryScope":1}""";
        var parsed = RuntimeProtocol.Deserialize(
            System.Text.Json.JsonDocument.Parse(legacy).RootElement,
            typeof(AppAgent)) as AppAgent;

        Assert.NotNull(parsed);
        Assert.Equal("Legacy.", parsed.Instructions);
        Assert.Equal("@legacy", parsed.Handle);
        Assert.Equal(["b1/connection/mcp/github"], parsed.ToolSources ?? []);
        Assert.Equal(MemoryScope.IsolatedBotScope, parsed.MemoryScope);
    }

    [Fact]
    public void SpecialistAgentFieldsNormalizeValidateAndRoundTripAsConcreteArrays()
    {
        var manifest = new SoftwareScreenSpec(
            Title: "Code Reviewer",
            Description: "Reviews PRs",
            Operations: [],
            Settings: [],
            Slots: [],
            Agent: new AppAgent(
                Instructions: "Review diffs carefully.",
                Handle: " Reviewer ",
                ToolSources: ["b1/connection/mcp/github"],
                MemoryScope: MemoryScope.IsolatedBotScope)).Validated();

        Assert.Equal("@reviewer", manifest.Agent!.Handle);
        Assert.Equal(["b1/connection/mcp/github"], manifest.Agent.ToolSources ?? []);
        Assert.Equal(MemoryScope.IsolatedBotScope, manifest.Agent.MemoryScope);

        var roundTripped = RuntimeProtocol.Deserialize(
            RuntimeProtocol.SerializeToElement(manifest, typeof(SoftwareScreenSpec)),
            typeof(SoftwareScreenSpec)) as SoftwareScreenSpec;

        Assert.NotNull(roundTripped);
        Assert.Equal(manifest.Title, roundTripped.Title);
        Assert.Equal(manifest.Description, roundTripped.Description);
        Assert.Equal(manifest.Agent, roundTripped.Agent);
    }

    [Fact]
    public void ManifestValidationRejectsReservedHandleAndMalformedToolSources()
    {
        var reserved = ValidAgentManifest(agent: new AppAgent("Help", Handle: "@ino"));
        Assert.Throws<InvalidDataException>(reserved.Validated);

        var malformedToolSource = ValidAgentManifest(agent: new AppAgent(
            "Help",
            Handle: "@helper",
            ToolSources: ["not-a-canonical-connection-key"]));
        Assert.Throws<InvalidDataException>(malformedToolSource.Validated);

        var traversalToolSource = ValidAgentManifest(agent: new AppAgent(
            "Help",
            Handle: "@helper",
            ToolSources: ["b1/connection/mcp/../secret"]));
        Assert.Throws<InvalidDataException>(traversalToolSource.Validated);

        var duplicateToolSource = ValidAgentManifest(agent: new AppAgent(
            "Help",
            Handle: "@helper",
            ToolSources: ["b1/connection/mcp/a", " b1/connection/mcp/a "]));
        Assert.Throws<InvalidDataException>(duplicateToolSource.Validated);

        var tooManyToolSources = ValidAgentManifest(agent: new AppAgent(
            "Help",
            Handle: "@helper",
            ToolSources: [.. Enumerable.Range(0, 65).Select(static i => $"b1/connection/mcp/t{i}")]));
        Assert.Throws<InvalidDataException>(tooManyToolSources.Validated);
    }
}
