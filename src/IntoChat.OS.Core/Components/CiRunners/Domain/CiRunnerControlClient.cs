using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Configuration;

namespace IntoChat.CiRunners;

/// <summary>
/// AOT-safe HTTP / Unix-domain-socket client for <c>hanzhad/self-hosted-ci-runners</c> Control API v2
/// (<c>/v2/status</c>, <c>/v2/pause</c>, <c>/v2/resume</c>, <c>/v2/logs</c>) over <c>/run/ci-runners/api.sock</c>
/// or <c>http://127.0.0.1:47291</c> with Bearer authentication, plus <c>ci-runners doctor --json</c> CLI fallback.
/// </summary>
public sealed class CiRunnerControlClient : IDisposable
{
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
    private readonly IProcessRunner _processes;
    private readonly string _cliBinary;

    public CiRunnerControlClient(
        IConfiguration? configuration = null,
        HttpMessageHandler? handler = null,
        string? socketPath = null,
        string? httpEndpoint = null,
        Func<string?>? bearerTokenProvider = null,
        IProcessRunner? processes = null,
        string cliBinary = "ci-runners")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cliBinary);
        _processes = processes ?? new SystemProcessRunner();
        var trimmedCli = cliBinary.Trim();
        _cliBinary = string.Equals(trimmedCli, "ci-runners", StringComparison.OrdinalIgnoreCase)
            ? (PinVaultBinaryResolver.ResolveCompanionExecutable("ci-runners", configuration) ?? trimmedCli)
            : trimmedCli;

        var resolvedSocket = socketPath
            ?? configuration?[SocketPathConfigKey]
            ?? Environment.GetEnvironmentVariable("CI_RUNNERS_SOCKET")
            ?? DefaultSocketPath;
        var resolvedHttp = httpEndpoint
            ?? configuration?[HttpEndpointConfigKey]
            ?? Environment.GetEnvironmentVariable("CI_RUNNERS_HTTP_URL")
            ?? DefaultHttpBaseUrl;

        _bearerTokenProvider = bearerTokenProvider ?? (() =>
            configuration?[BearerTokenConfigKey]
            ?? Environment.GetEnvironmentVariable(BearerTokenEnvVar));

        if (handler is not null)
        {
            _httpClient = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(5) };
            _ownsHttpClient = true;
            _baseUri = resolvedHttp.TrimEnd('/');
        }
        else if (!OperatingSystem.IsWindows() && File.Exists(resolvedSocket))
        {
            var socketsHandler = new SocketsHttpHandler
            {
                ConnectCallback = async (_, ct) =>
                {
                    var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    try
                    {
                        await sock.ConnectAsync(new UnixDomainSocketEndPoint(resolvedSocket), ct).ConfigureAwait(false);
                        return new NetworkStream(sock, ownsSocket: true);
                    }
                    catch
                    {
                        sock.Dispose();
                        throw;
                    }
                },
            };
            _httpClient = new HttpClient(socketsHandler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(5) };
            _ownsHttpClient = true;
            _baseUri = "http://localhost";
        }
        else
        {
            var tcpHandler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromMilliseconds(1500) };
            _httpClient = new HttpClient(tcpHandler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(3) };
            _ownsHttpClient = true;
            _baseUri = resolvedHttp.TrimEnd('/');
        }
    }

    public async Task<CiRunnerPoolSnapshot> GetStatusAsync(
        bool tokenUnlockedInRam,
        string[]? fallbackRepositories = null,
        CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Get, "/v2/status");
            using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException or TaskCanceledException or JsonException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }

            return BuildOfflineSnapshot(tokenUnlockedInRam, fallbackRepositories, ex.Message);
        }
    }

    public async Task<CiRunnerPoolSnapshot> PauseAsync(
        string? reason,
        bool tokenUnlockedInRam,
        string[]? fallbackRepositories = null,
        CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, "/v2/pause");
        var body = JsonSerializer.Serialize(
            new CiRunnerPauseWireRequest(string.IsNullOrWhiteSpace(reason) ? "operator_pause" : reason.Trim()),
            CiRunnerWireJsonContext.Default.CiRunnerPauseWireRequest);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? await GetStatusAsync(tokenUnlockedInRam, fallbackRepositories, ct).ConfigureAwait(false)
            : ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
    }

    public async Task<CiRunnerPoolSnapshot> ResumeAsync(
        bool tokenUnlockedInRam,
        string[]? fallbackRepositories = null,
        CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, "/v2/resume");
        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? await GetStatusAsync(tokenUnlockedInRam, fallbackRepositories, ct).ConfigureAwait(false)
            : ParseStatusJson(json, tokenUnlockedInRam, fallbackRepositories);
    }

    public async Task<string> ReadLogsAsync(string podOrJobId, int tailLines = 200, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(podOrJobId);
        var clamped = Math.Clamp(tailLines, 1, 5000);
        var encoded = Uri.EscapeDataString(podOrJobId.Trim());
        var path = string.Create(CultureInfo.InvariantCulture, $"/v2/logs?pod={encoded}&tail={clamped}");

        using var req = CreateRequest(HttpMethod.Get, path);
        using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    public async Task<string> RunDoctorJsonAsync(CancellationToken ct = default)
    {
        string primaryDetail;
        var primaryExitCode = 127;
        try
        {
            var res = await _processes.RunAsync(
                _cliBinary,
                ["doctor", "--json"],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);

            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.Output))
            {
                return res.Output.Trim();
            }

            primaryExitCode = res.ExitCode;
            primaryDetail = res.Detail;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            primaryDetail = ex.Message;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var dockerRes = await _processes.RunAsync(
                    "docker",
                    ["exec", "ci-runners", "ci-runners", "doctor", "--json"],
                    AppContext.BaseDirectory,
                    environment: null,
                    ct).ConfigureAwait(false);

                if (dockerRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(dockerRes.Output))
                {
                    return dockerRes.Output.Trim();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                primaryDetail = string.IsNullOrWhiteSpace(primaryDetail)
                    ? ex.Message
                    : $"{primaryDetail}; docker fallback: {ex.Message}";
            }
        }

        return JsonSerializer.Serialize(
            new CiRunnerDoctorFallbackWire(Ok: false, ExitCode: primaryExitCode, Detail: primaryDetail),
            CiRunnerWireJsonContext.Default.CiRunnerDoctorFallbackWire);
    }

    public static CiRunnerPoolSnapshot ParseStatusJson(
        string json,
        bool tokenUnlockedInRam = false,
        string[]? fallbackRepositories = null)
    {
        var parsed = JsonSerializer.Deserialize(json, CiRunnerWireJsonContext.Default.CiRunnerStatusWire)
            ?? throw new JsonException("ci-runners /v2/status returned null JSON.");

        var tiers = (parsed.Tiers ?? [])
            .Select(static t => new CiRunnerTierBudget(
                Tier: ParseTier(t.Tier),
                ConfiguredSlots: Math.Max(0, t.ConfiguredSlots),
                ActivePods: Math.Max(0, t.ActivePods),
                QueuedJobs: Math.Max(0, t.QueuedJobs),
                MemoryLimitMiB: Math.Max(0, t.MemoryLimitMiB)))
            .ToArray();

        if (tiers.Length == 0)
        {
            tiers = DefaultTierBudgets();
        }

        var pods = (parsed.Pods ?? [])
            .Where(static p => !string.IsNullOrWhiteSpace(p.PodId))
            .Select(static p => new CiRunnerPodStatus(
                PodId: p.PodId!,
                Tier: ParseTier(p.Tier),
                State: ParsePodState(p.State),
                Repository: p.Repository,
                WorkflowJobName: p.WorkflowJobName,
                RunId: p.RunId,
                StartedAtUtc: p.StartedAtUtc,
                InnerDockerActive: p.InnerDockerActive))
            .ToArray();

        var repos = parsed.Repositories is { Length: > 0 }
            ? parsed.Repositories
            : (fallbackRepositories ?? []);

        return new CiRunnerPoolSnapshot(
            SchemaVersion: parsed.SchemaVersion > 0 ? parsed.SchemaVersion : 2,
            DaemonReachable: true,
            Paused: parsed.Paused,
            TokenUnlockedInRam: parsed.TokenUnlocked || tokenUnlockedInRam,
            IsolationBackend: string.IsNullOrWhiteSpace(parsed.IsolationBackend) ? "kata" : parsed.IsolationBackend!,
            CacheBytes: Math.Max(0L, parsed.CacheBytes),
            MemoryAvailableMiB: Math.Max(0L, parsed.MemoryAvailableMiB),
            LoadAverage1m: Math.Max(0.0, parsed.LoadAverage1m),
            MonitoredRepositories: repos,
            Tiers: tiers,
            Pods: pods,
            LastError: parsed.LastError);
    }

    public static CiRunnerPoolSnapshot BuildOfflineSnapshot(
        bool tokenUnlockedInRam,
        string[]? repositories = null,
        string? lastError = null)
        => new(
            SchemaVersion: 2,
            DaemonReachable: false,
            Paused: false,
            TokenUnlockedInRam: tokenUnlockedInRam,
            IsolationBackend: "offline",
            CacheBytes: 0,
            MemoryAvailableMiB: 0,
            LoadAverage1m: 0.0,
            MonitoredRepositories: repositories ?? [],
            Tiers: DefaultTierBudgets(),
            Pods: [],
            LastError: lastError);

    public static CiRunnerTierBudget[] DefaultTierBudgets() =>
    [
        new(CiRunnerSlotTier.Little, ConfiguredSlots: 2, ActivePods: 0, QueuedJobs: 0, MemoryLimitMiB: 4096),
        new(CiRunnerSlotTier.Big, ConfiguredSlots: 1, ActivePods: 0, QueuedJobs: 0, MemoryLimitMiB: 12288),
        new(CiRunnerSlotTier.Mega, ConfiguredSlots: 1, ActivePods: 0, QueuedJobs: 0, MemoryLimitMiB: 24576),
    ];

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var req = new HttpRequestMessage(method, $"{_baseUri}{relativePath}");
        var token = _bearerTokenProvider();
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        }

        return req;
    }

    private static CiRunnerSlotTier ParseTier(string? raw)
        => raw?.Trim().ToLowerInvariant() switch
        {
            "big" => CiRunnerSlotTier.Big,
            "mega" => CiRunnerSlotTier.Mega,
            _ => CiRunnerSlotTier.Little,
        };

    private static CiRunnerPodState ParsePodState(string? raw)
        => raw?.Trim().ToLowerInvariant() switch
        {
            "booting" or "starting" => CiRunnerPodState.Booting,
            "running" or "running_job" or "runningjob" or "busy" => CiRunnerPodState.RunningJob,
            "draining" => CiRunnerPodState.Draining,
            "paused" => CiRunnerPodState.Paused,
            "faulted" or "failed" or "error" => CiRunnerPodState.Faulted,
            _ => CiRunnerPodState.Idle,
        };
}

internal sealed record CiRunnerPauseWireRequest(
    [property: JsonPropertyName("reason")] string Reason);

internal sealed record CiRunnerDoctorFallbackWire(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("exit_code")] int ExitCode,
    [property: JsonPropertyName("detail")] string Detail);

internal sealed record CiRunnerStatusWire(
    [property: JsonPropertyName("schema_version")] int SchemaVersion = 2,
    [property: JsonPropertyName("paused")] bool Paused = false,
    [property: JsonPropertyName("token_unlocked")] bool TokenUnlocked = false,
    [property: JsonPropertyName("isolation_backend")] string? IsolationBackend = null,
    [property: JsonPropertyName("cache_bytes")] long CacheBytes = 0,
    [property: JsonPropertyName("memory_available_mib")] long MemoryAvailableMiB = 0,
    [property: JsonPropertyName("load_average_1m")] double LoadAverage1m = 0.0,
    [property: JsonPropertyName("repositories")] string[]? Repositories = null,
    [property: JsonPropertyName("tiers")] CiRunnerTierWire[]? Tiers = null,
    [property: JsonPropertyName("pods")] CiRunnerPodWire[]? Pods = null,
    [property: JsonPropertyName("last_error")] string? LastError = null);

internal sealed record CiRunnerTierWire(
    [property: JsonPropertyName("tier")] string? Tier = null,
    [property: JsonPropertyName("configured_slots")] int ConfiguredSlots = 0,
    [property: JsonPropertyName("active_pods")] int ActivePods = 0,
    [property: JsonPropertyName("queued_jobs")] int QueuedJobs = 0,
    [property: JsonPropertyName("memory_limit_mib")] int MemoryLimitMiB = 0);

internal sealed record CiRunnerPodWire(
    [property: JsonPropertyName("pod_id")] string? PodId = null,
    [property: JsonPropertyName("tier")] string? Tier = null,
    [property: JsonPropertyName("state")] string? State = null,
    [property: JsonPropertyName("repository")] string? Repository = null,
    [property: JsonPropertyName("workflow_job_name")] string? WorkflowJobName = null,
    [property: JsonPropertyName("run_id")] long? RunId = null,
    [property: JsonPropertyName("started_at_utc")] DateTimeOffset? StartedAtUtc = null,
    [property: JsonPropertyName("inner_docker_active")] bool InnerDockerActive = false);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(CiRunnerPauseWireRequest))]
[JsonSerializable(typeof(CiRunnerDoctorFallbackWire))]
[JsonSerializable(typeof(CiRunnerStatusWire))]
[JsonSerializable(typeof(CiRunnerTierWire))]
[JsonSerializable(typeof(CiRunnerTierWire[]))]
[JsonSerializable(typeof(CiRunnerPodWire))]
[JsonSerializable(typeof(CiRunnerPodWire[]))]
internal sealed partial class CiRunnerWireJsonContext : JsonSerializerContext;
