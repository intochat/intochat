using System.Globalization;
using System.Runtime.CompilerServices;
using DigitalBrain.Modules.Configuration;

namespace IntoChat.OS.LocalSetup;

// UiPort is the AppHost's IntoChatOS:Http:UiPort when a caller already resolved it; null reads it from the probe
// environment, then the port the AppHost binds when nothing sets it.
public sealed record PreflightOptions(LocalModelOptions Model, bool ShellEnabled, string RepositoryRoot, int? UiPort = null);

public sealed record DockerInfo(string OsType, long MemTotalBytes, int Cpus);

public interface IPreflightCheck
{
    Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken);
}

// What one preflight run shares between checks: the probe environment, the options, and the single `docker info` answer.
public sealed class PreflightContext(IProbeEnvironment environment, PreflightOptions options)
{
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(5);
    private static readonly ConditionalWeakTable<HttpMessageHandler, HttpClient> SharedClients = new();
    private Task<DockerInfo?>? _docker;
    private int? _uiPort;

    public IProbeEnvironment Environment { get; } = environment;

    public PreflightOptions Options { get; } = options;

    // The UI port the AppHost serves on (DeploymentProfile.UiPortKey): explicit, else the environment's value, else the default.
    public int UiPort => _uiPort ??= ResolveUiPort();

    public Task<DockerInfo?> DockerInfoAsync(CancellationToken cancellationToken) => _docker ??= LoadDockerInfoAsync(cancellationToken);

    // Null on any transport failure or non-success status; bodies are only returned for success.
    public async Task<string?> GetAsync(Uri uri, CancellationToken cancellationToken)
    {
        var client = SharedClients.GetValue(Environment.Http, static handler => new HttpClient(handler, disposeHandler: false) { Timeout = HttpTimeout });
        try
        {
            using var response = await client.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false) : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private int ResolveUiPort()
    {
        if (Options.UiPort is { } explicitPort) { return explicitPort; }
        var value = Environment.Env(ModuleConfiguration.EnvironmentName(LocalSetupKeys.UiPortKey));
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            ? port
            : LocalSetupKeys.DefaultUiPort;
    }

    private async Task<DockerInfo?> LoadDockerInfoAsync(CancellationToken cancellationToken)
    {
        var result = await Environment.RunAsync("docker", ["info", "--format", "{{.OSType}} {{.MemTotal}} {{.NCPU}}"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0) { return null; }
        var parts = result.StdoutText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var memory)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var cpus))
        {
            return null;
        }
        return new DockerInfo(parts[0].ToLowerInvariant(), memory, cpus);
    }
}
