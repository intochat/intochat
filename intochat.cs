#!/usr/bin/env -S dotnet --
#:project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
// Starts IntoChat.OS: `dotnet run intochat.cs [default|headless|local|preflight|reset|<config>.json] [-- <AppHost arguments>]` from the repository root.
// Profiles: default runs the Flutter shell; headless leaves it out; local runs preflight, pulls the model if it is missing and
// starts the local topology: the Device side of `AppHost.cs`; preflight only checks the machine; reset forwards to the AppHost; a .json file is an extra
// configuration file the AppHost loads. Argument parsing, preflight and the AppHost switches live in IntoChat.OS.LocalSetup.
using System.Diagnostics;
using IntoChat.OS.LocalSetup;

switch (args)
{
    case ["package-release", .. var pkgArgs]: return await RunUnifiedPackageAsync(pkgArgs, defaultPlatform: null);
    case ["package-dry-run", .. var dryArgs]: return await RunUnifiedPackageAsync(["--dry-run", .. dryArgs], defaultPlatform: null);
    case ["package-msix", .. var msixArgs]: return await RunUnifiedPackageAsync(msixArgs, defaultPlatform: "win-x64");
}

var command = LauncherCommand.Parse(args);
if (command.ImmediateExitCode is { } immediate) { Console.Error.WriteLine(command.Error); return immediate; }
if (command.Kind == LauncherKind.Preflight) { return await Preflight.RunAsync(args, Console.Out, CancellationToken.None); }

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var appHost = Path.Combine(root, "src", "IntoChat.OS.AppHost", "IntoChat.OS.AppHost.csproj");
IReadOnlyList<string> appHostArguments;
switch (command.Kind)
{
    case LauncherKind.Local:
        var launch = await Preflight.PrepareLocalAsync(command, Console.Out, CancellationToken.None);
        if (launch.ExitCode != 0) { return launch.ExitCode; }
        appHostArguments = launch.Arguments;
        break;
    case LauncherKind.Reset:
        appHostArguments = ["do", "reset", .. command.Remaining];
        break;
    case LauncherKind.ConfigFile when !File.Exists(Path.GetFullPath(command.ProfileWord!)):
        Console.Error.WriteLine($"Config file '{Path.GetFullPath(command.ProfileWord!)}' does not exist.");
        return 2;
    default:
        appHostArguments = command.AppHostArguments();
        break;
}

var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(appHost)!, UseShellExecute = false };
StopStaleLocalKernelProcesses();
start.Environment["CodeGraphRefresh"] = "false";
start.ArgumentList.Add("run");
start.ArgumentList.Add("--project");
start.ArgumentList.Add(appHost);
start.ArgumentList.Add("--");
foreach (var argument in appHostArguments) { start.ArgumentList.Add(argument); }

using var appHostProcess = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {appHost}.");
Console.CancelKeyPress += (_, press) => press.Cancel = true;
await appHostProcess.WaitForExitAsync();
return appHostProcess.ExitCode;

static async Task<int> RunUnifiedPackageAsync(string[] forwardedArgs, string? defaultPlatform)
{
    var repoRoot = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
    var packageScript = Path.Combine(repoRoot, "eng", "package.cs");
    var psi = new ProcessStartInfo("dotnet")
    {
        WorkingDirectory = repoRoot,
        UseShellExecute = false,
    };
    psi.ArgumentList.Add("run");
    psi.ArgumentList.Add(packageScript);
    if (defaultPlatform is not null
        && !forwardedArgs.Any(arg => arg.Equals("--platform", StringComparison.OrdinalIgnoreCase)
            || arg.Equals("--rid", StringComparison.OrdinalIgnoreCase)))
    {
        psi.ArgumentList.Add("--platform");
        psi.ArgumentList.Add(defaultPlatform);
    }

    foreach (var arg in forwardedArgs)
    {
        psi.ArgumentList.Add(arg);
    }

    using var process = Process.Start(psi)
        ?? throw new InvalidOperationException($"Could not start dotnet run '{packageScript}'.");
    await process.WaitForExitAsync();
    return process.ExitCode;
}

static void StopStaleLocalKernelProcesses()
{
    foreach (var name in new[] { "IntoChat.OS.Kernel", "IntoChat.OS.AppHost" })
    {
        foreach (var proc in Process.GetProcessesByName(name))
        {
            try
            {
                if (proc.Id != Environment.ProcessId)
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
                // Best-effort cleanup of stale local dev processes holding writer.lock.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }
}
