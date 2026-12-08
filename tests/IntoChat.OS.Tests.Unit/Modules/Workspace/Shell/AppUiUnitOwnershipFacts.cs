using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using Microsoft.AspNetCore.Http;
using Xunit;
using IntoChat.OS.Host.Kernel;

namespace IntoChat.OS.Modules.Flutter;

public sealed class AppUiUnitOwnershipFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void OwnsUiAndUnitAliasValidateBrainScopeAndExtractAliases()
    {
        (string Path, bool Expected)[] owns =
        [
            ("owner/units/counter", true), ("owner/units/counter/view", true),
            ("owner/counter", true), ("owner/counter/view", true),
            ("owner/apps/calculator", true), ("owner/applications/app1", true), ("owner/images/img1", true),
            ("foreign/units/counter", false), ("foreign/counter", false), ("foreign/apps/calculator", false),
        ];
        foreach (var (path, expected) in owns)
        {
            Assert.Equal(expected, AppUiEndpoints.OwnsUi(Scope, path));
        }

        (string Name, string? Expected)[] aliases =
        [
            ("owner/counter", "counter"), ("owner/units/counter", "counter"),
            ("owner/units/counter/view", "counter"), ("owner/my-unit.v1", "my-unit.v1"),
            ("owner/apps", null), ("owner/units", null), ("owner/images", null), ("other/counter", null),
        ];
        foreach (var (name, expected) in aliases)
        {
            Assert.Equal(expected, AppUiEndpoints.UnitAlias(Scope, name));
        }
    }

    private sealed class MockBrain : INeuronProxies
    {
        private readonly Dictionary<(string Type, string Key), object> _neurons = new();

        public void Register<T>(NeuronId id, T instance) where T : class
        {
            _neurons[(id.Type, id.Key)] = instance;
        }

        public T Get<T>(NeuronId id) where T : class
        {
            if (_neurons.TryGetValue((id.Type, id.Key), out var instance))
            {
                return (T)instance;
            }
            throw new InvalidOperationException($"No neuron registered for {id.Type}:{id.Key}");
        }
    }

    private sealed class FakeUnitScreen : IScreen, IViewReader
    {
        private readonly PublishedView _published;

        public FakeUnitScreen(PublishedView published) => _published = published;

        public Task<PublishedView?> Open() => Read();

        public Task<PublishedView?> Read(string? alias = null) => Task.FromResult<PublishedView?>(_published);

        public Task Request(string signal, JsonElement? args = null) => Task.CompletedTask;
        public Task<PublishedView?> ReadChild(string path) => Task.FromException<PublishedView?>(new ActivationRefusedException(ActivationRefusedException.UnknownChild));
        public Task Dispatch(DigitalBrain.UI.Command command) => Task.CompletedTask;
    }

    [Fact]
    public async Task ReadNode_RuntimeUnit_ViaScreen_ReturnsPublishedView()
    {
        var brain = new MockBrain();
        var view = new View("Counter", new Column([new Button("btn-bump", "Bump", new Command(".", "bump", null))]));
        var json = JsonSerializer.SerializeToElement(view, DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(View)));
        var published = new PublishedView("counter", 1L, json);

        var screen = new FakeUnitScreen(published);
        brain.Register<IScreen>(new NeuronId(new BrainId(Scope), "counter", "default"), screen);

        // Read node by unit path "owner/units/counter"
        var result = await AppUiEndpoints.ReadNode("view", "owner/units/counter", brain, Scope, Ct);
        Assert.NotNull(result);

        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var resJson = JsonSerializer.Serialize(valueResult.Value, JsonSerializerOptions.Web);
        Assert.Contains("\"alias\":\"counter\"", resJson);
        Assert.Contains("\"generation\":1", resJson);
    }

}
