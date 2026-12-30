using System.Diagnostics.Metrics;
using IntoChat.Telemetry;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Testing;

public sealed class TestMeterCollectorFacts
{
    [Fact]
    public void FiltersByInstrumentNameAndTagPredicate()
    {
        var tagValue = $"scope-{Guid.NewGuid():N}";
        using var collector = new TestMeterCollector(
            ["intochat.notes.saved"],
            tagFilter: tags =>
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == "test.scope" && Equals(tag.Value, tagValue))
                    {
                        return true;
                    }
                }

                return false;
            });

        IntoChatTelemetry.NotesSaved.Add(3, new KeyValuePair<string, object?>("test.scope", tagValue));
        IntoChatTelemetry.NotesSaved.Add(5, new KeyValuePair<string, object?>("test.scope", "other-scope"));
        IntoChatTelemetry.TasksCreated.Add(7, new KeyValuePair<string, object?>("test.scope", tagValue));

        Assert.Equal(3, collector.GetLongSum("intochat.notes.saved"));
        Assert.Equal(1, collector.GetCount("intochat.notes.saved"));
        Assert.Equal(0, collector.GetLongSum("intochat.tasks.created"));
    }

    [Fact]
    public void DisposeIsIdempotentAndStopsRecordingMeasurements()
    {
        var meterName = $"IntoChat.TestMeter.{Guid.NewGuid():N}";
        using var meter = new Meter(meterName);
        var counter = meter.CreateCounter<long>("test.counter");
        var histogram = meter.CreateHistogram<double>("test.latency");

        var collector = new TestMeterCollector(["test.counter", "test.latency"], meterName: meterName);
        counter.Add(2);
        histogram.Record(12.5);

        Assert.Equal(2, collector.GetLongSum("test.counter"));
        Assert.Equal(1, collector.GetCount("test.latency"));
        Assert.Equal([12.5], collector.GetDoubleValues("test.latency"));

        collector.Dispose();
        collector.Dispose();

        counter.Add(10);
        histogram.Record(99.0);

        Assert.Equal(2, collector.GetLongSum("test.counter"));
        Assert.Equal(1, collector.GetCount("test.latency"));
    }

    [Fact]
    public async Task HandlesConcurrentMeasurementsSafely()
    {
        var meterName = $"IntoChat.ConcurrentMeter.{Guid.NewGuid():N}";
        using var meter = new Meter(meterName);
        var counter = meter.CreateCounter<long>("test.concurrent");
        using var collector = new TestMeterCollector(["test.concurrent"], meterName: meterName);

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                for (var i = 0; i < 100; i++)
                {
                    counter.Add(1);
                }
            }, TestContext.Current.CancellationToken));

        await Task.WhenAll(tasks);

        Assert.Equal(800, collector.GetLongSum("test.concurrent"));
        Assert.Equal(800, collector.GetCount("test.concurrent"));
    }
}
