using System.Diagnostics;
using System.Text;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.Unit.Testing;

public sealed class KernelProcessHarnessAndOtlpFacts
{
    [Theory]
    [InlineData("STDOUT:\nfail: IntoChat.Kernel.Startup[0]\n      Boom\nSTDERR:\n")]
    [InlineData("STDOUT:\ncrit: Microsoft.AspNetCore.Hosting[6]\n      Fatal\nSTDERR:\n")]
    [InlineData("STDOUT:\nUnhandled exception. System.InvalidOperationException: Boom\nSTDERR:\n")]
    public void AssertZeroConsoleErrors_RejectsErrorCriticalAndUnhandledLines(string diagnostics)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => KernelProcessHarness.AssertZeroConsoleErrors(diagnostics));
        Assert.Contains("IntoChat.Kernel emitted error/critical/unhandled console logs", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AssertZeroConsoleErrors_AcceptsInfoAndWarnLines()
    {
        var diagnostics = """
            STDOUT:
            info: Microsoft.Hosting.Lifetime[14]
                  Now listening on: http://127.0.0.1:5000
            warn: IntoChat.Kernel.Probe[0]
                  Optional probe disabled.
            STDERR:
            """;

        KernelProcessHarness.AssertZeroConsoleErrors(diagnostics);
    }

    [Fact]
    public async Task AttachOutputCapture_CapturesImmediateStdoutAndStderrWithoutLoss()
    {
        var ct = TestContext.Current.CancellationToken;
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var logLock = new Lock();
        var observedLines = new List<string>();

        var startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"echo first-out & echo second-out & echo first-err 1>&2\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }
            : new ProcessStartInfo
            {
                FileName = "/bin/sh",
                Arguments = "-c \"printf 'first-out\\nsecond-out\\n'; printf 'first-err\\n' >&2\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

        using var process = new Process { StartInfo = startInfo };
        var (stdoutCompleted, stderrCompleted) = KernelProcessHarness.AttachOutputCapture(
            process,
            stdout,
            stderr,
            logLock,
            line =>
            {
                lock (logLock)
                {
                    observedLines.Add(line);
                }
            });

        Assert.True(process.Start());
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        await process.WaitForExitAsync(ct);
        await Task.WhenAll(stdoutCompleted.Task, stderrCompleted.Task).WaitAsync(TimeSpan.FromSeconds(5), ct);

        string capturedOut;
        string capturedErr;
        lock (logLock)
        {
            capturedOut = stdout.ToString();
            capturedErr = stderr.ToString();
        }

        Assert.Contains("first-out", capturedOut, StringComparison.Ordinal);
        Assert.Contains("second-out", capturedOut, StringComparison.Ordinal);
        Assert.Contains("first-err", capturedErr, StringComparison.Ordinal);
        Assert.Contains("first-out", observedLines);
        Assert.Contains("second-out", observedLines);
    }

    [Fact]
    public async Task OtlpZeroErrorCollector_WaitForDrainAsync_WaitsForInFlightRequestsAndQuietPeriod()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var collector = await OtlpZeroErrorCollector.StartAsync(ct);
        using var http = new HttpClient { BaseAddress = collector.Endpoint };

        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBody = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var delayedContent = new PushStreamContent(async stream =>
        {
            await stream.WriteAsync(new byte[] { 0x0A, 0x00 }, ct);
            await stream.FlushAsync(ct);
            requestStarted.TrySetResult();
            await releaseBody.Task.WaitAsync(ct);
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/logs") { Content = delayedContent };
        var postTask = http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await IntoChat.Testing.AsyncWait.EventuallyAsync(
            () => collector.InFlightRequests > 0,
            timeout: TimeSpan.FromSeconds(5),
            pollInterval: TimeSpan.FromMilliseconds(10),
            message: "Expected OTLP collector to observe in-flight request.",
            ct: ct);

        // Start drain wait while the OTLP ingest request is still in flight.
        var drainTask = collector.WaitForDrainAsync(
            quietPeriod: TimeSpan.FromMilliseconds(80),
            timeout: TimeSpan.FromSeconds(5),
            ct: ct);

        await Task.Delay(120, ct);
        Assert.False(drainTask.IsCompleted, "WaitForDrainAsync should not complete while an OTLP request is still in flight.");

        releaseBody.TrySetResult();
        using var response = await postTask;
        Assert.True(response.IsSuccessStatusCode);

        await drainTask;
        Assert.Equal(0, collector.InFlightRequests);
        Assert.True(collector.TotalBatchesReceived >= 1);
        collector.AssertZeroErrors();
    }

    private sealed class PushStreamContent(Func<Stream, Task> writer) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
            => writer(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }
}
