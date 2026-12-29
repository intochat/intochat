using IntoChat.Testing;
using Reqnroll;
using Xunit;
using Zaneris.Software.Passenger.Contracts;

namespace Zaneris.Software.Passenger.Specs;

[Binding]
public sealed class PassengerCodebaseSteps : IAsyncDisposable
{
    private SoftwareTestHarness<PassengerSoftware>? _harness;
    private string _workspace = string.Empty;

    [When(@"""(.*)"" indexes symbol ""(.*)"" in PassengerIde for workspace ""(.*)""")]
    public async Task WhenIndexesSymbol(string user, string symbolName, string workspace)
    {
        _workspace = workspace;
        _harness = await SoftwareTestHarness<PassengerSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user);

        await _harness.Get<IPassengerIde>(workspace)
            .IndexSymbolAsync(new PassengerSymbolDto(symbolName, "Class", "software/github/github/Internal/GitHubNeurons.cs", 25));
    }

    [Then(@"PassengerIde\.FindSymbolsAsync for ""(.*)"" returns ""(.*)""")]
    public async Task ThenFindSymbolsReturns(string query, string expectedName)
    {
        var matches = await _harness!.Get<IPassengerIde>(_workspace).FindSymbolsAsync(query);
        var match = Assert.Single(matches);
        Assert.Equal(expectedName, match.Name);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
