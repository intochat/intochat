using IntoChat.Host.Configuration;
using IntoChat.Runtime.Hosting;
using IntoChat.Sdk.Orleans.Serialization;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting.Tests.Unit;

public sealed class ConfigurationFileFacts
{
    [Fact]
    public void ConfigurationFileIsLoadedWhenTheKeyIsSet()
    {
        using var home = new IntoChat.Testing.TempDirectory("intochat-config-");
        var path = Path.Combine(home.Path, "config.json");
        File.WriteAllText(path, """{ "IntoChatOS": { "Probe": "from-file" } }""");

        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.HomeKey] = home.Path,
            [RuntimeHostExtensions.ConfigurationFileKey] = path,
        });
        builder.AddIntoChatRuntime([]);
        Assert.Equal("from-file", builder.Configuration["IntoChatOS:Probe"]);
        Assert.Equal("IntoChatOS__ConfigurationFile", RuntimeHostExtensions.ConfigurationFileEnvironmentVariable);
    }
}
