using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Unit.Sandbox;

public sealed class ConfinedProcessAndUnitHostFacts
{
    [Fact]
    public void PosixBuildersEnforceCleanEnvironmentGitReadOnlyGuardAndNetworkConfinement()
    {
        var spec = new ConfinementSpec(
            SandboxId: "sbx-posix-1",
            ExecutablePath: "/usr/bin/git",
            Arguments: ["status"],
            WorkingDirectory: "/work/wt1",
            ReadOnlyPaths: ["/opt/sdk"],
            ReadWritePaths: ["/work/wt1"],
            CleanEnvironment: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ALLOWED_FLAG"] = "yes",
                ["OPENAI_API_KEY"] = "must-not-pass",
                ["GH_TOKEN"] = "must-not-pass",
            },
            Network: NetworkPolicy.None);

        var bwrapArgs = PosixSandboxCommandBuilder.BuildBubblewrapArguments(spec);
        Assert.Contains("--unshare-net", bwrapArgs);
        Assert.Contains("--clearenv", bwrapArgs);
        Assert.Contains("/work/wt1/.git", bwrapArgs);
        Assert.Contains("ALLOWED_FLAG", bwrapArgs);
        Assert.DoesNotContain("OPENAI_API_KEY", bwrapArgs);
        Assert.DoesNotContain("GH_TOKEN", bwrapArgs);

        var seatbelt = PosixSandboxCommandBuilder.BuildSeatbeltProfile(spec, "/tmp/sbx");
        Assert.Contains("(deny default)", seatbelt, StringComparison.Ordinal);
        Assert.Contains("(deny network*)", seatbelt, StringComparison.Ordinal);
        Assert.Contains("(deny file-write* (subpath \"/work/wt1/.git\"))", seatbelt, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAppContainerChildGetsTheConfinedDotnetSwitches()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("AppContainer isolation requires Windows."); return; }
        var spec = new ConfinementSpec(
            SandboxId: "sbx-appcontainer-dotnet",
            ExecutablePath: "dotnet",
            Arguments: ["build"],
            WorkingDirectory: Path.GetTempPath(),
            ReadOnlyPaths: [],
            ReadWritePaths: [],
            CleanEnvironment: new Dictionary<string, string>(StringComparer.Ordinal),
            Network: NetworkPolicy.None);

        var env = WindowsAppContainerRunner.BuildCleanEnvironmentDictionary(spec, Path.GetTempPath());

        Assert.All(ConfinedDotnetEnvironment.Variables, pair => Assert.Equal(pair.Value, env[pair.Key]));
    }

    [Fact]
    public async Task ConfinedProcessRunnerStripsHostSecretsAndExecutesCleanlyWithZeroWindows()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("AppContainer isolation requires Windows."); return; }

        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-confined-env-");
        var secretVarName = "UNIT_TEST_MASTER_SECRET";
        Environment.SetEnvironmentVariable(secretVarName, "super-secret-do-not-inherit");

        try
        {
            var cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            var runner = new WindowsAppContainerRunner();
            var spec = new ConfinementSpec(
                SandboxId: "sbx-clean-env",
                ExecutablePath: cmdExe,
                Arguments: ["/d", "/c", $"echo ALLOWED=%SAFE_GREETING% SECRET=%{secretVarName}%"],
                WorkingDirectory: tempDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["SAFE_GREETING"] = "hello-sandbox",
                    ["LEAKED_API_KEY"] = "blocked-value",
                },
                Timeout: TimeSpan.FromSeconds(10));

            var result = await runner.RunAsync(spec, ct);

            Assert.False(result.TimedOut);
            Assert.Equal(0, result.ExitCode);
            Assert.Contains("ALLOWED=hello-sandbox", result.StandardOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("super-secret-do-not-inherit", result.StandardOutput, StringComparison.Ordinal);
            Assert.DoesNotContain("blocked-value", result.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(secretVarName, null);
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ConfinedProcessRunnerJobObjectKillsInfiniteLoopChildAtTimeoutWithZeroLingeringProcesses()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Job object timeout enforcement requires Windows."); return; }

        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-confined-timeout-");
        try
        {
            var powershellExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");

            var pidFile = Path.Combine(tempDir.FullName, "child.pid");
            var script = $"[System.IO.File]::WriteAllText('{pidFile.Replace("'", "''", StringComparison.Ordinal)}', $PID.ToString()); while ($true) {{ Start-Sleep -Milliseconds 50 }}";

            var runner = new WindowsAppContainerRunner();
            var spec = new ConfinementSpec(
                SandboxId: "sbx-infinite-loop",
                ExecutablePath: powershellExe,
                Arguments: ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
                WorkingDirectory: tempDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(),
                Timeout: TimeSpan.FromMilliseconds(750));

            var result = await runner.RunAsync(spec, ct);

            Assert.True(result.TimedOut);
            Assert.Equal(-1, result.ExitCode);

            if (File.Exists(pidFile) && int.TryParse(File.ReadAllText(pidFile).Trim(), out var childPid))
            {
                AssertProcessExited(childPid);
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static void AssertProcessExited(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            Assert.True(proc.HasExited || proc.WaitForExit(2_000), $"Process {pid} was still alive after confinement kill.");
        }
        catch (ArgumentException)
        {
        }
    }

    [Fact]
    public async Task HttpSandboxRuntimeBridgeWithoutUrlExecutesOutOfProcessInLocalConfinedSandbox()
    {
        var ct = TestContext.Current.CancellationToken;
        var publishedSignals = new List<SandboxSignalRequest>();

        var callbackBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ContentRootPath = Path.GetTempPath(),
        });
        callbackBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        callbackBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var callbackApp = callbackBuilder.Build();
        callbackApp.MapPost("/edge/sandbox/signals", (SandboxSignalRequest req) =>
        {
            lock (publishedSignals)
            {
                publishedSignals.Add(req);
            }
            return Results.Ok(new { forwarded = true, signal = req.SignalName });
        });
        await callbackApp.StartAsync(ct);
        var callbackUrl = callbackApp.Urls.First();

        const string scriptCode = """
            await foreach (var ev in Brain.On<ProbeRequest>(ct: ct))
            {
                await Brain.Publish(new ProbePid(Environment.ProcessId, ev.Signal.Delta), ct);
            }

            [Signal("probe.request")]
            public sealed record ProbeRequest(int Delta) : Signal;

            [Signal("probe.pid")]
            public sealed record ProbePid(int Pid, int Delta) : Signal;
            """;

        var compiled = new AppPackageCompiler().CompileBehaviorScript("probe-outofproc", scriptCode);
        Assert.True(compiled.Succeeded, string.Join("\n", compiled.Errors));

        var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .BuildServiceProvider();
        var options = Options.Create(new SandboxOptions
        {
            Url = string.Empty,
            KernelCallbackUrl = callbackUrl,
            TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
        });
        var bridge = new HttpSandboxRuntimeBridge(
            services.GetRequiredService<IHttpClientFactory>(),
            options,
            new AppTokenService(options),
            services,
            services.GetRequiredService<ILogger<HttpSandboxRuntimeBridge>>());

        try
        {
            var deploy = await bridge.DeployBehaviorAsync(
                new DigitalBrain.BrainId("brain-probe"),
                "probe-outofproc",
                compiled.Capabilities.Sha256,
                compiled.AssemblyBytes,
                compiled.Capabilities.ScopedContracts,
                compiled.Capabilities.SubscribedSignals,
                ct);

            Assert.True(deploy.Succeeded, deploy.Error);
            var dispatch = await bridge.DispatchBehaviorSignalAsync(
                "brain-probe",
                "probe-outofproc",
                "probe.request",
                "{\"delta\":2}",
                ct);
            Assert.True(dispatch.Handled, dispatch.Error);
            Assert.Null(dispatch.Error);

            SandboxSignalRequest emitted;
            lock (publishedSignals)
            {
                emitted = Assert.Single(publishedSignals, s => s.SignalName == "probe.pid");
            }

            using var doc = JsonDocument.Parse(emitted.PayloadJson);
            var childPid = doc.RootElement.GetProperty("pid").GetInt32();
            var delta = doc.RootElement.GetProperty("delta").GetInt32();
            Assert.True(childPid > 0);
            Assert.NotEqual(Environment.ProcessId, childPid);
            Assert.Equal(2, delta);

            await bridge.UnloadBehaviorAsync("brain-probe", "probe-outofproc", ct);
        }
        finally
        {
            await bridge.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    [Fact]
    public void LocalSandboxConfinementSpecEnforcesLimitsSanitizedEnvAndSeparatedLaunchCommand()
    {
        var tempAssemblyDir = Directory.CreateTempSubdirectory("intochat-local-spec-");
        var tempWorkDir = Directory.CreateTempSubdirectory("intochat-local-work-");
        try
        {
            var fakeAssembly = Path.Combine(tempAssemblyDir.FullName, "IntoChat.OS.Sandbox.dll");
            File.WriteAllText(fakeAssembly, string.Empty);

            // 1. Windows mode: dynamic loopback --urls http://127.0.0.1:0 + NetworkPolicy.LoopbackOnly
            var winLaunchCommand = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(fakeAssembly, tempAssemblyDir.FullName, isWindows: true);
            Assert.False(string.IsNullOrWhiteSpace(winLaunchCommand.FileName));
            Assert.Contains("--urls", winLaunchCommand.Arguments);
            Assert.Contains("http://127.0.0.1:0", winLaunchCommand.Arguments);
            Assert.Contains("--contracts-dir", winLaunchCommand.Arguments);
            Assert.Contains(fakeAssembly, winLaunchCommand.Arguments);

            var winSpec = HttpSandboxRuntimeBridge.BuildLocalConfinementSpec(
                winLaunchCommand,
                fakeAssembly,
                tempAssemblyDir.FullName,
                tempWorkDir.FullName,
                enrollKey: "test-enroll-key",
                kernelCallbackUrl: "http://127.0.0.1:5000",
                sandboxId: "local-spec-win",
                isWindows: true);

            Assert.Equal("local-spec-win", winSpec.SandboxId);
            Assert.Equal(winLaunchCommand.FileName, winSpec.ExecutablePath);
            Assert.Equal(winLaunchCommand.Arguments, winSpec.Arguments);
            Assert.Equal(tempWorkDir.FullName, winSpec.WorkingDirectory);
            Assert.Contains(tempAssemblyDir.FullName, winSpec.ReadOnlyPaths);
            Assert.Empty(winSpec.ReadWritePaths);
            Assert.Equal(NetworkPolicy.LoopbackOnly, winSpec.Network);
            Assert.Equal(1024L * 1024 * 1024, winSpec.MaxMemoryBytes);
            Assert.Equal(16, winSpec.MaxProcesses);
            Assert.Equal("0", winSpec.CleanEnvironment["SPIKE_WINDOWS"]);
            Assert.Equal("test-enroll-key", winSpec.CleanEnvironment["SANDBOX_ENROLL_KEY"]);
            Assert.Equal("http://127.0.0.1:0", winSpec.CleanEnvironment["ASPNETCORE_URLS"]);
            Assert.Equal("http://127.0.0.1:5000", winSpec.CleanEnvironment["SANDBOX_KERNEL_URL"]);

            // 2. Linux / POSIX mode: zero TCP (SANDBOX_UNIX_SOCKET + SANDBOX_KERNEL_UDS + NetworkPolicy.None -> bwrap --unshare-net)
            var posixLaunchCommand = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(fakeAssembly, tempAssemblyDir.FullName, isWindows: false);
            Assert.DoesNotContain("--urls", posixLaunchCommand.Arguments);
            Assert.DoesNotContain("http://127.0.0.1:0", posixLaunchCommand.Arguments);
            Assert.Contains("--contracts-dir", posixLaunchCommand.Arguments);

            var edgeUds = IntoChat.OS.Host.Http.UnixSocketReadinessProbe.ToUnixUri(Path.Combine(tempWorkDir.FullName, "edge-dir", "edge.sock"));
            var posixSpec = HttpSandboxRuntimeBridge.BuildLocalConfinementSpec(
                posixLaunchCommand,
                fakeAssembly,
                tempAssemblyDir.FullName,
                tempWorkDir.FullName,
                enrollKey: "test-enroll-key",
                kernelCallbackUrl: edgeUds,
                sandboxId: "local-spec-posix",
                isWindows: false);

            Assert.Equal(NetworkPolicy.None, posixSpec.Network);
            Assert.False(posixSpec.CleanEnvironment.ContainsKey("ASPNETCORE_URLS"));
            Assert.True(posixSpec.CleanEnvironment.TryGetValue("SANDBOX_UNIX_SOCKET", out var workerSockPath));
            Assert.EndsWith("worker.sock", workerSockPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(posixSpec.CleanEnvironment.TryGetValue("SANDBOX_KERNEL_UDS", out var kernelSockPath));
            Assert.EndsWith("edge.sock", kernelSockPath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(Path.GetDirectoryName(workerSockPath)!, posixSpec.ReadWritePaths);
            Assert.Contains(Path.GetDirectoryName(kernelSockPath)!, posixSpec.ReadWritePaths);
        }
        finally
        {
            tempAssemblyDir.Delete(recursive: true);
            tempWorkDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task HttpSandboxRuntimeBridgeResolvesPlatformConfinedProcessRunner()
    {
        await using var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .BuildServiceProvider();
        var options = Options.Create(new SandboxOptions
        {
            Url = string.Empty,
            TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
        });

        await using var bridge = new HttpSandboxRuntimeBridge(
            services.GetRequiredService<IHttpClientFactory>(),
            options,
            new AppTokenService(options),
            services,
            services.GetRequiredService<ILogger<HttpSandboxRuntimeBridge>>());

        var runner = bridge.ResolveConfinedProcessRunner();
        if (OperatingSystem.IsWindows())
        {
            Assert.IsType<WindowsAppContainerRunner>(runner);
        }
        else
        {
            Assert.IsType<PosixConfinedProcessRunner>(runner);
        }
    }

    [Fact]
    public void ChildEnvironmentPolicyBlocksServiceAssertionAndCustodySecrets()
    {
        Assert.True(ChildEnvironmentPolicy.IsBlockedSecretVariableName("INTOCHATOS_MASTER_KEY"));
        Assert.True(ChildEnvironmentPolicy.IsBlockedSecretVariableName("INTOCHAT_PRESENCE_TOKEN"));
        Assert.True(ChildEnvironmentPolicy.IsBlockedSecretVariableName("INTOCHAT_SERVICE_ASSERTION_SIGNING_KEY"));
        Assert.True(ChildEnvironmentPolicy.IsBlockedSecretVariableName("SERVICE_ASSERTION_JWT"));
        Assert.True(ChildEnvironmentPolicy.IsBlockedSecretVariableName("OPENAI_API_KEY"));
        Assert.False(ChildEnvironmentPolicy.IsBlockedSecretVariableName("SPIKE_WINDOWS"));
        Assert.False(ChildEnvironmentPolicy.IsBlockedSecretVariableName("SAFE_CUSTOM_FLAG"));
    }

    [Fact]
    public async Task LocalConfinedSandboxHostUsesInjectedConfinedProcessRunnerAndCleansUpTempDirOnDispose()
    {
        var ct = TestContext.Current.CancellationToken;
        var capturingRunner = new CapturingConfinedProcessRunner();

        await using var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .AddSingleton<IConfinedProcessRunner>(capturingRunner)
            .BuildServiceProvider();
        var options = Options.Create(new SandboxOptions
        {
            Url = string.Empty,
            TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
        });

        var localHost = new LocalConfinedSandboxHost(
            options,
            services,
            services.GetRequiredService<ILogger<LocalConfinedSandboxHost>>());

        string? workDir;
        try
        {
            var endpoint = await localHost.EnsureStartedAsync("http://127.0.0.1:5000", ct);
            Assert.Equal("http://127.0.0.1:19999", endpoint.WorkerUrl);
            Assert.False(string.IsNullOrWhiteSpace(endpoint.EnrollKey));
            Assert.NotNull(capturingRunner.LastSpec);
            Assert.Equal("0", capturingRunner.LastSpec!.CleanEnvironment["SPIKE_WINDOWS"]);
            Assert.Equal(1024L * 1024 * 1024, capturingRunner.LastSpec.MaxMemoryBytes);
            Assert.Equal(16, capturingRunner.LastSpec.MaxProcesses);
            workDir = localHost.ActiveWorkingDirectory;
            Assert.False(string.IsNullOrWhiteSpace(workDir));
            Assert.True(Directory.Exists(workDir));
        }
        finally
        {
            await localHost.DisposeAsync();
        }

        Assert.True(capturingRunner.LastSessionDisposed);
        Assert.False(Directory.Exists(workDir));
    }

    [Fact]
    public void WindowsAppContainerRunnerComputesUnconditionalJobLimitsEvenWhenSpecPassesZero()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Win32 Job Object limits require Windows."); return; }

        var zeroSpec = new ConfinementSpec(
            SandboxId: "sbx-zero-limits",
            ExecutablePath: "cmd.exe",
            Arguments: [],
            WorkingDirectory: Path.GetTempPath(),
            ReadOnlyPaths: [],
            ReadWritePaths: [],
            CleanEnvironment: new Dictionary<string, string>(),
            MaxMemoryBytes: 0,
            MaxProcesses: 0);

        var limits = WindowsAppContainerRunner.ComputeJobLimits(zeroSpec);
        const uint expectedFlags =
            0x00002000u // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            | 0x00000400u // JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION
            | 0x00000008u // JOB_OBJECT_LIMIT_ACTIVE_PROCESS
            | 0x00000200u; // JOB_OBJECT_LIMIT_JOB_MEMORY

        Assert.Equal(expectedFlags, limits.LimitFlags & expectedFlags);
        Assert.Equal(16u, limits.ActiveProcessLimit);
        Assert.Equal(1024UL * 1024UL * 1024UL, limits.JobMemoryLimitBytes);
        Assert.Equal(0xFFu, limits.UiRestrictionFlags);
    }

    [Fact]
    public async Task WindowsAppContainerRunnerFallsBackGracefullyWithDiagnosticsWhileEnforcingUnconditionalJobLimitsAndTempPurge()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Win32 AppContainer fallback test requires Windows."); return; }

        var ct = TestContext.Current.CancellationToken;
        var tempWorkDir = Directory.CreateTempSubdirectory("intochat-ac-fallback-");
        var logSink = new ListLogger<WindowsAppContainerRunner>();

        try
        {
            var runner = new WindowsAppContainerRunner(
                logSink,
                static (_, _, _, _, _, out sid) =>
                {
                    sid = IntPtr.Zero;
                    return unchecked((int)0x80070005); // E_ACCESSDENIED
                });

            var cmdExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            var spec = new ConfinementSpec(
                SandboxId: "sbx-ac-fallback",
                ExecutablePath: cmdExe,
                Arguments: ["/d", "/c", "more"],
                WorkingDirectory: tempWorkDir.FullName,
                ReadOnlyPaths: [],
                ReadWritePaths: [tempWorkDir.FullName],
                CleanEnvironment: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["SAFE_MODE"] = "fallback-verified",
                    ["SERVICE_ASSERTION_SIGNING_KEY"] = "must-not-leak",
                },
                PreferAppContainer: true,
                MaxMemoryBytes: 1024L * 1024 * 1024,
                MaxProcesses: 16);

            string sessionTempDir;
            await using (var session = runner.StartSession(spec))
            {
                Assert.Equal(ConfinementMode.JobObject, session.EffectiveMode);
                sessionTempDir = session.TempDirectory;
                Assert.True(Directory.Exists(sessionTempDir));

                var windowsSession = Assert.IsType<WindowsConfinedProcessSession>(session);
                var liveLimits = windowsSession.QueryJobLimits();
                Assert.Equal(16u, liveLimits.ActiveProcessLimit);
                Assert.Equal(1024UL * 1024UL * 1024UL, liveLimits.JobMemoryLimitBytes);
                Assert.Equal(0xFFu, liveLimits.UiRestrictionFlags);
                Assert.True((liveLimits.LimitFlags & 0x00002000u) != 0, "JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE must be set.");
                Assert.True((liveLimits.LimitFlags & 0x00000200u) != 0, "JOB_OBJECT_LIMIT_JOB_MEMORY must be set.");
                Assert.True((liveLimits.LimitFlags & 0x00000008u) != 0, "JOB_OBJECT_LIMIT_ACTIVE_PROCESS must be set.");

                await session.StandardInput.WriteLineAsync("hello-fallback-pipe");
                await session.StandardInput.FlushAsync(ct);
                session.StandardInput.Close();
                var output = await session.StandardOutput.ReadToEndAsync(ct);
                Assert.Contains("hello-fallback-pipe", output, StringComparison.Ordinal);
            }

            Assert.False(Directory.Exists(sessionTempDir));

            Assert.Contains(
                logSink.Entries,
                e => e.Level == LogLevel.Warning
                    && e.Message.Contains("AppContainer isolation unavailable", StringComparison.Ordinal)
                    && e.Message.Contains("degraded JobObject confinement", StringComparison.Ordinal));
        }
        finally
        {
            tempWorkDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WindowsLocalSandboxExecutesConfinedWithScrubbedEnvAndPurgesTempDirsOnDispose()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Skip("Windows confined local sandbox test requires Windows."); return; }

        var ct = TestContext.Current.CancellationToken;
        var custodySecretVar = "INTOCHATOS_MASTER_KEY";
        var assertionSecretVar = "INTOCHAT_SERVICE_ASSERTION_SIGNING_KEY";
        var arbitraryParentVar = "UNITHOST_ARBITRARY_HOST_SECRET";
        var prevCustody = Environment.GetEnvironmentVariable(custodySecretVar);
        var prevAssertion = Environment.GetEnvironmentVariable(assertionSecretVar);
        Environment.SetEnvironmentVariable(custodySecretVar, "custody-secret-never-leak");
        Environment.SetEnvironmentVariable(assertionSecretVar, "assertion-signing-key-never-leak");
        Environment.SetEnvironmentVariable(arbitraryParentVar, "arbitrary-parent-secret-never-leak");

        string? receivedPayload = null;
        var callbackBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development",
            ContentRootPath = Path.GetTempPath(),
        });
        callbackBuilder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        callbackBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var callbackApp = callbackBuilder.Build();
        callbackApp.MapPost("/edge/sandbox/signals", (SandboxSignalRequest req) =>
        {
            receivedPayload = req.PayloadJson;
            return Results.Ok(new { forwarded = true, signal = req.SignalName });
        });
        await callbackApp.StartAsync(ct);
        var callbackUrl = callbackApp.Urls.First();

        const string envProbeScript = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using DigitalBrain;

            public static class DigitalBrainScriptBootstrap
            {
                public static async Task RunEntryPointAsync(IBrain brain, CancellationToken ct)
                {
                    await foreach (var _ in brain.On<EnvProbeReq>(ct: ct))
                    {
                        await brain.Publish(new EnvProbeRes(
                            Environment.GetEnvironmentVariable("SPIKE_WINDOWS"),
                            Environment.GetEnvironmentVariable("TEMP"),
                            Environment.GetEnvironmentVariable("INTOCHATOS_MASTER_KEY"),
                            Environment.GetEnvironmentVariable("INTOCHAT_SERVICE_ASSERTION_SIGNING_KEY"),
                            Environment.GetEnvironmentVariable("UNITHOST_ARBITRARY_HOST_SECRET")), ct);
                    }
                }
            }

            [Signal("env.probe.req")]
            public sealed record EnvProbeReq() : Signal;

            [Signal("env.probe.res")]
            public sealed record EnvProbeRes(string? SpikeWindows, string? Temp, string? MasterKey, string? AssertionKey, string? ArbitrarySecret) : Signal;
            """;

        var probeRefs = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p))
            .ToArray();
        var probeComp = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "env-probe",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(envProbeScript, cancellationToken: ct)],
            probeRefs,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        using var peStream = new MemoryStream();
        var emitResult = probeComp.Emit(peStream, cancellationToken: ct);
        Assert.True(emitResult.Success, string.Join("\n", emitResult.Diagnostics));
        var probeBytes = peStream.ToArray();
        var probeSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(probeBytes));

        var windowsRunner = new WindowsAppContainerRunner();
        var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .AddSingleton<IConfinedProcessRunner>(windowsRunner)
            .BuildServiceProvider();
        var options = Options.Create(new SandboxOptions
        {
            Url = string.Empty,
            KernelCallbackUrl = callbackUrl,
            TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
        });

        var bridge = new HttpSandboxRuntimeBridge(
            services.GetRequiredService<IHttpClientFactory>(),
            options,
            new AppTokenService(options),
            services,
            services.GetRequiredService<ILogger<HttpSandboxRuntimeBridge>>());

        string? tempDir = null;
        string? workDir = null;
        try
        {
            var deploy = await bridge.DeployBehaviorAsync(
                new DigitalBrain.BrainId("brain-env"),
                "env-probe",
                probeSha,
                probeBytes,
                [],
                ["env.probe.req"],
                ct);
            Assert.True(deploy.Succeeded, deploy.Error);

            var dispatch = await bridge.DispatchBehaviorSignalAsync("brain-env", "env-probe", "env.probe.req", "{}", ct);
            Assert.True(dispatch.Handled, dispatch.Error);

            Assert.Equal(ConfinementMode.JobObject, bridge.ActiveLocalConfinementMode);
            tempDir = bridge.ActiveLocalTempDirectory;
            workDir = bridge.ActiveLocalWorkingDirectory;
            Assert.False(string.IsNullOrWhiteSpace(tempDir));
            Assert.False(string.IsNullOrWhiteSpace(workDir));
            Assert.True(Directory.Exists(tempDir));
            Assert.True(Directory.Exists(workDir));

            Assert.NotNull(receivedPayload);
            using var doc = JsonDocument.Parse(receivedPayload!);
            Assert.Equal("0", doc.RootElement.GetProperty("spikeWindows").GetString());
            Assert.Equal(tempDir, doc.RootElement.GetProperty("temp").GetString(), ignoreCase: true);
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("masterKey").ValueKind);
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("assertionKey").ValueKind);
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("arbitrarySecret").ValueKind);
        }
        finally
        {
            await bridge.DisposeAsync();
            await services.DisposeAsync();
            Environment.SetEnvironmentVariable(custodySecretVar, prevCustody);
            Environment.SetEnvironmentVariable(assertionSecretVar, prevAssertion);
            Environment.SetEnvironmentVariable(arbitraryParentVar, null);
        }

        Assert.False(Directory.Exists(tempDir));
        Assert.False(Directory.Exists(workDir));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5080")]
    [InlineData("http://localhost:5080")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://10.0.0.1")]
    [InlineData("https://172.16.0.1")]
    [InlineData("https://192.168.1.5")]
    [InlineData("https://[::1]")]
    [InlineData("https://[fe80::1]")]
    [InlineData("https://[fc00::1]")]
    [InlineData("https://0.0.0.0")]
    [InlineData("https://[::]")]
    [InlineData("https://[::ffff:169.254.169.254]")]
    [InlineData("https://user:pass@os.intochat.io")]
    [InlineData("http://os.intochat.io")]
    [InlineData("file:///C:/Windows/win.ini")]
    public void SandboxCallbackUrlPolicyRejectsSsrfPrivateLoopbackUserInfoAndPlaintextByDefault(string url)
    {
        var ok = SandboxCallbackUrlPolicy.TryValidateAndNormalize(url, allowLoopback: false, out var origin, out var reason);

        Assert.False(ok, $"Expected '{url}' to be rejected by default, but got '{origin}'.");
        Assert.Equal(string.Empty, origin);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void SandboxCallbackUrlPolicyNormalizesPublicHttpsOriginAndHonorsLoopbackOptIn()
    {
        Assert.True(SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            "https://os.intochat.io/extra/path?x=1#frag",
            allowLoopback: false,
            out var publicOrigin,
            out var publicReason));
        Assert.Equal("https://os.intochat.io", publicOrigin);
        Assert.Null(publicReason);

        Assert.True(SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            "https://os.intochat.io:8443/callback?foo=bar",
            allowLoopback: false,
            out var portOrigin,
            out _));
        Assert.Equal("https://os.intochat.io:8443", portOrigin);

        Assert.True(SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            "http://127.0.0.1:5080/edge/sandbox/invoke?q=1",
            allowLoopback: true,
            out var loopbackOrigin,
            out _));
        Assert.Equal("http://127.0.0.1:5080", loopbackOrigin);

        Assert.True(SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            "http://localhost:5080/extra",
            allowLoopback: true,
            out var localhostOrigin,
            out _));
        Assert.Equal("http://localhost:5080", localhostOrigin);

        Assert.True(SandboxCallbackUrlPolicy.TryValidateAndNormalize(
            "https://[::1]:5081/extra",
            allowLoopback: true,
            out var ipv6LoopbackOrigin,
            out _));
        Assert.Equal("https://[::1]:5081", ipv6LoopbackOrigin);

        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("http://169.254.169.254/latest/meta-data", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("https://10.0.0.1", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("https://172.16.0.1", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("https://192.168.1.5", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("https://[fe80::1]", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("https://[fc00::1]", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("http://user:pass@127.0.0.1:5080", allowLoopback: true, out _, out _));
        Assert.False(SandboxCallbackUrlPolicy.TryValidateAndNormalize("http://os.intochat.io", allowLoopback: true, out _, out _));
    }

    [Fact]
    public async Task SandboxCallbackUrlPolicyBlocksDnsRebindingToPrivateMetadataAndLoopbackAtConnectTime()
    {
        var ct = TestContext.Current.CancellationToken;

        using var publicHandler = Egress.Handler(
            SandboxCallbackUrlPolicy.Reach(allowLoopback: false),
            EgressHost.OwnMachine,
            static (_, _) => Task.FromResult(new[]
            {
                IPAddress.Parse("169.254.169.254"),
                IPAddress.Parse("127.0.0.1"),
                IPAddress.Parse("10.0.0.1"),
            }));
        Assert.False(publicHandler.AllowAutoRedirect);

        using var publicClient = new HttpClient(publicHandler, disposeHandler: false);
        var publicEx = await Assert.ThrowsAsync<HttpRequestException>(
            () => publicClient.GetAsync("https://rebind.example.test/edge/sandbox/invoke", ct));
        Assert.IsType<HostNotAllowedException>(publicEx.InnerException);

        using var loopbackHandler = Egress.Handler(
            SandboxCallbackUrlPolicy.Reach(allowLoopback: true),
            EgressHost.OwnMachine,
            static (_, _) => Task.FromResult(new[]
            {
                IPAddress.Parse("169.254.169.254"),
                IPAddress.Parse("192.168.1.10"),
                IPAddress.Parse("fe80::1"),
            }));
        using var loopbackClient = new HttpClient(loopbackHandler, disposeHandler: false);
        var loopbackEx = await Assert.ThrowsAsync<HttpRequestException>(
            () => loopbackClient.GetAsync("https://rebind-meta.example.test/edge/sandbox/invoke", ct));
        Assert.IsType<HostNotAllowedException>(loopbackEx.InnerException);
    }

    [Fact]
    public async Task HttpSandboxRuntimeBridgeRefCountsOverlappingRemoteCallbacksAndFailsClosedOnBlockedOrigin()
    {
        var ct = TestContext.Current.CancellationToken;
        var logSink = new ListLogger<HttpSandboxRuntimeBridge>();
        await using var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .BuildServiceProvider();
        var options = Options.Create(new SandboxOptions
        {
            Url = string.Empty,
            TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
            AllowLoopbackKernelCallback = false,
        });

        await using var bridge = new HttpSandboxRuntimeBridge(
            services.GetRequiredService<IHttpClientFactory>(),
            options,
            new AppTokenService(options),
            services,
            logSink);

        const string key = "brain-a/app/same-app";
        var reg1 = bridge.RegisterRemoteCallback(key, "https://os-a.intochat.io", null);
        var reg2 = bridge.RegisterRemoteCallback(key, "https://os-b.intochat.io", null);

        Assert.True(bridge.TryGetActiveRemoteCallback(key, out var activeWhileBoth));
        Assert.Equal("https://os-b.intochat.io", activeWhileBoth.CanonicalOrigin);

        bridge.UnregisterRemoteCallback(key, reg1);
        Assert.True(bridge.TryGetActiveRemoteCallback(key, out var activeAfterFirst));
        Assert.Equal("https://os-b.intochat.io", activeAfterFirst.CanonicalOrigin);

        bridge.UnregisterRemoteCallback(key, reg2);
        Assert.False(bridge.TryGetActiveRemoteCallback(key, out _));

        // Verify fail-closed rejection when a blocked KernelCallbackUrl is passed to ILocalSandboxExecutor.
        IntoChat.OS.Modules.Devices.ILocalSandboxExecutor executor = bridge;
        var response = await executor.ExecuteAsync(
            new IntoChat.OS.Modules.Devices.ConnectedSandboxRequest(
                JobId: "ssrf-job-1",
                BrainId: "brain-ssrf",
                AppKey: "app-ssrf",
                Version: "1.0.0",
                Digest: "abc",
                AssemblyBase64: Convert.ToBase64String([1, 2, 3]),
                Command: "run",
                PayloadJson: "{}",
                StateJson: null,
                SettingsJson: null,
                KernelCallbackUrl: "http://169.254.169.254/latest/meta-data",
                AppToken: "tok",
                AllowedContracts: []),
            ct);

        Assert.False(response.Handled);
        Assert.False(string.IsNullOrWhiteSpace(response.Error));
        Assert.Contains(
            logSink.Entries,
            e => e.Level == LogLevel.Warning
                && e.Message.Contains("Rejected remote KernelCallbackUrl", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResolveKernelCallbackUrlPreservesContainerUrlUnlessExplicitlyConfigured()
    {
        await using var services = new ServiceCollection()
            .AddHttpClient()
            .AddLogging()
            .AddSingleton<IServer>(new StubServer("http://localhost:17990"))
            .BuildServiceProvider();

        HttpSandboxRuntimeBridge CreateBridge(string url, string? callbackUrl = null)
        {
            var options = Options.Create(new SandboxOptions
            {
                Url = url,
                KernelCallbackUrl = callbackUrl,
                TokenSigningMaterial = "local-sandbox-test-signing-material-0123456789abcdef",
            });
            return new HttpSandboxRuntimeBridge(
                services.GetRequiredService<IHttpClientFactory>(),
                options,
                new AppTokenService(options),
                services,
                services.GetRequiredService<ILogger<HttpSandboxRuntimeBridge>>());
        }

        await using var remoteDefault = CreateBridge("http://localhost:18080");
        await using var remoteOverride = CreateBridge("http://localhost:18080", "http://127.0.0.1:5080");
        await using var hostedPublic = CreateBridge("http://intochat-test-sandbox", "https://os.test.intochat.io/");
        await using var localSandbox = CreateBridge(string.Empty);

        Assert.Null(remoteDefault.ResolveKernelCallbackUrl());
        Assert.Equal("http://127.0.0.1:5080", remoteOverride.ResolveKernelCallbackUrl());
        Assert.Equal("https://os.test.intochat.io", hostedPublic.ResolveKernelCallbackUrl());
        Assert.Equal("http://localhost:17990", localSandbox.ResolveKernelCallbackUrl());
    }

    [Fact]
    public void ResolveLocalLaunchCommandPrefersNativeApphostWhenPresentAndFallsBackToDotNetExec()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-local-launch-");
        try
        {
            var dllPath = Path.Combine(tempDir.FullName, "IntoChat.OS.Sandbox.dll");
            File.WriteAllText(dllPath, "stub-dll");

            // 1. Only .dll present -> falls back to `dotnet exec <dll> --urls http://127.0.0.1:0 --contracts-dir <dir>`
            var devFallback = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(dllPath, "C:\\contracts", isWindows: true);
            Assert.Contains("dotnet", Path.GetFileNameWithoutExtension(devFallback.FileName), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["exec", dllPath, "--urls", "http://127.0.0.1:0", "--contracts-dir", "C:\\contracts"], devFallback.Arguments);

            // 2. Windows apphost .exe present alongside .dll -> launches .exe directly without `dotnet exec`
            var exePath = Path.Combine(tempDir.FullName, "IntoChat.OS.Sandbox.exe");
            File.WriteAllText(exePath, "stub-exe");
            var windowsApphost = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(dllPath, "C:\\contracts", isWindows: true);
            Assert.Equal(Path.GetFullPath(exePath), windowsApphost.FileName);
            Assert.Equal(["--urls", "http://127.0.0.1:0", "--contracts-dir", "C:\\contracts"], windowsApphost.Arguments);

            // 3. Passing the .exe directly also launches without `dotnet exec`
            var directExe = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(exePath, string.Empty, isWindows: true);
            Assert.Equal(Path.GetFullPath(exePath), directExe.FileName);
            Assert.Equal(["--urls", "http://127.0.0.1:0"], directExe.Arguments);

            // 4. POSIX native apphost present alongside .dll -> launches native binary directly over UDS (zero --urls TCP fallback)
            var posixPath = Path.Combine(tempDir.FullName, "IntoChat.OS.Sandbox");
            File.WriteAllText(posixPath, "stub-elf");
            var posixApphost = HttpSandboxRuntimeBridge.ResolveLocalLaunchCommand(dllPath, "/contracts", isWindows: false);
            Assert.Equal(Path.GetFullPath(posixPath), posixApphost.FileName);
            Assert.Equal(["--contracts-dir", "/contracts"], posixApphost.Arguments);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private sealed class CapturingConfinedProcessRunner : IConfinedProcessRunner
    {
        public ConfinementSpec? LastSpec { get; private set; }
        public bool LastSessionDisposed { get; private set; }

        public Task<ConfinedProcessResult> RunAsync(ConfinementSpec spec, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public ConfinedProcessSession StartSession(ConfinementSpec spec)
        {
            LastSpec = spec;
            return new FakeLocalWorkerSession(() => LastSessionDisposed = true);
        }

        private sealed class FakeLocalWorkerSession : ConfinedProcessSession
        {
            private readonly Action _onDispose;
            private readonly StreamWriter _stdin;
            private readonly StreamReader _stdout;
            private readonly StreamReader _stderr;
            private readonly StreamWriter _stdoutFeed;
            private readonly string _tempDir;
            private bool _exited;

            public FakeLocalWorkerSession(Action onDispose)
            {
                _onDispose = onDispose;
                _tempDir = Directory.CreateTempSubdirectory("intochat-fake-local-").FullName;

                var stdoutPipe = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
                var stdoutClient = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In, stdoutPipe.GetClientHandleAsString());
                _stdoutFeed = new StreamWriter(stdoutPipe, new UTF8Encoding(false)) { AutoFlush = true };
                _stdout = new StreamReader(stdoutClient, Encoding.UTF8);
                _stderr = new StreamReader(Stream.Null);

                var stdinPipe = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
                _stdin = new StreamWriter(stdinPipe, new UTF8Encoding(false));

                _stdoutFeed.WriteLine("SANDBOX_LISTENING=http://127.0.0.1:19999");
            }

            public override int ProcessId => 424242;
            public override ConfinementMode EffectiveMode => ConfinementMode.JobObject;
            public override string TempDirectory => _tempDir;
            public override StreamWriter StandardInput => _stdin;
            public override StreamReader StandardOutput => _stdout;
            public override StreamReader StandardError => _stderr;
            public override bool HasExited => _exited;
            public override int ExitCode => 0;
            public override Task WaitForExitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
            public override void Kill() => _exited = true;

            public override ValueTask DisposeAsync()
            {
                _exited = true;
                _stdoutFeed.Dispose();
                _stdin.Dispose();
                _stdout.Dispose();
                _stderr.Dispose();
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }

                _onDispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class StubServer : IServer
    {
        public StubServer(params string[] addresses)
        {
            var feature = new ServerAddressesFeature();
            foreach (var address in addresses)
            {
                feature.Addresses.Add(address);
            }
            Features.Set<IServerAddressesFeature>(feature);
        }

        public IFeatureCollection Features { get; } = new FeatureCollection();
        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken) where TContext : notnull => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() { }
    }
}
