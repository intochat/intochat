using IntoChat.Host.Http.Surface;

namespace IntoChat.Modules.Salesforce.Tests.Integration;

public sealed class SalesforceEndpointFacts
{
    [Fact]
    public void TheModuleMapsNoRoutesBecauseLoginAndCallbackAreThePlatforms()
        => Assert.False(typeof(IHttpModule).IsAssignableFrom(typeof(SalesforceHosting)));

    [Fact]
    public void TheOrgOAuthMethodReadsItsClientFromTheDeclaredSalesforceIntegration()
    {
        var connector = Assert.Single(SalesforceHosting.Connectors);
        var method = Assert.Single(connector.OAuthMethods);
        var integration = SalesforceHosting.Integration;
        Assert.Equal(integration.Id, method.IntegrationId);

        Assert.Contains(method.Id, connector.AuthMethods);
        Assert.Contains(method.IntegrationId, connector.RequiredIntegrations);
        Assert.Contains(method.ClientIdField, integration.SecretFields);
        Assert.Contains(method.ClientSecretField, integration.SecretFields);
        Assert.Equal(["mcp_api", "refresh_token"], method.Scopes);
        Assert.True(method.Pkce);
    }

    [Fact]
    public void LocalProtocolFixtureRequiresAnExplicitLoopbackChoice()
    {
        var options = new SalesforceModuleOptions { McpEndpoint = new("http://127.0.0.1:1234/mcp") };
        Assert.Throws<InvalidOperationException>(options.ResolveMcpEndpoint);
        options.AllowLoopbackMcp = true;
        Assert.Equal(options.McpEndpoint, options.ResolveMcpEndpoint());
        options.McpEndpoint = new("http://example.com/mcp");
        Assert.Throws<InvalidOperationException>(options.ResolveMcpEndpoint);
        Assert.Equal(SalesforceHosting.DefaultMcpEndpoint, new SalesforceModuleOptions().ResolveMcpEndpoint());
    }
}
