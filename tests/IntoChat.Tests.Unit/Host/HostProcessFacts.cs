using System.Collections;
using System.Diagnostics;
using IntoChat.Host.Execution;

namespace IntoChat.Tests.Unit.Host;

public sealed class HostProcessFacts
{
    private const int OneMegabyte = 1024 * 1024;

    [Fact]
    public async Task AChildWritingAMegabyteToStandardErrorCompletes()
    {
        var request = OperatingSystem.IsWindows()
            ? new HostProcessRequest("powershell", ["-NoProfile", "-NonInteractive", "-Command", $"[Console]::Error.Write('x' * {OneMegabyte}); [Console]::Out.Write('done')"])
            : new HostProcessRequest("/bin/sh", ["-c", $"head -c {OneMegabyte} /dev/zero | tr '\\0' x 1>&2; printf done"]);

        var result = await HostProcess.RunAsync(request with { Timeout = TimeSpan.FromSeconds(60) }, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.Error.Length >= OneMegabyte, $"stderr carried {result.Error.Length} chars");
        Assert.Equal("done", result.Output.Trim());
    }

    [Fact]
    public async Task CancellingKillsTheWholeProcessTree()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var spawned = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = HostProcess.RunAsync(SpawnSleepingGrandchild(spawned), cancel.Token);

        using var grandchild = await GrandchildAsync(spawned, run);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await AssertExitsAsync(grandchild);
    }

    [Fact]
    public async Task ATimeoutKillsTheTreeAndThrowsTimeoutException()
    {
        var spawned = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = HostProcess.RunAsync(SpawnSleepingGrandchild(spawned) with { Timeout = TimeSpan.FromSeconds(15) }, TestContext.Current.CancellationToken);

        using var grandchild = await GrandchildAsync(spawned, run);

        await Assert.ThrowsAsync<TimeoutException>(() => run);
        await AssertExitsAsync(grandchild);
    }

    [Fact]
    public async Task ScrubbedSecretsAreAbsentInTheChildAndCustodyIsNeverForwarded()
    {
        const string secret = "HOSTPROCESS_FACTS_DEPLOY_SECRET";
        const string custody = "HOSTPROCESS_FACTS_MASTER_KEY";
        const string cloud = "HOSTPROCESS_FACTS_CLOUD_TOKEN";
        var baseEnvironment = SnapshotProcessEnvironment();
        baseEnvironment[secret] = "leaked-secret-value";
        baseEnvironment[custody] = "leaked-custody-value";
        baseEnvironment[cloud] = "forwarded-cloud-value";

        var request = (OperatingSystem.IsWindows()
            ? new HostProcessRequest("cmd.exe", ["/d", "/c", $"echo S=%{secret}% M=%{custody}% C=%{cloud}% E=%EXPLICIT%"])
            : new HostProcessRequest("/bin/sh", ["-c", $"printf 'S=%s M=%s C=%s E=%s' \"${secret}\" \"${custody}\" \"${cloud}\" \"$EXPLICIT\""]))
            with
        {
            BaseEnvironment = baseEnvironment,
            Forward = [custody, "HOSTPROCESS_FACTS_CLOUD_*"],
            Environment = new Dictionary<string, string> { ["EXPLICIT"] = "set" },
        };

        var result = await HostProcess.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("leaked-secret-value", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("leaked-custody-value", result.Output, StringComparison.Ordinal);
        Assert.Contains("C=forwarded-cloud-value", result.Output, StringComparison.Ordinal);
        Assert.Contains("E=set", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinesStreamToTheCallbackAndAreStillCaptured()
    {
        var lines = new List<string>();
        var request = OperatingSystem.IsWindows()
            ? new HostProcessRequest("cmd.exe", ["/d", "/c", "echo one& echo two"])
            : new HostProcessRequest("/bin/sh", ["-c", "echo one; echo two"]);

        var result = await HostProcess.RunAsync(request with { OnOutputLine = line => lines.Add(line.Trim()) }, TestContext.Current.CancellationToken);

        Assert.Equal(["one", "two"], lines);
        Assert.Contains("two", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BareLauncherCommandOnPathResolvesAbsoluteLocationWhenWorkingDirectoryDiffers()
    {
        var root = Path.Combine(Path.GetTempPath(), "hostproc-loc-" + Guid.NewGuid().ToString("N"));
        var sdkBin = Path.Combine(root, "sdk", "bin");
        var sdkInternal = Path.Combine(root, "sdk", "internal");
        var workDir = Path.Combine(root, "ui-project");
        Directory.CreateDirectory(sdkBin);
        Directory.CreateDirectory(sdkInternal);
        Directory.CreateDirectory(workDir);

        var baseEnvironment = SnapshotProcessEnvironment();
        var previousPath = baseEnvironment.TryGetValue("PATH", out var existingPath) ? existingPath : string.Empty;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(sdkInternal, "version.txt"), "sdk-ok-0.6.0", TestContext.Current.CancellationToken);
            if (OperatingSystem.IsWindows())
            {
                // Mirrors flutter.bat: uses %~dp0..\internal relative to the batch file's own directory.
                var batPath = Path.Combine(sdkBin, "fakeflutter.bat");
                await File.WriteAllTextAsync(
                    batPath,
                    "@echo off\r\ntype \"%~dp0..\\internal\\version.txt\"\r\n",
                    TestContext.Current.CancellationToken);
            }
            else
            {
                var shPath = Path.Combine(sdkBin, "fakeflutter");
                await File.WriteAllTextAsync(
                    shPath,
                    "#!/bin/sh\nDIR=\"$(CDPATH= cd -- \"$(dirname -- \"$0\")\" && pwd)\"\ncat \"$DIR/../internal/version.txt\"\n",
                    TestContext.Current.CancellationToken);
                File.SetUnixFileMode(shPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            baseEnvironment["PATH"] = string.IsNullOrEmpty(previousPath)
                ? sdkBin
                : sdkBin + Path.PathSeparator + previousPath;

            var result = await HostProcess.RunCheckedAsync(new HostProcessRequest("fakeflutter", ["--version"])
            {
                WorkingDirectory = workDir,
                InheritConsole = true,
                BaseEnvironment = baseEnvironment,
            }, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("sdk-ok-0.6.0", result.Output, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public async Task RunCheckedAsyncIncludesCapturedErrorTailEvenWhenInheritConsoleIsTrue()
    {
        var request = OperatingSystem.IsWindows()
            ? new HostProcessRequest("cmd.exe", ["/d", "/c", "echo fatal-cmake-diagnostic 1>&2 & exit /b 7"])
            : new HostProcessRequest("/bin/sh", ["-c", "echo fatal-cmake-diagnostic 1>&2; exit 7"]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HostProcess.RunCheckedAsync(request with { InheritConsole = true }, TestContext.Current.CancellationToken));

        Assert.Contains("exit code 7", ex.Message, StringComparison.Ordinal);
        Assert.Contains("fatal-cmake-diagnostic", ex.Message, StringComparison.Ordinal);
    }

    // The child starts a grandchild that sleeps for two minutes and reports its pid on standard output.
    private static HostProcessRequest SpawnSleepingGrandchild(TaskCompletionSource<int> spawned)
        => (OperatingSystem.IsWindows()
            ? new HostProcessRequest("powershell",
            [
                "-NoProfile", "-NonInteractive", "-Command",
                "$p = Start-Process powershell -ArgumentList '-NoProfile','-Command','Start-Sleep 120' -WindowStyle Hidden -PassThru; [Console]::Out.WriteLine($p.Id); [Console]::Out.Flush(); Start-Sleep 120",
            ])
            : new HostProcessRequest("/bin/sh", ["-c", "sleep 120 & echo $!; wait"]))
            with
        {
            OnOutputLine = line =>
            {
                if (int.TryParse(line.Trim(), out var pid)) { spawned.TrySetResult(pid); }
            },
        };

    private static async Task<Process> GrandchildAsync(TaskCompletionSource<int> spawned, Task run)
    {
        var first = await Task.WhenAny(spawned.Task, run).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.True(first == spawned.Task, "the child ended before it reported its grandchild");
        return Process.GetProcessById(await spawned.Task);
    }

    private static Dictionary<string, string> SnapshotProcessEnvironment()
    {
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                snapshot[key] = value;
            }
        }

        return snapshot;
    }

    private static async Task AssertExitsAsync(Process grandchild)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        await grandchild.WaitForExitAsync(deadline.Token);
        Assert.True(grandchild.HasExited, $"grandchild {grandchild.Id} outlived the stopped run");
    }
}
