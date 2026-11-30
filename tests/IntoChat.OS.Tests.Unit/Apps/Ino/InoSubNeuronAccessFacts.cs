using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

// Ino's sub-neurons are app.ino's plumbing: no script compiles against them, no edge caller reaches them, and the calls that act
// for the owner refuse every sender but this brain's Ino screen.
public sealed class InoSubNeuronAccessFacts
{
    private static readonly BrainId Owner = new("owner");
    private static readonly NeuronId DrawerId = new(Owner, "ino.pr-preview-drawer", InoPrPreviewDrawer.DefaultKey);

    private static readonly Type[] SubNeuronContracts =
    [
        typeof(IInoMessengerStore),
        typeof(IInoModelRuntime),
        typeof(IInoSpecialistsSquads),
        typeof(IInoPrPreviewDrawer),
        typeof(IInoWorkspaceTools),
    ];

    public static TheoryData<Type> Contracts() => [.. SubNeuronContracts];

    [Theory]
    [MemberData(nameof(Contracts))]
    public void A_sub_neuron_contract_is_internal_and_never_offered_to_scripts(Type contract)
    {
        Assert.True(contract.IsDefined(typeof(InternalAttribute), inherit: false), $"{contract.Name} must be [Internal].");
        Assert.False(NeuronContractDiscovery.IsDiscoverableContract(contract));
    }

    [Fact]
    public void No_sub_neuron_call_takes_a_brain_as_an_argument()
    {
        var offenders = SubNeuronContracts
            .SelectMany(static c => c.GetMethods())
            .Where(static m => m.GetParameters().Any(static p => p.ParameterType == typeof(BrainId) || p.ParameterType == typeof(BrainId?)))
            .Select(static m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public async Task An_agent_caller_cannot_approve_an_engineer_pr_through_the_drawer()
    {
        await using var os = TestOS.Local();
        os.Register<InoPrPreviewDrawer>();
        using var agent = os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), Owner, conversation: "main"));
        var drawer = os.Get<IInoPrPreviewDrawer>(DrawerId);

        await Assert.ThrowsAnyAsync<Exception>(() => drawer.ApproveEngineerPrAsync("flow-1", "abc123", "main"));
    }

    [Fact]
    public async Task An_in_cluster_caller_other_than_the_ino_screen_is_refused_on_the_drawer_approve_path()
    {
        await using var os = TestOS.Local();
        os.Register<InoPrPreviewDrawer>();
        using var module = os.Edge.Enter(os.Edge.Module("orchestration-script", Owner));
        var drawer = os.Get<IInoPrPreviewDrawer>(DrawerId);

        var approve = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => drawer.ApproveEngineerPrAsync("flow-1", "abc123", "main"));
        Assert.Contains("Chat screen", approve.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_query_runs_through_the_data_door_of_the_brain_it_belongs_to()
    {
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register<InoWorkspaceTools>();
        using var module = os.Edge.Enter(os.Edge.Module("ino-test", Owner));
        var tools = os.Get<IInoWorkspaceTools>(new NeuronId(Owner, "ino.workspace-tools", InoWorkspaceTools.DefaultKey));

        var outcome = await tools.QueryDbAsync("Pipeline: North: 100, South: 250");
        var missing = await tools.QueryDbAsync("SELECT * FROM nothing");

        Assert.True(outcome.Succeeded, outcome.ErrorMessage);
        Assert.StartsWith("neuron://owner/", outcome.Table!.SourceNeuronUri, StringComparison.Ordinal);
        Assert.Equal(2, outcome.Table.ChartPoints!.Length);
        Assert.False(missing.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(missing.ErrorMessage));
    }
}
