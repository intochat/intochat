using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DigitalBrain.Log;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Logging;

namespace IntoChat.OS.Modules.AI.Testing;

internal static class TestProcessRunner
{
    private static readonly string[] StripEnvironmentVariables =
    [
        "MSBuildSDKsPath",
        "MSBUILD_EXE_PATH",
        "MSBuildExtensionsPath",
        "DOTNET_HOST_PATH",
        "TESTINGPLATFORM_DOTNETTEST_EXECUTIONID"
    ];

    public static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.EnumerateFiles(dir.FullName, "*.slnx").Any())
            {
                return dir.FullName;
            }
        }
        return Directory.GetCurrentDirectory();
    }

    public static string? FindExecutable(string repoRoot, string suiteName, string? configuration)
    {
        var name = suiteName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || suiteName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || suiteName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(suiteName)
            : Path.GetFileName(suiteName);
        string[] configs = configuration is not null
            ? [configuration, configuration.ToLowerInvariant(), configuration.ToUpperInvariant()]
            : ["debug", "Debug", "release", "Release"];

        foreach (var cfg in configs)
        {
            var binaryName = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
            var exePath = Path.Combine(repoRoot, "artifacts", "bin", name, cfg, binaryName);
            if (File.Exists(exePath))
            {
                return exePath;
            }
        }
        return null;
    }

    internal static Func<TestExecutionRequest, CancellationToken, Task<TestExecutionResult>>? OverrideExecutor { get; set; }

    public static async Task<TestExecutionResult> ExecuteAsync(TestExecutionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (OverrideExecutor is not null)
        {
            return await OverrideExecutor(request, cancellationToken);
        }

        var repoRoot = FindRepositoryRoot();
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-tests-{Guid.NewGuid():N}");

        var exePath = FindExecutable(repoRoot, request.SuiteName, request.Configuration);
        var args = new List<string>();
        string fileName;
        if (exePath is not null)
        {
            fileName = exePath;
        }
        else
        {
            fileName = "dotnet";
            var target = request.SuiteName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ? request.SuiteName
                : $"{request.SuiteName}.csproj";
            args.AddRange(["test", target, "-c", request.Configuration ?? "Release", "--no-build"]);
        }
        if (!string.IsNullOrWhiteSpace(request.Filter))
        {
            args.AddRange(["--filter", request.Filter]);
        }
        args.AddRange(["--report-xunit-trx", "--results-directory", tempDir, "--no-ansi"]);

        var timeoutSeconds = request.TimeoutSeconds > 0 ? request.TimeoutSeconds : 120;
        var watch = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(tempDir);
            var process = await HostProcess.RunAsync(new HostProcessRequest(fileName, args)
            {
                WorkingDirectory = repoRoot,
                Timeout = TimeSpan.FromSeconds(timeoutSeconds),
                RemoveVariables = StripEnvironmentVariables,
                Environment = new Dictionary<string, string>
                {
                    ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
                    ["MSBUILDDISABLENODEREUSE"] = "1",
                    ["DOTNET_NOLOGO"] = "1",
                    ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
                },
            }, cancellationToken).ConfigureAwait(false);
            watch.Stop();

            var trxFiles = Directory.GetFiles(tempDir, "*.trx");
            if (trxFiles.Length > 0)
            {
                return TrxReportParser.Parse(trxFiles[0], watch.ElapsedMilliseconds);
            }

            return new TestExecutionResult(
                Success: process.ExitCode == 0,
                Total: 0,
                Passed: 0,
                Failed: process.ExitCode == 0 ? 0 : 1,
                Skipped: 0,
                DurationMs: watch.ElapsedMilliseconds,
                Summary: $"Process exited with code {process.ExitCode} without producing a TRX report.",
                Failures: process.ExitCode == 0 ? [] : [new TestFailureDetail(request.SuiteName, $"ExitCode {process.ExitCode}:\n{process.Error}\n{process.Output}")]);
        }
        catch (Exception stopped) when (stopped is OperationCanceledException or TimeoutException)
        {
            watch.Stop();
            OsConsoleLog.For(typeof(TestProcessRunner)).LogSwallowed(stopped, "Test runner process tree terminated on cancellation or timeout");
            return new TestExecutionResult(
                Success: false,
                Total: 0,
                Passed: 0,
                Failed: 1,
                Skipped: 0,
                DurationMs: watch.ElapsedMilliseconds,
                Summary: $"Test execution timed out or was cancelled after {timeoutSeconds}s.",
                Failures: [new TestFailureDetail(request.SuiteName, "Test execution was cancelled or exceeded timeout.")]);
        }
        catch (System.ComponentModel.Win32Exception notStarted)
        {
            return new TestExecutionResult(
                Success: false,
                Total: 0,
                Passed: 0,
                Failed: 1,
                Skipped: 0,
                DurationMs: 0,
                Summary: "Failed to start test runner process.",
                Failures: [new TestFailureDetail(request.SuiteName, notStarted.Message)]);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch (Exception cleanupError)
            {
                OsConsoleLog.For(typeof(TestProcessRunner)).LogSwallowed(cleanupError, "Temp directory cleanup");
            }
        }
    }
}
