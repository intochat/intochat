using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.Aspire;

namespace IntoChat.OS.Tests.Unit.Components.Aspire;

public sealed class AspireFacts
{
    [Fact]
    public async Task AspireOptionsValidationNeuronTelemetryAndKernelNames()
    {
        new AspireOptions().Validate();
        Assert.Equal(DigitalBrain.Confirmation.ConfirmationRules.DefaultExpiry, new AspireOptions().CommandConfirmationExpiry);

        foreach (var bad in new[] { "00:00:00", "-00:00:01", "7.00:00:01" })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandConfirmationExpiry = TimeSpan.Parse(bad, System.Globalization.CultureInfo.InvariantCulture) }.Validate());
        }
        foreach (var good in new[] { "00:00:30", "7.00:00:00" })
        {
            new AspireOptions { CommandConfirmationExpiry = TimeSpan.Parse(good, System.Globalization.CultureInfo.InvariantCulture) }.Validate();
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandTimeout = TimeSpan.Zero }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new AspireOptions { CommandTimeout = TimeSpan.FromSeconds(-1) }.Validate());

        await AspireNeuronRecordsLogsAndTracesAndReportsDisconnectedWithoutABridge();
        AspireLiveTelemetryConvertsActivityDurationToExactMicroseconds();
        TheKernelRuleNamesTheSameStringsAsTheAppHost();
    }

    private static async Task AspireNeuronRecordsLogsAndTracesAndReportsDisconnectedWithoutABridge()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        await using var os = TestOS.Local();
        os.Register<AspireNeuron>();
        var aspire = os.Get<IAspire>(new NeuronId(new BrainId("local"), "aspire", "aspire"));

        var resources = await aspire.Resources();
        Assert.False(resources.Connected);
        Assert.Empty(resources.Items);

        await aspire.RecordLogAsync(new AspireLogEntry(DateTimeOffset.UtcNow, "os", "Error", "NullReferenceException in CalculatorApp", "System.NullReferenceException"));
        await aspire.RecordTraceAsync(new AspireTraceSpan("trace-1", "span-1", "os", "calculator.add", "Error", 1250, "DivideByZeroException"));
    }

    private static void AspireLiveTelemetryConvertsActivityDurationToExactMicroseconds()
    {
        var start = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        using var subMillisecond = new Activity("sub-ms");
        subMillisecond.SetStartTime(start);
        subMillisecond.SetEndTime(start + TimeSpan.FromTicks(7_500)); // 0.75 ms = 750 us
        Assert.Equal(750, AspireLiveTelemetry.ToSpan(subMillisecond).DurationMicroseconds);

        using var multiMillisecond = new Activity("multi-ms");
        multiMillisecond.SetStartTime(start);
        multiMillisecond.SetEndTime(start + TimeSpan.FromTicks(123_450)); // 12.345 ms = 12345 us
        Assert.Equal(12345, AspireLiveTelemetry.ToSpan(multiMillisecond).DurationMicroseconds);

        AspireLiveTelemetry.EnsureListener();
        var opName = $"AspireDurationProbe-{Guid.NewGuid():N}";
        using var source = new ActivitySource("IntoChat.OS.AspireDurationTest");
        using (var live = source.StartActivity(opName, ActivityKind.Internal))
        {
            Assert.NotNull(live);
            live!.SetStartTime(start);
            live.SetEndTime(start + TimeSpan.FromTicks(25_000)); // 2.5 ms = 2500 us
        }

        var captured = Assert.Single(AspireLiveTelemetry.SnapshotSpans(), s => s.Name == opName);
        Assert.Equal(2500, captured.DurationMicroseconds);
    }

    private static void TheKernelRuleNamesTheSameStringsAsTheAppHost()
    {
        // Mirrors IntoChat.OS.Aspire.Hosting.ResourceNames (OsInstances): two assemblies, one rule.
        Assert.True(KernelNames.IsInstance("os", "os"));
        Assert.True(KernelNames.IsInstance("os-a", "os"));
        Assert.True(KernelNames.IsInstance("os-b", "os"));
        Assert.False(KernelNames.IsInstance("os-gateway", "os"));
        Assert.False(KernelNames.IsInstance("OperatingSystem-a", "os"));
        Assert.False(KernelNames.IsInstance("os-a", "OperatingSystem"));
        Assert.True(KernelNames.IsInstance("OperatingSystem-a", "OperatingSystem"));
        Assert.False(KernelNames.IsInstance("OperatingSystem-front", "OperatingSystem"));
        Assert.Equal("os", KernelNames.RoleOf("os"));
        Assert.Equal("os", KernelNames.RoleOf("os-a"));
        Assert.Equal("OperatingSystem", KernelNames.RoleOf("OperatingSystem-a"));
    }
}
