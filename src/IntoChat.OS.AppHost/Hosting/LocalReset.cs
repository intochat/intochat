using Aspire.Hosting;
using Microsoft.Extensions.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class LocalReset(
    IHostEnvironment environment,
    bool isRunMode,
    string repositoryRoot,
    string localApplicationData,
    string home,
    string appHostPathSha256,
    string? userSecretsDirectory,
    IResetFileSystem fileSystem,
    IDockerCli docker,
    TextReader input,
    TextWriter output,
    bool interactive)
{
    public const string CSharpCacheVolume = "intochat-os-csharp-cache";

    public static Task<int> RunFromAppHostAsync(IDistributedApplicationBuilder builder, string[] flags)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var userSecretsId = System.Reflection.Assembly.GetEntryAssembly()?
            .GetCustomAttributes(typeof(Microsoft.Extensions.Configuration.UserSecrets.UserSecretsIdAttribute), false)
            .OfType<Microsoft.Extensions.Configuration.UserSecrets.UserSecretsIdAttribute>().FirstOrDefault()?.UserSecretsId;
        var secretsDirectory = userSecretsId is null
            ? null
            : Path.GetDirectoryName(Microsoft.Extensions.Configuration.UserSecrets.PathHelper.GetSecretsPathFromSecretsId(userSecretsId));
        return new LocalReset(
            builder.Environment,
            builder.ExecutionContext.IsRunMode,
            Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..")),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            IntoChatOSHome.Resolve(builder.Configuration),
            builder.Configuration["AppHost:PathSha256"] ?? "",
            secretsDirectory,
            new RealResetFileSystem(),
            new RealDockerCli(),
            Console.In,
            Console.Out,
            !Console.IsInputRedirected).RunAsync(flags, CancellationToken.None);
    }

    private string WorkDirectory => Path.GetFullPath(Path.Combine(repositoryRoot, ".intochat-os"));
    private string ProductDirectory => Path.GetFullPath(Path.Combine(localApplicationData, "IntoChatOS"));
    private string StateDirectory => Path.GetFullPath(Path.Combine(home, "state"));
    private string MachineIdFile => Path.Combine(ProductDirectory, "machine-id");
    private string Sha10 => appHostPathSha256.Length >= 10 ? appHostPathSha256[..10].ToLowerInvariant() : "";
    private string Sha8 => ResourceNames.LegacyContainerSha8(appHostPathSha256);

    public async Task<IReadOnlyList<ResetTarget>> BuildPlanAsync(bool includeSecrets, bool includeMachineId, CancellationToken cancellationToken)
    {
        var plan = new List<ResetTarget>();
        if (fileSystem.DirectoryExists(WorkDirectory))
        {
            var children = fileSystem.Children(WorkDirectory);
            plan.Add(new ResetTarget("directory", $"{WorkDirectory} ({children.Count} entries, {children.Sum(c => c.Bytes)} bytes)", WorkDirectory));
        }

        if (fileSystem.DirectoryExists(StateDirectory))
        {
            plan.Add(new ResetTarget("directory", StateDirectory, StateDirectory));
        }

        if (includeMachineId && fileSystem.FileExists(MachineIdFile))
        {
            plan.Add(new ResetTarget("file", MachineIdFile + " (machine id)", MachineIdFile));
        }

        if (includeSecrets && userSecretsDirectory is { Length: > 0 } && fileSystem.DirectoryExists(userSecretsDirectory))
        {
            plan.Add(new ResetTarget("secrets", userSecretsDirectory + " (master key and user secrets)", userSecretsDirectory));
        }

        await AddCheckoutDockerTargetsAsync(plan, cancellationToken);
        return plan;
    }

    public async Task<int> RunAsync(string[] flags, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !isRunMode)
        {
            await output.WriteLineAsync("reset refused: it only runs in the Development environment in run mode. Nothing was deleted.", cancellationToken);
            return 1;
        }

        try
        {
            return await ResetAsync(flags, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await output.WriteLineAsync($"reset failed: {ex.Message}", cancellationToken);
            return 1;
        }
    }

    private async Task AddCheckoutDockerTargetsAsync(List<ResetTarget> plan, CancellationToken cancellationToken)
    {
        var volumes = await docker.VolumeNamesAsync(cancellationToken);
        if (Sha8.Length == 8)
        {
            var containers = await docker.ContainerNamesAsync(cancellationToken);
            string[] exactNames =
            [
                $"Modules-storage-{Sha8}", $"{ResourceNames.Child("ai", "ollama")}-{Sha8}", $"{ResourceNames.Child("ai", "ollama-openwebui")}-{Sha8}",
                $"{ResourceNames.Child("webtools", "searxng")}-{Sha8}", $"{ResourceNames.LegacyResource("ollama-openwebui")}-{Sha8}", .. ResourceNames.LegacyContainerNames(Sha8),
            ];
            foreach (var name in containers.Where(c => exactNames.Contains(c, StringComparer.Ordinal)))
            {
                plan.Add(new ResetTarget("container", name, name));
            }

            var prefix = $"intochat.os.apphost-{Sha10}-";
            foreach (var name in volumes.Where(v => v.StartsWith(prefix, StringComparison.Ordinal)))
            {
                plan.Add(new ResetTarget("volume", name, name));
            }
        }

        foreach (var name in volumes.Where(v => v == CSharpCacheVolume))
        {
            plan.Add(new ResetTarget("volume", name + " (shared by every checkout)", name));
        }
    }

    private async Task<int> ResetAsync(string[] flags, CancellationToken cancellationToken)
    {
        var plan = await BuildPlanAsync(flags.Contains("--include-secrets"), flags.Contains("--include-machine-id"), cancellationToken);
        await output.WriteLineAsync(plan.Count == 0 ? "Nothing to reset." : "reset would delete:", cancellationToken);
        foreach (var target in plan)
        {
            await output.WriteLineAsync($"  [{target.Kind}] {target.Description}", cancellationToken);
        }

        if (flags.Contains("--list") || plan.Count == 0)
        {
            return 0;
        }

        var confirmResult = await ConfirmResetAsync(flags.Contains("--yes"), cancellationToken);
        if (confirmResult is not null)
        {
            return confirmResult.Value;
        }

        await ExecuteResetPlanAsync(plan, cancellationToken);
        return 0;
    }

    private async Task<int?> ConfirmResetAsync(bool yes, CancellationToken cancellationToken)
    {
        if (!interactive && !yes)
        {
            await output.WriteLineAsync("reset refused: input is not interactive; pass --yes to confirm. Nothing was deleted.", cancellationToken);
            return 1;
        }

        if (!yes)
        {
            await output.WriteAsync("Type yes to delete these: ", cancellationToken);
            if (await input.ReadLineAsync(cancellationToken) != "yes")
            {
                await output.WriteLineAsync("aborted", cancellationToken);
                return 0;
            }
        }

        return null;
    }

    private async Task ExecuteResetPlanAsync(IReadOnlyList<ResetTarget> plan, CancellationToken cancellationToken)
    {
        foreach (var target in plan.Where(t => t.Kind == "container"))
        {
            await docker.RemoveContainerAsync(target.Reference, cancellationToken);
        }

        foreach (var target in plan.Where(t => t.Kind == "volume"))
        {
            await docker.RemoveVolumeAsync(target.Reference, cancellationToken);
        }

        foreach (var target in plan.Where(t => t.Kind is "directory" or "file" or "secrets"))
        {
            await DeletePathTargetAsync(target, cancellationToken);
        }
    }

    private async Task DeletePathTargetAsync(ResetTarget target, CancellationToken cancellationToken)
    {
        var roots = target.Kind == "secrets" ? new[] { Path.GetFullPath(target.Reference) } : [WorkDirectory, ProductDirectory, StateDirectory];
        var full = Path.GetFullPath(target.Reference);
        if (!roots.Any(root => IsRootOrChild(root, full)))
        {
            await output.WriteLineAsync($"  skipped (outside the allowed roots): {full}", cancellationToken);
            return;
        }

        if (fileSystem.IsReparsePoint(full))
        {
            await output.WriteLineAsync($"  skipped (reparse point): {full}", cancellationToken);
            return;
        }

        fileSystem.Delete(full);
        await output.WriteLineAsync($"  deleted {full}", cancellationToken);
    }

    private static bool IsRootOrChild(string root, string path)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(root);
        return string.Equals(path, normalizedRoot, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
