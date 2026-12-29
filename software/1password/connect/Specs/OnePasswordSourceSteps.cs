using System.Net;
using System.Text;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using OnePassword.Software.Connect.Contracts;
using OnePassword.Software.Connect.Internal;
using Reqnroll;
using Xunit;

namespace OnePassword.Software.Connect.Specs;

[Binding]
public sealed class OnePasswordSourceSteps : IAsyncDisposable
{
    private SoftwareTestHarness<OnePasswordSoftware>? _harness;
    private ExternalSecretDescriptor[]? _descriptors;
    private SettingsSchema? _schema;
    private ConnectorDescriptor? _connector;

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

    [When(@"""(.*)"" inspects 1Password settings and connector metadata")]
    public async Task WhenInspectsMetadata(string user)
    {
        _ = user;
        var contributor = new OnePasswordSettingsContributor();
        _schema = contributor.DescribeSettings();
        _connector = await contributor.DescribeConnectorAsync();
    }

    [Then(@"1Password contributes to Settings section ""(.*)"" with brand ""(.*)""")]
    public void ThenContributesToVault(string section, string brandAsset)
    {
        Assert.NotNull(_schema);
        Assert.NotNull(_connector);
        Assert.Equal(section, _schema!.Section.ToString());
        Assert.Contains(_schema.SecretSlots ?? [], static s => s.SecretName == "connector.1password.connect_token");
        Assert.Equal(brandAsset, _connector!.BrandAsset);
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
