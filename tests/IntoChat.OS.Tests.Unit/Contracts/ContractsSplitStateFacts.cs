using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization;

namespace IntoChat.OS.Tests.Unit.Contracts;

// Grain state is Orleans binary (OrleansGrainStorageSerializer). PreSplit/pre-split-state.bin holds an object[] of contract
// records written at 98de34fd1, when they all lived in IntoChat.OS.Contracts, before the assembly split into one Contracts
// assembly per context (#642 stage 2). Every [GenerateSerializer] contract carries an [Alias], so the stored type identity is
// the alias, not the assembly: the same bytes read back as the same values, now from the AI and Workspace assemblies.
// Do not regenerate the file; a new capture proves nothing about state written before the split.
public sealed class ContractsSplitStateFacts
{
    [Fact]
    public void StateWrittenBeforeTheSplitReadsBackAsTheSameValues()
    {
        using var provider = new ServiceCollection()
            .AddSerializer(builder => builder
                .AddAssembly(typeof(UiScreenNode).Assembly)
                .AddAssembly(typeof(AppSettingRow).Assembly))
            .BuildServiceProvider();
        var serializer = provider.GetRequiredService<Serializer>();

        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PreSplit", "pre-split-state.bin"));
        var values = serializer.Deserialize<object[]>(bytes)!;

        Assert.Equal(
            [
                new UiScreenNode("settings/general", "screen", "General", "on"),
                new AppSettingRow("probe", "Check the connection", AppSettingRowKind.Action, Value: "ok", Detail: "detail", On: true, Link: "os://x", Enabled: false),
                new EntryId("said-42"),
            ],
            values);
        Assert.Equal(
            ["IntoChat.OS.Modules.AI.Contracts", "IntoChat.OS.Modules.Workspace.Contracts", "IntoChat.OS.Modules.AI.Contracts"],
            values.Select(value => value.GetType().Assembly.GetName().Name));
    }

    // The same values written now are the same bytes: nothing about the split reaches the persisted format.
    [Fact]
    public void StateWrittenAfterTheSplitIsByteForByteTheSame()
    {
        using var provider = new ServiceCollection()
            .AddSerializer(builder => builder
                .AddAssembly(typeof(UiScreenNode).Assembly)
                .AddAssembly(typeof(AppSettingRow).Assembly))
            .BuildServiceProvider();
        var serializer = provider.GetRequiredService<Serializer>();
        object[] values =
        [
            new UiScreenNode("settings/general", "screen", "General", "on"),
            new AppSettingRow("probe", "Check the connection", AppSettingRowKind.Action, Value: "ok", Detail: "detail", On: true, Link: "os://x", Enabled: false),
            new EntryId("said-42"),
        ];

        Assert.Equal(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PreSplit", "pre-split-state.bin")), serializer.SerializeToArray(values));
    }

    // PreSplit/master-state.bin was written on master (fbd5488b3), before the split, with one record of each context that has
    // Orleans-serialized contracts: AI and Workspace (then in IntoChat.OS.Contracts), Plugins and Identity (in their own Contracts
    // assemblies already). The Roslyn contracts have no [GenerateSerializer] type, so no Roslyn value can be in grain state.
    // The bytes name each type by its [Alias]; they read back as the same values from the context assemblies, byte for byte.
    [Fact]
    public void MasterStateReadsBackAsTheSameValuesInEveryContext()
    {
        using var provider = new ServiceCollection()
            .AddSerializer(builder => builder
                .AddAssembly(typeof(UiScreenNode).Assembly)
                .AddAssembly(typeof(AppSettingRow).Assembly)
                .AddAssembly(typeof(IntoChat.OS.Modules.Microsoft.GitHub.PreviewIssueCommentRequest).Assembly)
                .AddAssembly(typeof(IntoChat.OS.Modules.Identity.Contracts.AccountId).Assembly))
            .BuildServiceProvider();
        var serializer = provider.GetRequiredService<Serializer>();
        object[] expected =
        [
            new UiScreenNode("settings/general", "screen", "General", "on"),
            new AppSettingRow("probe", "Check the connection", AppSettingRowKind.Action, Value: "ok", Detail: "detail", On: true, Link: "os://x", Enabled: false),
            new EntryId("said-42"),
            new IntoChat.OS.Modules.Microsoft.GitHub.PreviewIssueCommentRequest(301, "Automated triage"),
            new IntoChat.OS.Modules.Identity.Contracts.AccountId("acc-1"),
        ];

        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PreSplit", "master-state.bin"));
        var values = serializer.Deserialize<object[]>(bytes)!;

        Assert.Equal(expected, values);
        Assert.Equal(
            ["IntoChat.OS.Modules.AI.Contracts", "IntoChat.OS.Modules.Workspace.Contracts", "IntoChat.OS.Modules.AI.Contracts", "IntoChat.OS.Modules.Plugins.Contracts", "IntoChat.OS.Modules.Identity.Contracts"],
            values.Select(value => value.GetType().Assembly.GetName().Name));
        Assert.Equal(bytes, serializer.SerializeToArray(expected));
    }
}
