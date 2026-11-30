using DigitalBrain.Access;
using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

// Item 857, step 1a: shadow mode is only useful if its disagreements reach the telemetry pipeline, so step 1b is decided on data.
public sealed class AuthorityShadowTelemetryFacts
{
    [Fact]
    public void TheServiceDefaultsExportTheAuthorityShadowDisagreementCounter()
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        var exporter = new MeterNames();
        using var reader = new BaseExportingMetricReader(exporter);
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddReader(reader));
        using var app = builder.Build();
        _ = app.Services.GetRequiredService<MeterProvider>();

        AuthorityShadow.Compare("authority-shadow-telemetry-facts", decided: true, shadow: false, caller: null);
        reader.Collect();

        Assert.Contains(AuthorityShadow.MeterName, exporter.Seen);
    }

    private sealed class MeterNames : BaseExporter<Metric>
    {
        public HashSet<string> Seen { get; } = new(StringComparer.Ordinal);

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                if (metric.Name == AuthorityShadow.DisagreementsName) { Seen.Add(metric.MeterName); }
            }

            return ExportResult.Success;
        }
    }
}
