using System.Net;
using System.Text;
using ClickHouse.Software.ClickHouse.Contracts;
using ClickHouse.Software.ClickHouse.Internal;
using IntoChat.Sdk.Data;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace ClickHouse.Software.ClickHouse.Specs;

[Binding]
public sealed class ClickHouseSqlSteps : IAsyncDisposable
{
    private SoftwareTestHarness<ClickHouseSoftware>? _harness;
    private SqlQueryResult? _result;
    private Exception? _lastException;

    [When(@"""(.*)"" calls ClickHouseDatabase\.QueryReadOnlyAsync with ""(.*)""")]
    public async Task WhenCallsQueryReadOnly(string user, string sql)
    {
        _harness ??= await SoftwareTestHarness<ClickHouseSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeClickHouseHandler());
                services.AddHttpClient<ClickHouseHttpClient>($"{ClickHouseSoftware.PackageId.FullName}:{nameof(ClickHouseHttpClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeClickHouseHandler>());
            });

        _lastException = null;
        try
        {
            _result = await _harness.Get<IClickHouseDatabase>("analytics").QueryReadOnlyAsync(sql);
        }
        catch (InvalidOperationException ex)
        {
            _lastException = ex;
        }
    }

    [Then(@"ClickHouse returns (\d+) row")]
    public void ThenClickHouseReturnsRows(int expectedRows)
    {
        Assert.NotNull(_result);
        Assert.Equal(expectedRows, _result!.RowCount);
    }

    [Then(@"SqlReadOnlyGuard rejects the ClickHouse query")]
    public void ThenSqlReadOnlyGuardRejects()
        => Assert.IsType<InvalidOperationException>(_lastException);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeClickHouseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"meta":[{"name":"count()","type":"UInt64"}],"data":[["42"]]}""", Encoding.UTF8, "application/json"),
            });
    }
}
