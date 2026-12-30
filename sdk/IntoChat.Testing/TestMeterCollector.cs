using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using IntoChat.Telemetry;

namespace IntoChat.Testing;

/// <summary>
/// Predicate for filtering OpenTelemetry measurements by their tag list.
/// </summary>
public delegate bool MeasurementTagPredicate(ReadOnlySpan<KeyValuePair<string, object?>> tags);

/// <summary>
/// Thread-safe, idempotently disposable <see cref="MeterListener"/> helper for test suites.
/// Subscribes to <see cref="IntoChatTelemetry.ServiceName"/> (or a custom meter name),
/// optionally filters by instrument name(s) and tags, and unsubscribes unconditionally on <see cref="Dispose"/>.
/// </summary>
public sealed class TestMeterCollector : IDisposable
{
    private readonly MeterListener _listener;
    private readonly HashSet<string>? _instrumentNames;
    private readonly MeasurementTagPredicate? _tagFilter;
    private readonly ConcurrentDictionary<string, InstrumentBucket> _buckets = new(StringComparer.Ordinal);
    private int _disposed;

    public TestMeterCollector(
        MeasurementTagPredicate? tagFilter = null,
        string? meterName = IntoChatTelemetry.ServiceName)
        : this(instrumentNames: null, tagFilter, meterName)
    {
    }

    public TestMeterCollector(params string[] instrumentNames)
        : this((IReadOnlyCollection<string>?)instrumentNames, tagFilter: null, IntoChatTelemetry.ServiceName)
    {
    }

    public TestMeterCollector(
        IReadOnlyCollection<string>? instrumentNames,
        MeasurementTagPredicate? tagFilter = null,
        string? meterName = IntoChatTelemetry.ServiceName)
    {
        _tagFilter = tagFilter;
        if (instrumentNames is { Count: > 0 })
        {
            _instrumentNames = new HashSet<string>(instrumentNames, StringComparer.Ordinal);
        }

        _listener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (meterName is not null && !string.Equals(instrument.Meter.Name, meterName, StringComparison.Ordinal))
                {
                    return;
                }

                if (_instrumentNames is null || _instrumentNames.Contains(instrument.Name))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };

        _listener.SetMeasurementEventCallback<long>(OnLongMeasurement);
        _listener.SetMeasurementEventCallback<int>(OnIntMeasurement);
        _listener.SetMeasurementEventCallback<double>(OnDoubleMeasurement);
        _listener.Start();
    }

    public long GetLongSum(string instrumentName)
        => _buckets.TryGetValue(instrumentName, out var bucket) ? bucket.LongSum : 0;

    public long GetCount(string instrumentName)
        => _buckets.TryGetValue(instrumentName, out var bucket) ? bucket.Count : 0;

    public bool HasMeasurements(string instrumentName)
        => GetCount(instrumentName) > 0;

    public IReadOnlyList<long> GetLongValues(string instrumentName)
        => _buckets.TryGetValue(instrumentName, out var bucket) ? bucket.GetLongValues() : [];

    public IReadOnlyList<double> GetDoubleValues(string instrumentName)
        => _buckets.TryGetValue(instrumentName, out var bucket) ? bucket.GetDoubleValues() : [];

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _listener.Dispose();
    }

    private void OnLongMeasurement(
        Instrument instrument,
        long measurement,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state)
    {
        if (!ShouldRecord(instrument, tags))
        {
            return;
        }

        GetBucket(instrument.Name).RecordLong(measurement);
    }

    private void OnIntMeasurement(
        Instrument instrument,
        int measurement,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state)
    {
        if (!ShouldRecord(instrument, tags))
        {
            return;
        }

        GetBucket(instrument.Name).RecordLong(measurement);
    }

    private void OnDoubleMeasurement(
        Instrument instrument,
        double measurement,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state)
    {
        if (!ShouldRecord(instrument, tags))
        {
            return;
        }

        GetBucket(instrument.Name).RecordDouble(measurement);
    }

    private bool ShouldRecord(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        if (_instrumentNames is not null && !_instrumentNames.Contains(instrument.Name))
        {
            return false;
        }

        return _tagFilter is null || _tagFilter(tags);
    }

    private InstrumentBucket GetBucket(string instrumentName)
        => _buckets.GetOrAdd(instrumentName, static _ => new InstrumentBucket());

    private sealed class InstrumentBucket
    {
        private long _longSum;
        private long _count;
        private readonly ConcurrentQueue<long> _longValues = new();
        private readonly ConcurrentQueue<double> _doubleValues = new();

        public long LongSum => Volatile.Read(ref _longSum);

        public long Count => Volatile.Read(ref _count);

        public void RecordLong(long value)
        {
            Interlocked.Add(ref _longSum, value);
            Interlocked.Increment(ref _count);
            _longValues.Enqueue(value);
        }

        public void RecordDouble(double value)
        {
            Interlocked.Increment(ref _count);
            _doubleValues.Enqueue(value);
        }

        public IReadOnlyList<long> GetLongValues() => [.. _longValues];

        public IReadOnlyList<double> GetDoubleValues() => [.. _doubleValues];
    }
}
