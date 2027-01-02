using System.Diagnostics;
using System.Text.RegularExpressions;

namespace IntoChat.Architecture.Tests.Unit;

// Runs the shell of the release gate with recorded check runs in place of GitHub.
public sealed partial class ReleaseGateFacts : IDisposable
{
    private const string Commit = "7351754f71b1277faa0fb770b534f68e0dc79171";
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("intochat-release-gate-");

    [GeneratedRegex(@"^      run: \|\n(?<script>(?:(?:        .*)?\n)+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex RunBlockRegex();

    [Fact]
    public async Task SuccessThenFailure_IsRefused()
    {
        var gate = await RunGateAsync(Changes(1), Ci(2, "completed", "success"), Changes(3), Ci(4, "completed", "failure"));

        Assert.Equal(1, gate.ExitCode);
        Assert.Contains("4 ci failure", gate.Output, StringComparison.Ordinal);
        Assert.Empty(gate.Outputs);
    }

    [Fact]
    public async Task FailureThenSuccess_Passes()
    {
        var gate = await RunGateAsync(Changes(1), Ci(2, "completed", "failure"), Changes(3), Ci(4, "completed", "success"));

        Assert.True(gate.ExitCode == 0, gate.Output);
        Assert.Equal(["version=0.47.0", "tag=", $"commit={Commit}"], gate.Outputs);
    }

    [Fact]
    public async Task ARunOfAnotherName_DoesNotCount()
    {
        var gate = await RunGateAsync(Ci(2, "completed", "success"), CheckRun(9, "nightly / ci", "completed", "failure"));

        Assert.True(gate.ExitCode == 0, gate.Output);
    }

    [Fact]
    public async Task NoCiRun_IsRefused()
    {
        var gate = await RunGateAsync(CheckRun(1, "lint-workflows", "completed", "success"));

        Assert.Equal(1, gate.ExitCode);
        Assert.Contains("no ci run", gate.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("in_progress")]
    public async Task OnlyAPendingRun_IsRefused(string status)
    {
        var gate = await RunGateAsync(Changes(1), Ci(2, status, null));

        Assert.Equal(1, gate.ExitCode);
        Assert.Contains($"2 ci {status}", gate.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APendingRunAfterASuccess_IsRefused()
    {
        var gate = await RunGateAsync(Ci(2, "completed", "success"), Ci(4, "queued", null));

        Assert.Equal(1, gate.ExitCode);
        Assert.Contains("4 ci queued", gate.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANewerRunThatHasNotReachedItsCiJob_IsRefused()
    {
        var gate = await RunGateAsync(Changes(1), Ci(2, "completed", "success"), Changes(3));

        Assert.Equal(1, gate.ExitCode);
        Assert.Contains("3 changes under way", gate.Output, StringComparison.Ordinal);
    }

    public void Dispose() => _temp.Delete(recursive: true);

    private static string Changes(int order) => CheckRun(order, "changes", "completed", "success");

    private static string Ci(int order, string status, string? conclusion) => CheckRun(order, "ci", status, conclusion);

    // The fields of a check run as GitHub returned them for v0.47.0.
    private static string CheckRun(int id, string name, string status, string? conclusion)
        => $$"""
            {"id":{{id}},"name":"{{name}}","head_sha":"{{Commit}}","status":"{{status}}",
             "conclusion":{{(conclusion is null ? "null" : $"\"{conclusion}\"")}},"started_at":"2026-12-30T09:55:35Z",
             "completed_at":{{(conclusion is null ? "null" : "\"2026-12-30T09:55:38Z\"")}},"check_suite":{"id":142589602760} }
            """;

    // Every check run gets a page of its own, newest first, because gh applies the filter page by page.
    private async Task<(int ExitCode, string Output, string[] Outputs)> RunGateAsync(params string[] checkRuns)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The release gate is a bash script for a Linux runner.");
        Assert.SkipUnless(IsOnPath("jq"), "jq is not installed.");

        var ct = TestContext.Current.CancellationToken;
        foreach (var (index, checkRun) in checkRuns.Reverse().Index())
        {
            await File.WriteAllTextAsync(Path.Combine(_temp.FullName, $"page-{index}.json"), $$"""{"total_count":{{checkRuns.Length}},"check_runs":[{{checkRun}}]}""", ct);
        }

        await WriteCommandAsync("gh", """for last; do :; done; for page in "$PAGES"/page-*.json; do jq -r "$last" "$page"; done""", ct);
        await WriteCommandAsync("git", $"case \"$1\" in rev-parse) echo {Commit} ;; describe) echo v0.47.0 ;; esac", ct);

        var action = await File.ReadAllTextAsync(Path.Combine(ArchitectureSourceScanner.FindRepoRoot(), ".github", "actions", "release-gate", "action.yaml"), ct);
        var script = Assert.Single(RunBlockRegex().Matches(action.ReplaceLineEndings("\n"))).Groups["script"].Value;
        var scriptPath = Path.Combine(_temp.FullName, "gate.sh");
        await File.WriteAllTextAsync(scriptPath, script, ct);
        var outputPath = Path.Combine(_temp.FullName, "output");
        await File.WriteAllTextAsync(outputPath, string.Empty, ct);

        using var bash = Process.Start(new ProcessStartInfo("bash", [scriptPath])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment =
            {
                ["PATH"] = $"{_temp.FullName}:{Environment.GetEnvironmentVariable("PATH")}",
                ["PAGES"] = _temp.FullName,
                ["EVENT_NAME"] = "workflow_dispatch",
                ["RELEASE_TAG"] = string.Empty,
                ["REPO"] = "intochat/intochat",
                ["GITHUB_OUTPUT"] = outputPath,
            },
        })!;
        var stdout = bash.StandardOutput.ReadToEndAsync(ct);
        var stderr = bash.StandardError.ReadToEndAsync(ct);
        await bash.WaitForExitAsync(ct);
        return (bash.ExitCode, await stdout + await stderr, await File.ReadAllLinesAsync(outputPath, ct));
    }

    private async Task WriteCommandAsync(string name, string body, CancellationToken ct)
    {
        var path = Path.Combine(_temp.FullName, name);
        await File.WriteAllTextAsync(path, $"#!/bin/sh\n{body}\n", ct);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static bool IsOnPath(string command)
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => File.Exists(Path.Combine(directory, command)));
}
