using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Testing;

namespace IntoChat.Modules.Web;

public sealed class WebModuleOnTestOS
{
    [Fact]
    public async Task ModuleRegistersOnTestOS()
    {
        await using var os = TestHost.Local();
        os.Register(typeof(IntoChat.Provisioning.ProvisioningModule).Assembly);
        Assert.Equal("webtools", WebHosting.ManifestName);
        Assert.Equal(typeof(IWebSearch).Assembly, WebHosting.Contracts);
    }

    [Fact]
    public void ConfigureServicesRegistersNamedHttpClients()
    {
        var services = new global::Microsoft.Extensions.DependencyInjection.ServiceCollection();
        var config = new global::Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        WebHosting.ConfigureServices(services, config);

        using var provider = global::Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions
            .BuildServiceProvider(services);
        var factory = global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<IHttpClientFactory>(provider);
        Assert.NotNull(factory.CreateClient(WebHosting.PublicHttpClientName));
        Assert.NotNull(factory.CreateClient(WebHosting.SearchHttpClientName));
    }

    [Fact]
    public void ContractsArePlainNeuronContracts()
    {
        Assert.Equal("web.search", PlainNeuronContracts.TypeOf(typeof(IWebSearch)));
        Assert.Equal("web.read", PlainNeuronContracts.TypeOf(typeof(IWebRead)));
        Assert.Equal("web/search", IWebSearch.DefaultKey);
        Assert.Equal("web/read", IWebRead.DefaultKey);
    }

    [Fact]
    public void DefaultOptionsUseFreeProviderAndValidateOutOfTheBox()
    {
        var defaults = new WebModuleOptions();
        Assert.Equal(SearchProvider.Free, defaults.Provider);
        Assert.Null(defaults.SearxngUrl);
        defaults.Validate();
    }

    [Fact]
    public void ValidateRefusesSearxngWithoutValidUrl()
    {
        var missing = new WebModuleOptions { Provider = SearchProvider.Searxng, SearxngUrl = null };
        Assert.Throws<ArgumentException>(missing.Validate);

        var relative = new WebModuleOptions { Provider = SearchProvider.Searxng, SearxngUrl = new Uri("/search", UriKind.Relative) };
        Assert.Throws<ArgumentException>(relative.Validate);

        var nonHttp = new WebModuleOptions { Provider = SearchProvider.Searxng, SearxngUrl = new Uri("ftp://searxng.local") };
        Assert.Throws<ArgumentException>(nonHttp.Validate);

        var badLimit = new WebModuleOptions { MaxMarkdownChars = 0 };
        Assert.Throws<ArgumentException>(badLimit.Validate);

        var valid = new WebModuleOptions { Provider = SearchProvider.Searxng, SearxngUrl = new Uri("http://localhost:8080") };
        valid.Validate();
    }

    [Fact]
    public void ToolSchemasGeneratesWebSearchWithOptionalCountAndWebRead()
    {
        var searchSchemas = ToolSchemas.Of(typeof(IWebSearch));
        var search = Assert.Single(searchSchemas, static s => s.Name == "web_search");
        Assert.Equal("Search", search.Method);
        Assert.Equal("web/search", search.DefaultKey);

        using (var doc = JsonDocument.Parse(search.ParametersJson))
        {
            var props = doc.RootElement.GetProperty("properties");
            Assert.True(props.TryGetProperty("query", out _));
            Assert.True(props.TryGetProperty("count", out _));
            var required = doc.RootElement.GetProperty("required").EnumerateArray().Select(static e => e.GetString()).ToArray();
            Assert.Contains("query", required);
            Assert.DoesNotContain("count", required);
        }

        var readSchemas = ToolSchemas.Of(typeof(IWebRead));
        var read = Assert.Single(readSchemas, static s => s.Name == "web_read");
        Assert.Equal("Read", read.Method);
        Assert.Equal("web/read", read.DefaultKey);
    }
}
