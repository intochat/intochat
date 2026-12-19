using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Unit.AspireHosting;

public sealed class ServiceDefaultsTelemetryFacts
{
    [Fact]
    public void TelemetryIntegrationOptionsReadsNestedEnableSensitiveDataKeyAndOtlpEndpoint()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [TelemetryIntegrationOptions.ExporterEndpointKey] = "http://localhost:21124",
                [TelemetryIntegrationOptions.EnableSensitiveDataKey] = "true",
            })
            .Build();

        var options = TelemetryIntegrationOptions.From(configuration);

        Assert.Equal("http://localhost:21124", options.ExporterEndpoint);
        Assert.True(options.EnableSensitiveData);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void AddServiceDefaultsEnablesMicrosoftExtensionsAiInfoLogsOnlyWhenSensitiveDataEnabled(string? setting, bool expectInfoEnabled)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [TelemetryIntegrationOptions.EnableSensitiveDataKey] = setting,
        });

        _ = builder.AddServiceDefaults();
        using var host = builder.Build();

        var logger = host.Services
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Microsoft.Extensions.AI.OpenTelemetryChatClient");

        Assert.Equal(expectInfoEnabled, logger.IsEnabled(LogLevel.Information));
    }
}
