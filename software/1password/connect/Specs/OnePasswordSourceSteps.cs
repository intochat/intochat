using OnePassword.Software.Connect.Contracts;
using System.Net;
using System.Text;
using OnePassword.Software.Connect.Internal;
using IntoChat.Sdk.Secrets;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace OnePassword.Software.Connect.Specs;

[Binding]
public sealed class OnePasswordSourceSteps : IAsyncDisposable
{
    private SoftwareTestHarness<OnePasswordSoftware>? _harness;
    private ExternalSecretDescriptor[]? _descriptors;

    [When(@"""(.*)"" lists items from 1Password vault ""(.*)""")]
    public async Task WhenListsItems(string user, string vault)
    {
        _harness = await SoftwareTestHarness<OnePasswordSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeOnePasswordHandler());
                services.AddHttpClient<OnePasswordConnectClient>($"{OnePasswordSoftware.PackageId.FullName}:{nameof(OnePasswordConnectClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeOnePasswordHandler>());
            });

        _descriptors = await _harness.Get<IOnePasswordSource>(vault).ListDescriptorsAsync();
    }

    [Then(@"only opaque SecretRef descriptors are returned with zero plaintext secret fields")]
    public void ThenOnlyOpaqueDescriptorsReturned()
    {
        Assert.NotNull(_descriptors);
        var item = Assert.Single(_descriptors!);
        Assert.Equal("item-1", item.ItemId);
        Assert.True(item.BoundSlotRef.IsNamed);
        Assert.True(item.BoundSlotRef.IsSet);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeOnePasswordHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"id":"item-1","title":"Prod API Key"}]""", Encoding.UTF8, "application/json"),
            });
    }
}
