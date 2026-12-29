using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using IntoChat.OS.Supervisor;
using IntoChat.OS.Supervisor.Updates;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Connectors.Http;
using Velopack;

var velopackApp = VelopackApp.Build();
if (OperatingSystem.IsWindows())
{
    velopackApp
        .OnAfterInstallFastCallback(_ => PlatformIntegration.RegisterProtocolHandler(AppContext.BaseDirectory))
        .OnAfterUpdateFastCallback(_ => PlatformIntegration.RegisterProtocolHandler(AppContext.BaseDirectory))
        .OnBeforeUninstallFastCallback(_ =>
        {
            PlatformIntegration.StopProcessesUnderInstallRoot(AppContext.BaseDirectory);
            PlatformIntegration.UnregisterProtocolHandler(AppContext.BaseDirectory);
        });
}

velopackApp.Run();

PlatformIntegration.AttachParentConsoleIfCli(args);

if (args.Any(static a => string.Equals(a, "--version", StringComparison.OrdinalIgnoreCase)))
{
    Console.WriteLine(VelopackAppUpdater.ResolveCurrentVersion());
    return 0;
}

var isPid1 = args.Any(static a => string.Equals(a, "--pid1", StringComparison.OrdinalIgnoreCase));
var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");

await using var os = new OperatingSystemHost(new OperatingSystemBootOptions(home, IsPid1BareMetal: isPid1));

if (args.Any(static a => string.Equals(a, "--status", StringComparison.OrdinalIgnoreCase)))
{
    var doc = os.LockStore.Read();
    Console.WriteLine($"IntoChat.OS Supervisor (PID1={isPid1}, ActiveSoftware={doc.Entries.Count})");
    foreach (var entry in doc.Entries.Values.OrderBy(static e => e.FullName, StringComparer.Ordinal))
    {
        Console.WriteLine($"  {entry.FullName,-28} {entry.ActiveRevision,-16} {entry.MerkleRootCid}");
    }

    return 0;
}

var baseDir = AppContext.BaseDirectory;
var kernelExe = ResolveBundledKernelPath(baseDir);
if (kernelExe is null)
{
    return 0;
}

using var instanceLock = isPid1 ? null : PlatformIntegration.TryAcquireSingleInstanceLock(home);
if (!isPid1 && instanceLock is null)
{
    return 0;
}

var headless = args.Any(static a =>
    string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase)
    || string.Equals(a, "--kernel-only", StringComparison.OrdinalIgnoreCase));
var flutterExe = headless ? null : ResolveBundledFlutterPath(baseDir);

var kernelArgs = args
    .Where(static a =>
        !string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(a, "--kernel-only", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(a, "--launch", StringComparison.OrdinalIgnoreCase))
    .ToArray();

var kernelBaseUrl = ResolveKernelBaseUrl(kernelArgs);
var presenceToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
var presenceHash = PresenceProof.ComputeTokenHash(presenceToken);
var updaterToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

Process? kernel = null;
Process? flutter = null;
using var exitCts = new CancellationTokenSource();
var drained = 0;

async Task DrainChildrenAsync()
{
    if (Interlocked.Exchange(ref drained, 1) != 0)
    {
        return;
    }

    TryKillProcessTree(flutter);
    if (kernel is { HasExited: false })
    {
        await TryGracefulKernelShutdownAsync(kernelBaseUrl, presenceToken, kernel).ConfigureAwait(false);
        TryKillProcessTree(kernel);
    }
}

await using var updater = new VelopackAppUpdater(
    hostCallbacks: new LauncherUpdateCallbacks(DrainChildrenAsync, exitCts));

var (ipcUrl, ipcToken) = updater.StartLoopbackIpcServer(updaterToken);
updater.StartBackgroundLoop();

void CancelHandler(object? _, ConsoleCancelEventArgs press)
{
    press.Cancel = true;
    try { exitCts.Cancel(); } catch (ObjectDisposedException) { }
}
Console.CancelKeyPress += CancelHandler;

try
{
    var kernelStart = new ProcessStartInfo(kernelExe)
    {
        WorkingDirectory = Path.GetDirectoryName(kernelExe) ?? baseDir,
        UseShellExecute = false,
        CreateNoWindow = true,
    };
    kernelStart.Environment[PresenceProof.TokenHashEnvironmentVariable] = presenceHash;
    kernelStart.Environment[VelopackAppUpdater.UpdaterUrlEnvironmentVariable] = ipcUrl;
    kernelStart.Environment[VelopackAppUpdater.UpdaterTokenEnvironmentVariable] = ipcToken;
    foreach (var arg in kernelArgs)
    {
        kernelStart.ArgumentList.Add(arg);
    }

    kernel = Process.Start(kernelStart)
        ?? throw new InvalidOperationException($"Failed to start bundled Kernel at '{kernelExe}'.");

    var healthy = await WaitForKernelHealthAsync(kernelBaseUrl, kernel, exitCts.Token).ConfigureAwait(false);
    if (!healthy)
    {
        return kernel.HasExited ? kernel.ExitCode : 1;
    }

    if (flutterExe is not null)
    {
        var flutterStart = new ProcessStartInfo(flutterExe)
        {
            WorkingDirectory = Path.GetDirectoryName(flutterExe) ?? baseDir,
            UseShellExecute = false,
        };
        flutterStart.Environment["INTOCHATOS_UI_BASE"] = kernelBaseUrl;
        flutterStart.Environment["INTOCHAT_PRESENCE_TOKEN"] = presenceToken;
        flutter = Process.Start(flutterStart);
    }

    if (flutter is not null)
    {
        var first = await Task.WhenAny(
            kernel.WaitForExitAsync(exitCts.Token),
            flutter.WaitForExitAsync(exitCts.Token)).ConfigureAwait(false);
        _ = first;
    }
    else
    {
        await kernel.WaitForExitAsync(exitCts.Token).ConfigureAwait(false);
    }

    return 0;
}
catch (OperationCanceledException)
{
    return 0;
}
finally
{
    Console.CancelKeyPress -= CancelHandler;
    await DrainChildrenAsync().ConfigureAwait(false);
    updater.ArmApplyOnExitIfReady();
    flutter?.Dispose();
    kernel?.Dispose();
}

static string? ResolveBundledKernelPath(string baseDir)
{
    var exeName = OperatingSystem.IsWindows() ? "IntoChat.Kernel.exe" : "IntoChat.Kernel";
    string[] candidates =
    [
        Path.Combine(baseDir, "os", exeName),
        Path.Combine(baseDir, exeName),
        Path.Combine(baseDir, "..", "Resources", "runtime", "os", exeName),
    ];
    return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
}

static string? ResolveBundledFlutterPath(string baseDir)
{
    var exeName = OperatingSystem.IsWindows() ? "intochat_os_flutter.exe" : "intochat_os_flutter";
    string[] candidates =
    [
        Path.Combine(baseDir, exeName),
        Path.Combine(baseDir, "shell", exeName),
    ];
    return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
}

static string ResolveKernelBaseUrl(string[] kernelArgs)
{
    for (var i = 0; i < kernelArgs.Length; i++)
    {
        var arg = kernelArgs[i];
        if (arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase))
        {
            return FirstUrl(arg["--urls=".Length..]);
        }

        if (arg.Equals("--urls", StringComparison.OrdinalIgnoreCase) && i + 1 < kernelArgs.Length)
        {
            return FirstUrl(kernelArgs[i + 1]);
        }
    }

    var envUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
    return string.IsNullOrWhiteSpace(envUrls) ? "http://localhost:5310" : FirstUrl(envUrls);
}

static string FirstUrl(string raw)
    => raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0].TrimEnd('/');

static async Task<bool> WaitForKernelHealthAsync(string baseUrl, Process kernel, CancellationToken ct)
{
    using var http = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
    http.Timeout = TimeSpan.FromSeconds(2);
    var healthUri = new Uri($"{baseUrl}/health");
    for (var attempt = 0; attempt < 120; attempt++)
    {
        if (kernel.HasExited || ct.IsCancellationRequested)
        {
            return false;
        }

        try
        {
            using var resp = await http.GetAsync(healthUri, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
        }

        await Task.Delay(500, ct).ConfigureAwait(false);
    }

    return false;
}

static async Task TryGracefulKernelShutdownAsync(string baseUrl, string presenceToken, Process kernel)
{
    try
    {
        using var http = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
        http.Timeout = TimeSpan.FromSeconds(5);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/runtime/shutdown");
        req.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, presenceToken);
        using var resp = await http.SendAsync(req).ConfigureAwait(false);
        _ = resp;
        using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await kernel.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        _ = ex;
    }
}

static void TryKillProcessTree(Process? process)
{
    if (process is null)
    {
        return;
    }

    try
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            _ = process.WaitForExit(3000);
        }
    }
    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
    {
    }
}

internal sealed class LauncherUpdateCallbacks(Func<Task> drainAsync, CancellationTokenSource exitCts) : IUpdateHostCallbacks
{
    public Task DrainChildrenAsync() => drainAsync();

    public void RequestHostExit()
    {
        try { exitCts.Cancel(); } catch (ObjectDisposedException) { }
    }
}
