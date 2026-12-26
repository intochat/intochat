using Vaultwarden.Software.Server.Contracts;
using System.Net;
using System.Text;
using IntoChat.Sdk.Secrets;
using IntoChat.Testing;
using Vaultwarden.Software.Server.Internal;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Xunit;

namespace Vaultwarden.Software.Server.Specs;

[Binding]
public sealed class VaultwardenSourceSteps : IAsyncDisposable
{
    private SoftwareTestHarness<VaultwardenSoftware>? _harness;
    private ExternalSecretDescriptor[]? _descriptors;

    [When(@"""(.*)"" lists items from Vaultwarden org ""(.*)""")]
    public async Task WhenListsItems(string user, string org)
    {
        _harness = await SoftwareTestHarness<VaultwardenSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user,
            configureFakes: services =>
            {
                services.AddSingleton(new FakeVaultwardenHandler());
                services.AddHttpClient<VaultwardenApiClient>($"{VaultwardenSoftware.PackageId.FullName}:{nameof(VaultwardenApiClient)}")
                    .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<FakeVaultwardenHandler>());
            });

        _descriptors = await _harness.Get<IVaultwardenSource>(org).ListDescriptorsAsync();
    }

    [Then(@"Vaultwarden returns opaque SecretRef descriptors only")]
    public void ThenReturnsOpaqueDescriptors()
    {
        Assert.NotNull(_descriptors);
        var item = Assert.Single(_descriptors!);
        Assert.Equal("cipher-1", item.ItemId);
        Assert.True(item.BoundSlotRef.IsNamed);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private sealed class FakeVaultwardenHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"ciphers":[{"id":"cipher-1","name":"SSH Key"}]}""", Encoding.UTF8, "application/json"),
            });
    }
}
