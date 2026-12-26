using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace IntoChat.Tests.Support;

public sealed class OtlpZeroErrorCollectorFixture : BaseExporter<LogRecord>, IDisposable
{
    private readonly ConcurrentBag<string> _errors = [];
    private readonly ActivityListener _activityListener;

    public OtlpZeroErrorCollectorFixture()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = static _ => true,
            Sample = static (ref _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.Status == ActivityStatusCode.Error
                    || (activity.GetTagItem("http.response.status_code") is int code && code >= 500))
                {
                    _errors.Add($"SpanError: {activity.DisplayName} ({activity.StatusDescription})");
                }
            },
        };
        ActivitySource.AddActivityListener(_activityListener);
    }

    public IReadOnlyCollection<string> Errors => [.. _errors];

    public override ExportResult Export(in Batch<LogRecord> batch)
    {
        foreach (var record in batch)
        {
            if (record.LogLevel >= LogLevel.Error || record.Exception is not null)
            {
                _errors.Add($"LogError [{record.CategoryName}]: {record.FormattedMessage} {record.Exception}");
            }
        }

        return ExportResult.Success;
    }

    public void AssertZeroErrors()
    {
        if (!_errors.IsEmpty)
        {
            throw new InvalidOperationException(
                $"OTLP Zero-Error Gate failed with {_errors.Count} error(s):\n{string.Join("\n", _errors)}");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _activityListener.Dispose();
        }

        base.Dispose(disposing);
    }
}
