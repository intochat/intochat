using DigitalBrain;
using IntoChat.Testing;
using IntoChat.Modules.Web;
using IntoChat.Tests.Integration.Journeys;
using IntoChat.Tests.Support.Fakes;
using IntoChat.Tests.Support.Fakes.Web;

namespace IntoChat.Tests.Integration.Modules.Web;

public sealed class WebSearchThroughAdapterFacts
{
    [Fact]
    public async Task SeededAndUnseededQueriesReturnExpectedResultsAndRecordQueries()
    {
        var expected = new WebResult("Acme", new Uri("https://acme.test"), "Acme moves freight.");
        await using var os = await Journey.Start(
            NeuronRuntimeKind.TestOS,
            f => f.WebSearch(s => s.Answer("acme", expected)),
            TestContext.Current.CancellationToken);

        var ada = os.Person("ada");
        var search = ada.Get<IWebSearch>(new NeuronId(ada.Brain, "web.search", IWebSearch.DefaultKey));

        var results = await search.Search("acme company overview", 3);
        Assert.Equal(expected, Assert.Single(results));

        Assert.Empty(await search.Search("unrelated topic", 3));
        Assert.Equal(["acme company overview", "unrelated topic"], os.Fake<FakeSearchAdapter>().Queries);
    }
}
