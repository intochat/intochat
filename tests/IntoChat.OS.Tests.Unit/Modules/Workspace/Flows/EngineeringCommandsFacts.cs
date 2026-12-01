using System.Diagnostics;
using System.Security;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

// Coders, builds and tests start through the Host confinement seam: a coder reaches the internet, a build reaches
// nothing, both write only to the worktree and a scratch home, and a timeout or a cancel ends the command.
public sealed class EngineeringCommandsFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _tree = Path.Combine(Path.GetTempPath(), "intochat-eng-cmd-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "intochat-eng-scratch-" + Guid.NewGuid().ToString("N")[..8]);

    public EngineeringCommandsFacts()
    {
        Directory.CreateDirectory(Path.Combine(_tree, "ui"));
        Directory.CreateDirectory(_scratch);
    }

    public void Dispose()
    {
        foreach (var directory in new[] { _tree, _scratch })
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void ACoderReachesThePublicInternetAndABuildReachesNoNetwork()
    {
        var coder = Spec(EngineeringCommandKind.Coder, "claude", ["-p", "goal"]);
        var build = Spec(EngineeringCommandKind.Build, "dotnet", ["build"]);

        Assert.Equal(NetworkPolicy.PublicInternetOnly, coder.Network);
        Assert.Equal(NetworkPolicy.None, build.Network);
        Assert.False(coder.PreferAppContainer);
        Assert.StartsWith("eng-coder-", coder.SandboxId, StringComparison.Ordinal);
        Assert.StartsWith("eng-build-", build.SandboxId, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWorktreeAndTheScratchHomeAreTheWritableTreesAndTheWorkingDirectoryStaysInside()
    {
        var root = Path.GetFullPath(_tree);
        var build = Spec(EngineeringCommandKind.Build, "flutter", ["analyze"], workingDirectory: Path.Combine(_tree, "ui"));

        Assert.Equal(Path.Combine(root, "ui"), build.WorkingDirectory);
        Assert.Contains(root, build.ReadWritePaths);
        Assert.Contains(_scratch, build.ReadWritePaths);
        Assert.Equal(root, Spec(EngineeringCommandKind.Build, "dotnet", []).WorkingDirectory);
    }

    [Fact]
    public void AWorkingDirectoryOrAnArgumentOutsideTheWorktreeAndAPathAsExecutableAreRefused()
    {
        var outside = Path.Combine(Path.GetTempPath(), "elsewhere-" + Guid.NewGuid().ToString("N")[..6]);

        Assert.Throws<SecurityException>(() => Spec(EngineeringCommandKind.Build, "dotnet", ["build"], workingDirectory: outside));
        Assert.Throws<SecurityException>(() => Spec(EngineeringCommandKind.Build, "dotnet", ["build", Path.Combine(outside, "a.csproj")]));
        Assert.Throws<SecurityException>(() => Spec(EngineeringCommandKind.Build, "dotnet", ["build", Path.Combine(_tree, "..", "a.csproj")]));
        Assert.Throws<SecurityException>(() => Spec(EngineeringCommandKind.Coder, "../claude", []));
        Assert.Throws<SecurityException>(() => EngineeringCommands.ResolveExecutable("C:\\tools\\claude.exe"));
        Assert.Throws<DirectoryNotFoundException>(() => EngineeringCommands.BuildSpec(
            new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", [], outside), _scratch, "dotnet"));

        var inside = Spec(EngineeringCommandKind.Build, "dotnet", ["build", Path.Combine(_tree, "a.csproj"), "--results-directory", "-x"]);
        Assert.Contains(Path.Combine(_tree, "a.csproj"), inside.Arguments);
    }

    [Fact]
    public void ABuildGetsAScratchHomeAndTheHostPackageCacheAndNoHostVariableBeyondItsOwnList()
    {
        var build = Spec(EngineeringCommandKind.Build, "dotnet", ["build"]);
        var env = build.CleanEnvironment;

        Assert.Equal(_scratch, env["HOME"]);
        Assert.Equal(_scratch, env["USERPROFILE"]);
        Assert.Equal("0", env["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("1", env["MSBUILDDISABLENODEREUSE"]);
        Assert.Contains(env["NUGET_PACKAGES"], build.ReadWritePaths);
        // Beyond the named few, every variable is an SDK switch ("1"/"0") or points at the scratch home.
        string[] named = ["PATH", "HOME", "USERPROFILE", "NUGET_PACKAGES"];
        Assert.All(env, pair => Assert.True(named.Contains(pair.Key) || pair.Value is "0" or "1" or "never" || pair.Value == _scratch, pair.Key));
        Assert.All(env.Keys, static key => Assert.False(ChildEnvironmentPolicy.IsBlockedSecretVariableName(key), key));
    }

    [Fact]
    public void NoCommandLetsTheDotnetFirstRunTouchTheUsersPathOrCertificates()
    {
        foreach (var kind in new[] { EngineeringCommandKind.Coder, EngineeringCommandKind.Build })
        {
            var env = Spec(kind, "dotnet", ["build"]).CleanEnvironment;

            Assert.Equal(_scratch, env["DOTNET_CLI_HOME"]);
            Assert.Equal("0", env["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"]);
            Assert.Equal("0", env["DOTNET_GENERATE_ASPNET_CERTIFICATE"]);
        }
    }

    [Fact]
    public void ACoderKeepsTheUsersHomeForItsSignInAndBuildsGetMoreRoomThanTheSpecDefault()
    {
        var coder = Spec(EngineeringCommandKind.Coder, "claude", ["-p", "goal"]);
        var build = Spec(EngineeringCommandKind.Build, "dotnet", ["build"]);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal(home, coder.CleanEnvironment["HOME"]);
        Assert.DoesNotContain("NUGET_PACKAGES", coder.CleanEnvironment.Keys);
        Assert.Equal(EngineeringCommands.CoderTimeout, coder.Timeout);
        Assert.Equal(EngineeringCommands.BuildTimeout, build.Timeout);
        Assert.Equal(EngineeringCommands.CoderMaxProcesses, coder.MaxProcesses);
        Assert.Equal(EngineeringCommands.BuildMaxProcesses, build.MaxProcesses);
        Assert.Equal(EngineeringCommands.BuildMaxMemoryBytes, build.MaxMemoryBytes);
        Assert.Equal(
            TimeSpan.FromSeconds(7),
            EngineeringCommands.BuildSpec(
                new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", [], _tree, Timeout: TimeSpan.FromSeconds(7)),
                _scratch,
                "dotnet").Timeout);
    }

    [Fact]
    public async Task ATimedOutCommandFailsWithMinusOneAndSaysSo()
    {
        var runner = new ScriptedConfinedRunner((_, _) => Task.FromResult(ScriptedConfinedRunner.Result(exitCode: 0, standardError: "partial", timedOut: true)));

        var result = await new EngineeringCommands(runner).RunAsync(
            new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", ["build"], _tree, Timeout: TimeSpan.FromSeconds(2)),
            Ct);

        Assert.False(result.Succeeded);
        Assert.True(result.TimedOut);
        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("partial", result.StdErr, StringComparison.Ordinal);
        Assert.Contains("timed out after 2s", result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelledCommandThrowsAndLeavesNoScratchHomeBehind()
    {
        var runner = new ScriptedConfinedRunner(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return ScriptedConfinedRunner.Result();
        });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new EngineeringCommands(runner).RunAsync(
            new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", ["build"], _tree),
            cts.Token));

        var scratch = Assert.Single(runner.Specs).CleanEnvironment["HOME"];
        Assert.False(Directory.Exists(scratch));
    }

    [Fact]
    public async Task EveryCommandLeavesAnEngineerCommandSpanWithItsConfinementNetworkAndExit()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == EngineerTelemetry.SourceName,
            Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (spans)
                {
                    spans.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        var runner = new ScriptedConfinedRunner(exitCode: 3);

        var result = await new EngineeringCommands(runner).RunAsync(
            new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", ["test"], _tree),
            Ct);

        Assert.Equal(3, result.ExitCode);
        var span = Assert.Single(spans, static s => s.OperationName == "engineer.command"
            && s.GetTagItem("engineer.command.sandbox_id") is string id
            && id.StartsWith("eng-build-", StringComparison.Ordinal));
        Assert.Equal("Build", span.GetTagItem("engineer.command.kind"));
        Assert.Equal("None", span.GetTagItem("engineer.command.network"));
        Assert.Equal("JobObject", span.GetTagItem("engineer.command.confinement"));
        Assert.Equal(3, span.GetTagItem("engineer.command.exit_code"));
        Assert.Equal(ActivityStatusCode.Error, span.Status);
    }

    [Fact]
    public async Task ARealBuildToolRunsUnderThePlatformConfinement()
    {
        var result = await new EngineeringCommands(ConfinedProcessRunners.ForCurrentPlatform()).RunAsync(
            new EngineeringCommand(EngineeringCommandKind.Build, "dotnet", ["--version"], _tree, Timeout: TimeSpan.FromSeconds(60)),
            Ct);

        Assert.True(result.Succeeded, $"exit {result.ExitCode}: {result.StdErr}");
        Assert.Matches(@"^\d+\.\d+", result.StdOut.Trim());
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(ConfinementMode.JobObject, result.Confinement);
        }
    }

    private ConfinementSpec Spec(EngineeringCommandKind kind, string executable, string[] arguments, string? workingDirectory = null)
        => EngineeringCommands.BuildSpec(
            new EngineeringCommand(kind, executable, arguments, _tree, workingDirectory),
            _scratch,
            EngineeringCommands.ResolveExecutable(executable));
}
