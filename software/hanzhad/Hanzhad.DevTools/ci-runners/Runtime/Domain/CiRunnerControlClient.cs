using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Hanzhad.DevTools;

public sealed class CiRunnerControlClient : IDisposable
{
    public const string HttpClientName = "intochat.ci-runners";
    public const string DefaultSocketPath = "/run/ci-runners/api.sock";
    public const string DefaultHttpBaseUrl = "http://127.0.0.1:47291";
    public const string SocketPathConfigKey = "IntoChatOS:Modules:ci-runners:Options:SocketPath";
    public const string HttpEndpointConfigKey = "IntoChatOS:Modules:ci-runners:Options:HttpEndpoint";
    public const string BearerTokenConfigKey = "IntoChatOS:Modules:ci-runners:Options:ApiToken";
    public const string BearerTokenEnvVar = "CI_RUNNERS_API_TOKEN";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _baseUri;
    private readonly Func<string?> _bearerTokenProvider;
    private readonly Func<string, string[], CancellationToken, Task<(int ExitCode, string Detail, string? Output)>> _processRunner;
    private readonly string _cliBinary;

    public CiRunnerControlClient(
        IConfiguration? configuration = null, HttpMessageHandler? handler = null, string? socketPath = null,
        string? httpEndpoint = null, Func<string?>? bearerTokenProvider = null,
        Func<string, string[], CancellationToken, Task<(int ExitCode, string Detail, string? Output)>>? processRunner = null,
        string cliBinary = "ci-runners", IHttpClientFactory? httpClientFactory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cliBinary);
        _processRunner = processRunner ?? RunProcessAsync;
        var trimmedCli = cliBinary.Trim();
        _cliBinary = string.Equals(trimmedCli, "ci-runners", StringComparison.OrdinalIgnoreCase)
            ? (configuration?["IntoChatOS:Modules:ci-runners:Options:BinaryPath"] ?? Environment.GetEnvironmentVariable("CI_RUNNERS_BIN") ?? trimmedCli)
            : trimmedCli;

        var resolvedSocket = socketPath ?? configuration?[SocketPathConfigKey] ?? Environment.GetEnvironmentVariable("CI_RUNNERS_SOCKET") ?? DefaultSocketPath;
        var resolvedHttp = httpEndpoint ?? configuration?[HttpEndpointConfigKey] ?? Environment.GetEnvironmentVariable("CI_RUNNERS_HTTP_URL") ?? DefaultHttpBaseUrl;
        _bearerTokenProvider = bearerTokenProvider ?? (() => configuration?[BearerTokenConfigKey] ?? Environment.GetEnvironmentVariable(BearerTokenEnvVar));
        (_httpClient, _ownsHttpClient, _baseUri) = CreateClientAndBaseUri(handler, httpClientFactory, resolvedSocket, resolvedHttp);
    }

    public async Task<CiRunnerPoolSnapshot> GetStatusAsync(bool tokenUnlockedInRam, string[]? fallbackRepositories = null, CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/v2/status");
            using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            _ = resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException or TaskCanceledException or JsonException)
        {
            if (ct.IsCancellationRequested) { throw; }
            return BuildOfflineSnapshot(tokenUnlockedInRam, fallbackRepositories, ex.Message);
        }
    }

    public async Task<CiRunnerPoolSnapshot> PauseAsync(string? reason, bool tokenUnlockedInRam, string[]? fallbackRepositories = null, CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, "/v2/pause");
        var body = JsonSerializer.Serialize(new CiRunnerPauseWireRequest(string.IsNullOrWhiteSpace(reason) ? "operator_pause" : reason.Trim()), CiRunnerWireJsonContext.Default.CiRunnerPauseWireRequest);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json) ? await GetStatusAsync(tokenUnlockedInRam, fallbackRepositories, ct).ConfigureAwait(false) : ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
    }

    public async Task<CiRunnerPoolSnapshot> ResumeAsync(bool tokenUnlockedInRam, string[]? fallbackRepositories = null, CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, "/v2/resume");
        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json) ? await GetStatusAsync(tokenUnlockedInRam, fallbackRepositories, ct).ConfigureAwait(false) : ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
    }

    public async Task<string> ReadLogsAsync(string podOrJobId, int tailLines = 200, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(podOrJobId);
        var path = string.Create(CultureInfo.InvariantCulture, $"/v2/logs?pod={Uri.EscapeDataString(podOrJobId.Trim())}&tail={Math.Clamp(tailLines, 1, 5000)}");
        using var req = CreateRequest(HttpMethod.Get, path);
        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    public async Task<string> RunDoctorJsonAsync(CancellationToken ct = default)
    {
        var (exitCode, detail, output) = await TryRunDoctorCliAsync(_cliBinary, ["doctor", "--json"], ct).ConfigureAwait(false);
        if (output is not null) { return output; }
        if (OperatingSystem.IsWindows())
        {
            var (_, dockerDetail, dockerOutput) = await TryRunDoctorCliAsync("docker", ["exec", "ci-runners", "ci-runners", "doctor", "--json"], ct).ConfigureAwait(false);
            if (dockerOutput is not null) { return dockerOutput; }
            if (!string.IsNullOrWhiteSpace(dockerDetail)) { detail = string.IsNullOrWhiteSpace(detail) ? dockerDetail : $"{detail}; docker fallback: {dockerDetail}"; }
        }

        return JsonSerializer.Serialize(new CiRunnerDoctorFallbackWire(false, exitCode, detail), CiRunnerWireJsonContext.Default.CiRunnerDoctorFallbackWire);
    }

    public static CiRunnerPoolSnapshot ParseStatusJson(string json, bool tokenUnlockedInRam = false, string[]? fallbackRepositories = null)
    {
        var parsed = JsonSerializer.Deserialize(json, CiRunnerWireJsonContext.Default.CiRunnerStatusWire)
            ?? throw new JsonException("ci-runners /v2/status returned null JSON.");
        var tiers = MapTiers(parsed.Tiers);
        var pods = MapPods(parsed.Pods);
        var repos = parsed.Repositories is { Length: > 0 } ? parsed.Repositories : (fallbackRepositories ?? []);
        return new CiRunnerPoolSnapshot(
            parsed.SchemaVersion > 0 ? parsed.SchemaVersion : 2, true, parsed.Paused, parsed.TokenUnlocked || tokenUnlockedInRam,
            string.IsNullOrWhiteSpace(parsed.IsolationBackend) ? "kata" : parsed.IsolationBackend!,
            Math.Max(0L, parsed.CacheBytes), Math.Max(0L, parsed.MemoryAvailableMiB), Math.Max(0.0, parsed.LoadAverage1m),
            repos, tiers, pods, parsed.LastError);
    }

    public static CiRunnerPoolSnapshot BuildOfflineSnapshot(bool tokenUnlockedInRam, string[]? repositories = null, string? lastError = null)
        => new(2, false, false, tokenUnlockedInRam, "offline", 0, 0, 0.0, repositories ?? [], DefaultTierBudgets(), [], lastError);

    public static CiRunnerTierBudget[] DefaultTierBudgets() =>
    [
        new(CiRunnerSlotTier.Little, 2, 0, 0, 4096),
        new(CiRunnerSlotTier.Big, 1, 0, 0, 12288),
        new(CiRunnerSlotTier.Mega, 1, 0, 0, 24576),
    ];

    public void Dispose()
    {
        if (_ownsHttpClient) { _httpClient.Dispose(); }
    }

    private static (HttpClient Client, bool Owns, string BaseUri) CreateClientAndBaseUri(
        HttpMessageHandler? handler, IHttpClientFactory? httpClientFactory, string resolvedSocket, string resolvedHttp)
    {
        if (handler is not null) { return (new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(5) }, true, resolvedHttp.TrimEnd('/')); }
        if (!OperatingSystem.IsWindows() && File.Exists(resolvedSocket))
        {
            return (CreateUnixSocketHttpClient(resolvedSocket), true, "http://localhost");
        }

        if (httpClientFactory is not null) { return (httpClientFactory.CreateClient(HttpClientName), false, resolvedHttp.TrimEnd('/')); }
        return (new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromMilliseconds(1500) }, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(3) }, true, resolvedHttp.TrimEnd('/'));
    }

    private static HttpClient CreateUnixSocketHttpClient(string socketPath)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try { await sock.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false); return new NetworkStream(sock, ownsSocket: true); }
                catch { sock.Dispose(); throw; }
            },
        };
        return new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(5) };
    }

    private async Task<(int ExitCode, string Detail, string? Output)> TryRunDoctorCliAsync(string command, string[] args, CancellationToken ct)
    {
        try
        {
            return await _processRunner(command, args, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return (127, ex.Message, null); }
    }

    private static async Task<(int ExitCode, string Detail, string? Output)> RunProcessAsync(string command, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(command)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }
        using var proc = Process.Start(psi);
        if (proc is null) { return (127, $"Failed to start '{command}'.", null); }
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout)
            ? (0, string.Empty, stdout.Trim())
            : (proc.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim(), null);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var req = new HttpRequestMessage(method, $"{_baseUri}{relativePath}");
        var token = _bearerTokenProvider();
        if (!string.IsNullOrWhiteSpace(token)) { req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim()); }
        return req;
    }

    private static CiRunnerTierBudget[] MapTiers(CiRunnerTierWire[]? raw)
    {
        var tiers = (raw ?? []).Select(static t => new CiRunnerTierBudget(
            ParseTier(t.Tier), Math.Max(0, t.ConfiguredSlots), Math.Max(0, t.ActivePods), Math.Max(0, t.QueuedJobs), Math.Max(0, t.MemoryLimitMiB))).ToArray();
        return tiers.Length == 0 ? DefaultTierBudgets() : tiers;
    }

    private static CiRunnerPodStatus[] MapPods(CiRunnerPodWire[]? raw)
        => (raw ?? []).Where(static p => !string.IsNullOrWhiteSpace(p.PodId)).Select(static p => new CiRunnerPodStatus(
            p.PodId!, ParseTier(p.Tier), ParsePodState(p.State), p.Repository, p.WorkflowJobName, p.RunId, p.StartedAtUtc, p.InnerDockerActive)).ToArray();

    private static CiRunnerSlotTier ParseTier(string? raw) => raw?.Trim().ToLowerInvariant() switch { "big" => CiRunnerSlotTier.Big, "mega" => CiRunnerSlotTier.Mega, _ => CiRunnerSlotTier.Little };

    private static CiRunnerPodState ParsePodState(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "booting" or "starting" => CiRunnerPodState.Booting,
        "running" or "running_job" or "runningjob" or "busy" => CiRunnerPodState.RunningJob,
        "draining" => CiRunnerPodState.Draining,
        "paused" => CiRunnerPodState.Paused,
        "faulted" or "failed" or "error" => CiRunnerPodState.Faulted,
        _ => CiRunnerPodState.Idle,
    };
}
