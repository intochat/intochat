using System.Net;
using System.Text;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Salesforce.Software.Crm.Contracts;
using Salesforce.Software.Crm.Internal;
using Xunit;

namespace Salesforce.Software.Crm.Specs;

[Binding]
public sealed class SalesforceCrmSteps : IAsyncDisposable
{
    private SoftwareTestHarness<SalesforceSoftware>? _harness;
    private SalesforceQueryResult? _result;
    private Exception? _lastException;

    [When(@"""(.*)"" runs read-only SOQL ""(.*)"" on Salesforce org ""(.*)""")]
    public async Task WhenRunsReadOnlySoql(string user, string soql, string org)
    {
        _harness ??= await SoftwareTestHarness<SalesforceSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeSalesforceHandler());
                services.AddHttpClient<SalesforceApiClient>($"{SalesforceSoftware.PackageId.FullName}:{nameof(SalesforceApiClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeSalesforceHandler>());
            });

        _result = await _harness.Get<ISalesforceCrm>(org).QuerySoqlReadOnlyAsync(soql);
    }

    [Then(@"Salesforce returns (\d+) record")]
    public void ThenSalesforceReturnsRecords(int count)
    {
        Assert.NotNull(_result);
        Assert.Equal(count, _result!.TotalSize);
    }

    [When(@"""(.*)"" runs mutating SOQL ""(.*)"" on Salesforce org ""(.*)""")]
    public async Task WhenRunsMutatingSoql(string _, string soql, string org)
    {
        _lastException = null;
        try
        {
            await _harness!.Get<ISalesforceCrm>(org).QuerySoqlReadOnlyAsync(soql);
        }
        catch (InvalidOperationException ex)
        {
            _lastException = ex;
        }
    }

    [Then(@"SoqlReadOnlyGuard rejects the SOQL query")]
    public void ThenSoqlReadOnlyGuardRejects()
        => Assert.IsType<InvalidOperationException>(_lastException);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeSalesforceHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"totalSize":1,"records":[{"Id":"006000000000001"}]}""", Encoding.UTF8, "application/json"),
            });
    }
}
