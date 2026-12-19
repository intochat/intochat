using IntoChat.OS.LocalSetup.Checks;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Release.Distribution;

namespace IntoChat.OS.LocalSetup;

public sealed record PreflightReport(IReadOnlyList<CheckResult> Results)
{
    public bool HasFailure => Results.Any(static result => result.Status == CheckStatus.Fail);
    public bool GpuDetected => Results.Any(static result => result.Id == "gpu" && result.Status == CheckStatus.Pass);
    public bool OllamaReachable => Results.Any(static result => result.Id == "ollama" && result.Status == CheckStatus.Pass);
    public bool ModelMissing => Results.Any(static result => result.Id == "model" && result.Status == CheckStatus.Warn);
    public bool FlutterAvailable => Results.Any(static result => result.Id == "flutter" && result.Status == CheckStatus.Pass);
    public int ExitCode(bool noFail = false) => HasFailure && !noFail ? 1 : 0;
}

public sealed record LocalLaunch(int ExitCode, IReadOnlyList<string> Arguments);

public sealed record PreflightModelHooks(
    Func<TextWriter, CancellationToken, Task<int>> EnsureReadyAsync,
    Func<HttpClient, Uri, string, CancellationToken, IAsyncEnumerable<InstallProgress>> PullAsync);

public static class Preflight
{
    public const int UsageExitCode = 2;
    private static PreflightModelHooks? s_modelHooks;
    private static Func<string, IProbeEnvironment>? s_fakeProbeLoader;

    public static void ConfigureModelHooks(PreflightModelHooks? modelHooks) => Volatile.Write(ref s_modelHooks, modelHooks);
    public static void ConfigureFakeProbeLoader(Func<string, IProbeEnvironment>? loader) => Volatile.Write(ref s_fakeProbeLoader, loader);

    public static IReadOnlyList<IPreflightCheck> Checks { get; } =
    [
        new DockerEngineCheck(), new LinuxContainersCheck(), new DockerMemoryCheck(), new WslCheck(), new DiskCheck(), new PortsCheck(),
        new OllamaCheck(), new ModelPresentCheck(), new GpuCheck(), new DotnetSdkCheck(), new FlutterCheck(),
    ];

    public static async Task<PreflightReport> CollectAsync(IProbeEnvironment environment, PreflightOptions options, CancellationToken cancellationToken)
    {
        var context = new PreflightContext(environment, options);
        var results = new List<CheckResult>();
        foreach (var check in Checks) { results.AddRange(await check.RunAsync(context, cancellationToken).ConfigureAwait(false)); }
        return new PreflightReport(results);
    }

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        CancellationToken cancellationToken,
        PreflightModelHooks? modelHooks = null,
        Func<string, IProbeEnvironment>? fakeProbeLoader = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        var command = LauncherCommand.Parse(args);
        if (command.Kind is not (LauncherKind.Preflight or LauncherKind.Default) || command.Remaining.Count > 0)
        {
            await output.WriteLineAsync(command.Error ?? "usage: preflight [--json] [--no-fail] [--fake <file>] [--model <tag>]", cancellationToken).ConfigureAwait(false);
            return UsageExitCode;
        }

        if (await ResolveEnvironmentAsync(command, output, fakeProbeLoader, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return UsageExitCode;
        }

        var (exitCode, report) = await RunChecksAsync(environment, command, output, cancellationToken).ConfigureAwait(false);
        var pullExit = await PullIfRequestedAsync(environment, command, report, output, cancellationToken, modelHooks).ConfigureAwait(false);
        return command.NoFail ? exitCode : Math.Max(exitCode, pullExit);
    }

    public static async Task<LocalLaunch> PrepareLocalAsync(
        LauncherCommand command,
        TextWriter output,
        CancellationToken cancellationToken,
        PreflightModelHooks? modelHooks = null,
        Func<string, IProbeEnvironment>? fakeProbeLoader = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(output);
        if (command.SkipPreflight && command.ModelOptions.Validate() is null) { return new LocalLaunch(0, command.LocalAppHostArguments(shellAvailable: true)); }
        if (await ResolveEnvironmentAsync(command, output, fakeProbeLoader, cancellationToken).ConfigureAwait(false) is not { } environment)
        {
            return new LocalLaunch(UsageExitCode, []);
        }

        var (exitCode, report) = await RunChecksAsync(environment, command, output, cancellationToken).ConfigureAwait(false);
        var pullExit = await PullIfRequestedAsync(environment, command with { Pull = true }, report, output, cancellationToken, modelHooks).ConfigureAwait(false);
        exitCode = command.NoFail ? exitCode : Math.Max(exitCode, pullExit);
        if (exitCode == 0 && command.Fake is null && !command.Json) { await EnsureHostReadyAsync(output, modelHooks, cancellationToken).ConfigureAwait(false); }
        return new LocalLaunch(exitCode, exitCode == 0 ? command.LocalAppHostArguments(report.FlutterAvailable) : []);
    }

    public static async Task<int> PullIfRequestedAsync(
        IProbeEnvironment environment,
        LauncherCommand command,
        PreflightReport report,
        TextWriter output,
        CancellationToken cancellationToken,
        PreflightModelHooks? modelHooks = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);

        if (await ValidatePullRequestAsync(command, report, output, cancellationToken).ConfigureAwait(false) is { } earlyExit) { return earlyExit; }
        var last = await PreflightOllamaPull.ExecuteAsync(environment, command, new ConsolePullProgress(output), modelHooks ?? Volatile.Read(ref s_modelHooks), cancellationToken).ConfigureAwait(false);
        if (last?.State == InstallState.Ready) { return 0; }
        await output.WriteLineAsync("Model pull failed: " + (last?.Error ?? "The pull stream ended before Ollama reported success."), cancellationToken).ConfigureAwait(false);
        return 1;
    }

    private static async Task<(int ExitCode, PreflightReport Report)> RunChecksAsync(IProbeEnvironment environment, LauncherCommand command, TextWriter output, CancellationToken ct)
    {
        var report = await CollectAsync(environment, new PreflightOptions(command.ModelOptions, ShellEnabled: true, Directory.GetCurrentDirectory()), ct).ConfigureAwait(false);
        var exitCode = report.ExitCode(command.NoFail);
        PreflightRenderer.Render(report, exitCode, command.Json, output);
        return (exitCode, report);
    }

    private static async Task<IProbeEnvironment?> ResolveEnvironmentAsync(LauncherCommand command, TextWriter output, Func<string, IProbeEnvironment>? fakeProbeLoader, CancellationToken ct)
    {
        if (command.ModelOptions.Validate() is { } modelError)
        {
            await output.WriteLineAsync(modelError, ct).ConfigureAwait(false);
            return null;
        }

        if (command.Fake is null) { return new SystemProbeEnvironment(); }
        if (!File.Exists(command.Fake))
        {
            await output.WriteLineAsync("Fixture file does not exist.", ct).ConfigureAwait(false);
            return null;
        }

        var loader = fakeProbeLoader ?? Volatile.Read(ref s_fakeProbeLoader);
        if (loader is null)
        {
            await output.WriteLineAsync("Fake probe fixtures require a registered probe loader.", ct).ConfigureAwait(false);
            return null;
        }

        return loader(command.Fake);
    }

    private static async Task EnsureHostReadyAsync(TextWriter output, PreflightModelHooks? modelHooks, CancellationToken ct)
    {
        var hooks = modelHooks ?? Volatile.Read(ref s_modelHooks);
        if (hooks?.EnsureReadyAsync is { } ensureReady) { _ = await ensureReady(output, ct).ConfigureAwait(false); }
        _ = await CompanionToolchainBootstrap.EnsureHostCompanionsAsync(Directory.GetCurrentDirectory(), output, ct).ConfigureAwait(false);
    }

    private static async Task<int?> ValidatePullRequestAsync(LauncherCommand command, PreflightReport report, TextWriter output, CancellationToken ct)
    {
        if (!command.Pull) { return 0; }
        if (!report.OllamaReachable) { await output.WriteLineAsync("Cannot pull the model: Ollama is not reachable.", ct).ConfigureAwait(false); return 1; }
        if (!report.ModelMissing) { await output.WriteLineAsync("Model is already installed; nothing to pull.", ct).ConfigureAwait(false); return 0; }
        if (command.ModelOptions.Validate() is { } invalid) { await output.WriteLineAsync("Model pull failed: " + invalid, ct).ConfigureAwait(false); return 1; }
        return null;
    }
}
