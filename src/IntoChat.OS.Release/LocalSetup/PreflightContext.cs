using System.Globalization;
using DigitalBrain.Modules.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.LocalSetup;

public sealed record PreflightOptions(LocalModelOptions Model, bool ShellEnabled, string RepositoryRoot, int? UiPort = null);

public sealed record DockerInfo(string OsType, long MemTotalBytes, int Cpus);

public interface IPreflightCheck
{
    Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken);
}

public sealed class PreflightContext(IProbeEnvironment environment, PreflightOptions options, IHttpClientFactory? httpClientFactory = null)
{
    public const string ProbeHttpClientName = "IntoChat.OS.Release.Preflight";
    public const string PullHttpClientName = "IntoChat.OS.Release.PreflightPull";

    private static readonly Lazy<IHttpClientFactory> DefaultFactory = new(BuildHttpClientFactory);
    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory ?? DefaultFactory.Value;
    private Task<DockerInfo?>? _docker;
    private int? _uiPort;

    public IProbeEnvironment Environment { get; } = environment;
    public PreflightOptions Options { get; } = options;
    public int UiPort => _uiPort ??= ResolveUiPort();

    internal IHttpClientFactory HttpClientFactory => _httpClientFactory;

    public Task<DockerInfo?> DockerInfoAsync(CancellationToken cancellationToken)
        => _docker ??= LoadDockerInfoAsync(cancellationToken);

    public async Task<string?> GetAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendGetAsync(uri, cancellationToken).ConfigureAwait(false);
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

    private Task<HttpResponseMessage> SendGetAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (Environment is SystemProbeEnvironment)
        {
            return _httpClientFactory.CreateClient(ProbeHttpClientName).GetAsync(uri, cancellationToken);
        }

        using var invoker = new HttpMessageInvoker(Environment.Http, disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        return invoker.SendAsync(request, cancellationToken);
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

    private static IHttpClientFactory BuildHttpClientFactory()
    {
        var services = new ServiceCollection();
        services.AddHttpClient(ProbeHttpClientName, static c => c.Timeout = TimeSpan.FromSeconds(5));
        services.AddHttpClient(PullHttpClientName, static c => c.Timeout = Timeout.InfiniteTimeSpan);
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
    }
}
