using System.Diagnostics;
using Aspire.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Non-blocking background service that automatically initializes or incrementally syncs the repository's
/// <c>.codegraph/</c> index whenever the Aspire AppHost boots in local run mode.
/// </summary>
public static class CodeGraphAutoSyncHostingExtensions
{
    public static IDistributedApplicationBuilder AddCodeGraphAutoSync(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (!builder.ExecutionContext.IsRunMode
            || string.Equals(builder.Configuration["CodeGraph:AutoSync"], "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return builder;
        }

        var repoRoot = OperatingSystemHosting.FindCheckoutRoot(builder.AppHostDirectory);
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            builder.Services.AddHostedService(sp => new CodeGraphAutoSyncHostedService(
                repoRoot,
                sp.GetRequiredService<ILogger<CodeGraphAutoSyncHostedService>>()));
        }

        return builder;
    }
}

internal sealed class CodeGraphAutoSyncHostedService(
    string repositoryRoot,
    ILogger<CodeGraphAutoSyncHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        try
        {
            var codegraphDir = Path.Combine(repositoryRoot, ".codegraph");
            var hasIndex = Directory.Exists(codegraphDir) && File.Exists(Path.Combine(codegraphDir, "codegraph.db"));
            var subcommand = hasIndex ? (string[])["sync", "--quiet", repositoryRoot] : ["init", repositoryRoot];

            var (exe, prefixArgs) = ResolveCodeGraphCommand();
            if (exe is null)
            {
                logger.LogDebug("CodeGraph CLI not found on PATH; skipping automatic .codegraph sync.");
                return;
            }

            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = repositoryRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in prefixArgs) { psi.ArgumentList.Add(arg); }
            foreach (var arg in subcommand) { psi.ArgumentList.Add(arg); }

            var sw = Stopwatch.StartNew();
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return;
            }

            using var reg = stoppingToken.Register(() =>
            {
                try { if (!proc.HasExited) { proc.Kill(entireProcessTree: true); } }
                catch (InvalidOperationException) { }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(stoppingToken);
            var stderrTask = proc.StandardError.ReadToEndAsync(stoppingToken);
            await proc.WaitForExitAsync(stoppingToken).ConfigureAwait(false);
            _ = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (proc.ExitCode == 0)
            {
                logger.LogInformation(
                    "CodeGraph index {Action} completed for {RepositoryRoot} in {ElapsedMs} ms.",
                    hasIndex ? "sync" : "init",
                    repositoryRoot,
                    sw.ElapsedMilliseconds);
            }
            else
            {
                logger.LogWarning(
                    "CodeGraph {Action} exited with code {ExitCode}: {Stderr}",
                    hasIndex ? "sync" : "init",
                    proc.ExitCode,
                    stderr.Trim());
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Automatic CodeGraph index sync failed during Aspire startup.");
        }
    }

    internal static (string? Executable, string[] PrefixArgs) ResolveCodeGraphCommand()
    {
        if (OperatingSystem.IsWindows())
        {
            var appDataNpm = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "npm",
                "codegraph.cmd");
            if (File.Exists(appDataNpm))
            {
                return (appDataNpm, []);
            }
        }

        foreach (var candidate in OperatingSystem.IsWindows()
            ? (string[])["codegraph.cmd", "codegraph.exe", "codegraph"]
            : ["codegraph"])
        {
            if (FindOnPath(candidate) is { } found)
            {
                return (found, []);
            }
        }

        var npxName = OperatingSystem.IsWindows() ? "npx.cmd" : "npx";
        if (FindOnPath(npxName) is { } npxPath)
        {
            return (npxPath, ["-y", "@colbymchenry/codegraph@latest"]);
        }

        return (null, []);
    }

    private static string? FindOnPath(string binaryName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(dir, binaryName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
