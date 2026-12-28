using IntoChat.Host.Configuration;
using IntoChat.OS.Supervisor;
using IntoChat.Provisioning.Software;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;

namespace IntoChat.LocalSetup;

public static class IntoChatLauncher
{
    public static async Task<int> RunAsync(string repoRoot, string[] args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(args);

        var osProject = Path.Combine(repoRoot, "os", "IntoChat.OS", "IntoChat.OS.csproj");
        var kernelProject = Path.Combine(repoRoot, "os", "IntoChat.Kernel", "IntoChat.Kernel.csproj");
        var appHostProject = Path.Combine(repoRoot, "tools", "IntoChat.Aspire", "IntoChat.Aspire.csproj");

        Task<int>? directStep = args switch
        {
            ["software", "list"] => Task.FromResult(ListSoftwarePackages(repoRoot)),
            ["inspect", var targetId] => Task.FromResult(InspectSoftwarePackage(repoRoot, targetId)),
            ["status"] or ["os", "status"] => ShowOperatingSystemStatusAsync(),
            ["os", .. var osArgs] => LocalDesktopSession.RunProjectAsync(osProject, osArgs, stopStale: false),
            [LauncherStepFlags.StageOsStepName or LauncherStepFlags.PackageDesktopStepName or LauncherStepFlags.PackageMobileStepName or LauncherStepFlags.PackageReleaseStepName or LauncherStepFlags.PackageDryRunStepName, .. var stepArgs] =>
                LocalDesktopSession.RunAspirePipelineStepAsync(
                    repoRoot,
                    appHostProject,
                    args[0],
                    LauncherStepFlags.Translate(stepArgs, LauncherStepFlags.PackageValues, LauncherStepFlags.PackageSwitches)),
            ["test-mesh-vms", .. var meshArgs] => LocalDesktopSession.RunMeshVmTestsAsync(repoRoot, meshArgs),
            ["gi-scorecard", .. var giArgs] => GiScorecardCommand.RunAsync(giArgs, Console.Out),
            ["ensure-local-models", .. var modelArgs] => LocalModelReadinessCommand.RunAsync(modelArgs, Console.Out, CancellationToken.None),
            ["skill", .. var skillArgs] => LocalDesktopSession.RunKernelSubcommandAsync(repoRoot, kernelProject, ["skill", .. skillArgs]),
            _ => null,
        };
        if (directStep is not null)
        {
            return await directStep;
        }

        var useDevAspire = args.Any(static a =>
                string.Equals(a, "-d", StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, "--dev", StringComparison.OrdinalIgnoreCase)
                || string.Equals(a, "--aspire", StringComparison.OrdinalIgnoreCase))
            || (args.Length > 0 && string.Equals(args[0], "dev", StringComparison.OrdinalIgnoreCase));
        var filteredArgs = args
            .Where(static (a, idx) =>
                !string.Equals(a, "-d", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(a, "--dev", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(a, "--aspire", StringComparison.OrdinalIgnoreCase)
                && !(idx == 0 && string.Equals(a, "dev", StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        var command = LauncherCommand.Parse(filteredArgs);
        if (command.ImmediateExitCode is { } immediate)
        {
            await Console.Error.WriteLineAsync(command.Error);
            return immediate;
        }

        if (command.Kind == LauncherKind.ConfigFile && !File.Exists(Path.GetFullPath(command.ProfileWord!)))
        {
            await Console.Error.WriteLineAsync($"Config file '{Path.GetFullPath(command.ProfileWord!)}' does not exist.");
            return LauncherCommand.UsageExitCode;
        }

        var useAppHost = useDevAspire || command.Kind is LauncherKind.Reset or LauncherKind.Preflight;
        if (!useAppHost)
        {
            var kernelArgs = command.AppHostArguments();
            var launchUi = command.Kind != LauncherKind.Headless
                && !kernelArgs.Any(static a => a.Equals($"--{IntoChatOSNames.ShellEnabledKey}=false", StringComparison.OrdinalIgnoreCase));
            return await LocalDesktopSession.RunKernelWithUiAsync(repoRoot, kernelProject, kernelArgs, launchUi);
        }

        IReadOnlyList<string> appHostArgs = command.Kind == LauncherKind.Reset
            ? ["do", "reset", .. command.Remaining]
            : command.AppHostArguments();
        var syncTools = useDevAspire && (filteredArgs is ["preflight" or "local", ..] or []);
        return await LocalDesktopSession.RunAspireAppHostAsync(repoRoot, appHostProject, appHostArgs, syncTools);
    }

    private static async Task<int> ShowOperatingSystemStatusAsync()
    {
        var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        await using var os = new OperatingSystemHost(new OperatingSystemBootOptions(home));
        var doc = os.LockStore.Read();
        Console.WriteLine($"IntoChat.OS Supervisor (Home={home}, ActiveSoftware={doc.Entries.Count})");
        foreach (var entry in doc.Entries.Values.OrderBy(static e => e.FullName, StringComparer.Ordinal))
        {
            Console.WriteLine($"  {entry.FullName,-28} {entry.ActiveRevision,-16} {entry.MerkleRootCid}");
        }

        return 0;
    }

    private static int ListSoftwarePackages(string repoRoot)
    {
        foreach (var pkg in SoftwareCatalog.Discover(Path.Combine(repoRoot, "software")))
        {
            Console.WriteLine($"{pkg.Descriptor.Id.FullName,-28} v{pkg.Descriptor.Version,-10} [{pkg.Descriptor.Isolation}] {pkg.Descriptor.Title}");
        }

        return 0;
    }

    private static int InspectSoftwarePackage(string repoRoot, string targetId)
    {
        var id = SoftwareId.Parse(targetId);
        var pkg = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"))
            .FirstOrDefault(item => item.Descriptor.Id == id);
        if (pkg is null)
        {
            Console.Error.WriteLine($"Software package '{id}' was not found under software/.");
            return 1;
        }

        Console.WriteLine(SoftwareManifestCodec.SerializeDescriptor(pkg.Descriptor));
        return 0;
    }
}
