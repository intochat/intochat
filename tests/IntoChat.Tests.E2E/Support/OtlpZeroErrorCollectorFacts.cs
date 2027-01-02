using System.Net;
using System.Text;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Support;

public sealed class OtlpZeroErrorCollectorFacts
{
    private const string QueueReceiver = "Orleans.Providers.MemoryAdapterReceiver`1[[Orleans.Providers.DefaultMemoryMessageBodySerializer]].signals.signals-5";
    private const string PullingAgent = "Orleans.Streams.signals";

    [Theory]
    [InlineData(QueueReceiver, "OperationCanceledException")]
    [InlineData(PullingAgent, "OperationCanceledException")]
    [InlineData(PullingAgent, "TaskCanceledException")]
    public async Task ACancelledQueueRead_IsLeftOutAndCounted(string category, string exceptionType)
    {
        await using var otlp = await CollectAsync(category, exceptionType);

        Assert.Equal(1, otlp.TotalLogRecordsReceived);
        Assert.Equal(1, otlp.CancelledQueueReadsLeftOut);
        otlp.AssertZeroErrors();
        Assert.Contains("1 cancelled queue read(s) left out", TestContext.Current.TestOutputHelper!.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(QueueReceiver, "TimeoutException")]
    [InlineData(PullingAgent, "OrleansException")]
    [InlineData(PullingAgent, null)]
    [InlineData("Orleans.Runtime.Catalog", "OperationCanceledException")]
    [InlineData("IntoChat.Software.Chat", "OperationCanceledException")]
    public async Task AnyOtherErrorLog_FailsTheGateAndNamesItsSource(string category, string? exceptionType)
    {
        await using var otlp = await CollectAsync(category, exceptionType);

        var failure = Assert.Throws<InvalidOperationException>(() => otlp.AssertZeroErrors());
        Assert.Contains($"category='{category}' exception='{exceptionType}': read failed", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, otlp.CancelledQueueReadsLeftOut);
    }

    private static async Task<OtlpZeroErrorCollector> CollectAsync(string category, string? exceptionType)
    {
        var ct = TestContext.Current.CancellationToken;
        var otlp = await OtlpZeroErrorCollector.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = otlp.Endpoint };
        using var content = new ByteArrayContent(ErrorLogExport(category, exceptionType));
        using var response = await client.PostAsync("/v1/logs", content, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return otlp;
    }

    // ExportLogsServiceRequest { resource_logs = 1 { scope_logs = 2 { scope = 1, log_records = 2 { severity_number = 2, body = 5, attributes = 6 } } } }
    private static byte[] ErrorLogExport(string category, string? exceptionType)
    {
        const byte SeverityNumberTag = 2 << 3;
        const byte SeverityError = 17;
        byte[] record = [SeverityNumberTag, SeverityError, .. Field(5, Text(1, "read failed"))];
        if (exceptionType is not null)
        {
            record = [.. record, .. Field(6, [.. Text(1, "exception.type"), .. Field(2, Text(1, exceptionType))])];
        }

        return Field(1, Field(2, [.. Field(1, Text(1, category)), .. Field(2, record)]));
    }

    private static byte[] Text(int number, string value) => Field(number, Encoding.UTF8.GetBytes(value));

    private static byte[] Field(int number, byte[] payload) => [(byte)((number << 3) | 2), .. Varint(payload.Length), .. payload];

    private static IEnumerable<byte> Varint(int value)
    {
        for (; value >= 0x80; value >>= 7)
        {
            yield return (byte)(value | 0x80);
        }

        yield return (byte)value;
    }
}
