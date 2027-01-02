using System.Diagnostics;
using IntoChat.Host.Configuration;
using IntoChat.OS.Supervisor.Updates;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Sandbox.Hosting;

namespace IntoChat.OS.Supervisor;

/// <summary>How the supervisor starts the kernel and the shell. Both get the same home folder.</summary>
internal static class SupervisedProcessStart
{
    public static readonly string HomeVariable = IntoChatOSNames.HomeKey.Replace(":", "__", StringComparison.Ordinal);

    /// <summary>Reads the environment and the arguments the kernel gets; <see cref="WithHome"/> keeps the two in agreement.</summary>
    public static SovereignHome ResolveHome(IReadOnlyList<string> kernelArgs)
        => SovereignHome.Resolve(new ConfigurationBuilder().AddEnvironmentVariables().AddCommandLine([.. kernelArgs]).Build());

    /// <summary>
    /// The arguments with the resolved home in place of the given one. An argument comes before the environment,
    /// and the kernel has another working folder, so there a relative home would be another folder.
    /// </summary>
    public static string[] WithHome(IReadOnlyList<string> kernelArgs, SovereignHome home)
    {
        var args = kernelArgs.ToArray();
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i].TrimStart('-', '/');
            if (name.StartsWith(IntoChatOSNames.HomeKey + "=", StringComparison.OrdinalIgnoreCase))
            {
                args[i] = $"--{IntoChatOSNames.HomeKey}={home.ForChildProcess}";
            }
            else if (name != args[i] && name.Equals(IntoChatOSNames.HomeKey, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                args[++i] = home.ForChildProcess;
            }
        }

        return args;
    }

    public static ProcessStartInfo Kernel(
        string kernelExe,
        IReadOnlyList<string> kernelArgs,
        SovereignHome home,
        KernelEndpoints endpoints,
        string presenceHash,
        string? postgresConnectionString)
    {
        var start = new ProcessStartInfo(kernelExe)
        {
            WorkingDirectory = Path.GetDirectoryName(kernelExe) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        start.Environment[HomeVariable] = home.ForChildProcess;
        start.Environment["ASPNETCORE_URLS"] = endpoints.ExplicitUrl ?? "http://127.0.0.1:0";
        start.Environment["INTOCHAT_ENDPOINT_FILE"] = endpoints.EndpointFile;
        start.Environment[PresenceProof.TokenHashEnvironmentVariable] = presenceHash;
        start.Environment[VelopackAppUpdater.UpdaterUrlEnvironmentVariable] = endpoints.UpdaterUrl;
        start.Environment[VelopackAppUpdater.UpdaterTokenEnvironmentVariable] = endpoints.UpdaterToken;
        if (postgresConnectionString is not null)
        {
            start.Environment["IntoChatOS__Storage__Provider"] = "postgres";
            start.Environment["IntoChatOS__Software__postgres__postgres__Enabled"] = "true";
            start.Environment["IntoChatOS__Software__postgres__postgres__ConnectionString"] = postgresConnectionString;
        }

        foreach (var arg in WithHome(kernelArgs, home))
        {
            start.ArgumentList.Add(arg);
        }

        return start;
    }

    public static ProcessStartInfo Shell(string flutterExe, SovereignHome home, string kernelBaseUrl, string presenceToken)
    {
        var start = new ProcessStartInfo(flutterExe)
        {
            WorkingDirectory = Path.GetDirectoryName(flutterExe) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
        };
        start.Environment[HomeVariable] = home.ForChildProcess;
        start.Environment["INTOCHATOS_UI_BASE"] = kernelBaseUrl;
        start.Environment["INTOCHAT_PRESENCE_TOKEN"] = presenceToken;
        return start;
    }
}

internal sealed record KernelEndpoints(string? ExplicitUrl, string EndpointFile, string UpdaterUrl, string UpdaterToken);
