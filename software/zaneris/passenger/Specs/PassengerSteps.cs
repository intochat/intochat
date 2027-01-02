using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using IntoChat.Sdk.Tools;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;
using Xunit;
using Zaneris.Software.Passenger.Contracts;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger.Specs;

/// <summary>Runs the real Passenger neuron and installer in a test cluster, asked the way /mcp/passenger asks.</summary>
[Binding]
public sealed class PassengerSteps : IAsyncDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"passenger-{Guid.NewGuid():N}");
    private readonly PassengerDownloads _downloads = new();
    private readonly ConcurrentDictionary<BrainId, FakePassengerConnection> _running = new();
    private SoftwareTestHarness<PassengerSoftware>? _harness;
    private string _configuredFolder = string.Empty;
    private ToolResult[] _answers = [];
    private IReadOnlyList<ToolDescriptor> _tools = [];
    private Exception? _refusal;

    [Given(@"""(.*)"" has a solution ""(.*)"" with class ""(.*)"" in ""(.*)""")]
    public async Task GivenSolution(string _, string solution, string className, string file)
    {
        var path = Path.Combine(Solution(solution), file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, $"public class {className};");
    }

    [Given(@"IntoChat is set to work in ""(.*)""")]
    public void GivenConfiguredFolder(string solution) => _configuredFolder = Solution(solution);

    [Given(@"IntoChat has no folder to work in")]
    public void GivenNoConfiguredFolder() => _configuredFolder = string.Empty;

    [Given(@"the next download was tampered with")]
    public void GivenTamperedDownload()
        => _downloads.FirstReply = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not Passenger") };

    [Given(@"""(.*)"" opened ""(.*)""")]
    public async Task GivenOpened(string person, string solution)
    {
        await WhenOpens(person, solution);
        Assert.Null(_refusal);
    }

    [Given(@"the agent of ""(.*)"" looked for class ""(.*)""")]
    public async Task GivenLooked(string person, string className)
    {
        await WhenAgentLooks(person, className);
        Assert.Null(_refusal);
    }

    [Given(@"Passenger of ""(.*)"" stopped")]
    public void GivenStopped(string person) => _running[new BrainId(person)].Stop();

    [When(@"""(.*)"" opens ""(.*)""")]
    public Task WhenOpens(string person, string solution)
        => Attempt(async harness => await harness.Get<IPassengerIde>(IPassengerIde.DefaultKey, person).OpenAsync(Solution(solution)));

    [When(@"the agent of ""(.*)"" looks for class ""(.*)""")]
    public Task WhenAgentLooks(string person, string className) => WhenAgentsLook(1, person, className);

    [When(@"(\d+) agents of ""(.*)"" look for class ""(.*)"" at the same time")]
    public Task WhenAgentsLook(int agents, string person, string className)
        => Attempt(async harness =>
        {
            var arguments = $$"""{"query":"{{className}}"}""";
            _answers = await Task.WhenAll(Enumerable.Range(0, agents)
                .Select(_ => McpServer(harness).CallToolAsync(new BrainId(person), "find_symbol", arguments)));
        });

    [When(@"the agent of ""(.*)"" asks which tools there are")]
    public Task WhenAgentAsksForTools(string person)
        => Attempt(async harness => _tools = await McpServer(harness).ListToolsAsync(new BrainId(person)));

    [When(@"Passenger's neuron is unloaded")]
    public async Task WhenUnloaded() => await (await Harness()).DeactivateGrainAsync<IPassengerIde>();

    [Then(@"(?:the|every) agent is told ""(.*)""")]
    public void ThenTold(string text)
    {
        Assert.Null(_refusal);
        Assert.NotEmpty(_answers);
        Assert.All(_answers, answer => Assert.Equal((false, text), (answer.IsError, answer.Text)));
    }

    [Then(@"the agent gets the error ""(.*)""")]
    public void ThenError(string text)
    {
        Assert.Null(_refusal);
        var answer = Assert.Single(_answers);
        Assert.Equal((true, text), (answer.IsError, answer.Text));
    }

    [Then(@"the agent is offered exactly:")]
    public void ThenOffered(Table table)
    {
        Assert.Null(_refusal);
        Assert.Equal(
            table.Rows.Select(static row => (row["Tool"], row["Only reads"] == "yes", row["Requires"])),
            _tools.Select(static tool => (tool.Name, tool.ReadOnly, Required(tool))));
    }

    [Then(@"it is refused because ""(.*)""")]
    public void ThenRefused(string reason)
    {
        Assert.NotNull(_refusal);
        Assert.Contains(reason, _refusal.Message, StringComparison.Ordinal);
    }

    [Then(@"Passenger was downloaded (\d+) times? and started (\d+) times?")]
    public void ThenCounted(int downloads, int starts)
        => Assert.Equal((downloads, starts), (_downloads.Count, _running.Values.Sum(static passenger => passenger.Starts)));

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null) { await _harness.DisposeAsync(); }
        _downloads.Dispose();
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    private static string Required(ToolDescriptor tool)
    {
        using var schema = JsonDocument.Parse(tool.InputSchema);
        return string.Join(", ", schema.RootElement.GetProperty("required").EnumerateArray().Select(static name => name.GetString()));
    }

    private static ISoftwareMcpServer McpServer(SoftwareTestHarness<PassengerSoftware> harness)
        => harness.Services.GetServices<ISoftwareMcpServer>().Single(static server => server.Name == "passenger");

    private string Solution(string name) => Path.Combine(_root, "solutions", name);

    private async Task Attempt(Func<SoftwareTestHarness<PassengerSoftware>, Task> act)
    {
        var harness = await Harness();
        (_refusal, _answers, _tools) = (null, [], []);
        _refusal = await Record.ExceptionAsync(() => act(harness));
    }

    private async Task<SoftwareTestHarness<PassengerSoftware>> Harness()
        => _harness ??= await SoftwareTestHarness<PassengerSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services =>
            {
                services.Configure<PassengerOptions>(options => options.DefaultWorkspaceRoot = _configuredFolder);
                services.Replace(ServiceDescriptor.Singleton(new PassengerBinary(_downloads, Path.Combine(_root, "tools"), _downloads.Release)));
                var real = services.Last(static service => service.ServiceType == typeof(INeuronProxies)).ImplementationFactory!;
                services.Replace(ServiceDescriptor.Singleton<INeuronProxies>(sp => new Neurons((INeuronProxies)real(sp), _running)));
            });

    private sealed class Neurons(INeuronProxies real, ConcurrentDictionary<BrainId, FakePassengerConnection> running) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
            => typeof(T) == typeof(IMcpToolConnection)
                ? (T)(object)running.GetOrAdd(id.Brain, static _ => new FakePassengerConnection())
                : real.Get<T>(id);
    }
}
