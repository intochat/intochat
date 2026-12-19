using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Execution;

namespace IntoChat.ComputeFabric.Domain.Backends;

public sealed class NvidiaPairClusterBackend : IComputeBackend
{
    public const string PersonalClusterInterface = "wg-personal0";
    public const string EgressClientName = "computefabric.nvidia.pair";
    public static readonly TimeSpan PinTicketLifetime = TimeSpan.FromMinutes(5);
    public const int MaxPinAttempts = 3;

    private readonly Lock _pinGate = new();
    private readonly GpuNamespaceJailManager _jail;
    private readonly LocalPriorityScheduler _scheduler;
    private readonly ThermalBatteryGate _thermalGate;
    private readonly IEgress _egress;
    private readonly TimeProvider _clock;
    private readonly GpuJailTopology _topology;
    private readonly Uri _pairRouterUri;
    private ActivePinState? _activePin;

    public NvidiaPairClusterBackend(
        GpuNamespaceJailManager jail,
        LocalPriorityScheduler scheduler,
        ThermalBatteryGate thermalGate,
        IEgress egress,
        TimeProvider? clock = null,
        GpuJailTopology? topology = null,
        Uri? endpointOverride = null)
    {
        _jail = jail ?? throw new ArgumentNullException(nameof(jail));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _thermalGate = thermalGate ?? throw new ArgumentNullException(nameof(thermalGate));
        _egress = egress ?? throw new ArgumentNullException(nameof(egress));
        _clock = clock ?? TimeProvider.System;
        _topology = topology ?? new GpuJailTopology();
        _pairRouterUri = endpointOverride ?? new Uri($"http://{_topology.JailHostIp}:{_topology.NvidiaPairPort}");
    }

    public ComputeBackendKind Kind => ComputeBackendKind.NvidiaPairCluster;

    public GpuJailProcessSpec BuildNvpairJailSpec(string executablePath = "/usr/bin/nvpair")
        => new(
            WorkerName: "nvpair",
            ExecutablePath: executablePath,
            Arguments: ["serve", "--no-mdns", "--bind", $"{_topology.JailHostIp}:{_topology.NvidiaPairPort.ToString(CultureInfo.InvariantCulture)}", "--interface", PersonalClusterInterface],
            WorkingDirectory: _topology.VerifiedModelsReadOnlyPath,
            EnvironmentVariables: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["NVPAIR_DISABLE_MDNS"] = "1",
                ["NVPAIR_BIND_ADDR"] = $"{_topology.JailHostIp}:{_topology.NvidiaPairPort.ToString(CultureInfo.InvariantCulture)}",
            });

    public NvidiaPairPinTicket BeginPinPairing(string clusterLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clusterLabel);
        var sixDigitPin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        var ticket = new NvidiaPairPinTicket(
            TicketId: Guid.NewGuid().ToString("N"),
            ClusterLabel: clusterLabel.Trim(),
            SixDigitPin: sixDigitPin,
            ExpiresAtUtc: _clock.GetUtcNow() + PinTicketLifetime,
            MaxFailedAttempts: MaxPinAttempts);
        lock (_pinGate) { _activePin = new ActivePinState(ticket, Encoding.ASCII.GetBytes(sixDigitPin)); }
        return ticket;
    }

    public PairedPersonalGpuNode VerifyAndConsumePinPairing(
        Uri wgPersonalPeerUri,
        string candidatePin,
        string[]? advertisedModels = null)
    {
        ArgumentNullException.ThrowIfNull(wgPersonalPeerUri);
        if (!wgPersonalPeerUri.IsAbsoluteUri || wgPersonalPeerUri.Scheme is not ("https" or "http"))
        {
            throw new ArgumentException("NVIDIA PAIR peer endpoint must be an absolute WireGuard URI.", nameof(wgPersonalPeerUri));
        }

        var candidateBytes = Encoding.ASCII.GetBytes((candidatePin ?? string.Empty).Trim());
        var now = _clock.GetUtcNow();
        lock (_pinGate)
        {
            var matchedTicket = ConsumePinTicketLocked(candidateBytes, now);
            return new PairedPersonalGpuNode(
                NodeId: $"pair-{Guid.NewGuid():N}"[..16],
                ClusterLabel: matchedTicket.ClusterLabel,
                WireGuardEndpoint: wgPersonalPeerUri.AbsoluteUri.TrimEnd('/'),
                PairedAtUtc: now,
                AdvertisedModels: advertisedModels ?? []);
        }
    }

    public async ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
    {
        if (!_thermalGate.CanAdmit(ComputePriority.PersonalPairCluster, _scheduler.ActivePolicy, out _, out var reason))
        {
            return new ComputeBackendHealth(Kind, Reachable: false, _pairRouterUri.AbsoluteUri, [], reason);
        }

        try
        {
            using var client = _egress.Client(EgressClientName);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var resp = await client.GetAsync(new Uri(_pairRouterUri, "/v1/models"), cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ComputeBackendHealth(Kind, Reachable: false, _pairRouterUri.AbsoluteUri, [], $"HTTP {(int)resp.StatusCode}");
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            var list = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiModelsListResp);
            return new ComputeBackendHealth(Kind, Reachable: true, _pairRouterUri.AbsoluteUri, list?.Data?.Select(static m => m.Id).ToArray() ?? []);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return new ComputeBackendHealth(Kind, Reachable: false, _pairRouterUri.AbsoluteUri, [], ex.Message);
        }
    }

    public async Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _jail.EnsureNamespaceProvisionedAsync(_topology, ct).ConfigureAwait(false);
        using var lease = await _scheduler.AcquireAsync(ComputePriority.PersonalPairCluster, item.EstimatedVramBytes, ct).ConfigureAwait(false);
        using var client = _egress.Client(EgressClientName);
        using var req = BuildChatRequest(item);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, lease.ExecutionToken).ConfigureAwait(false);
        _ = resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(lease.ExecutionToken).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize(bytes, ComputeBackendOpenAiJsonContext.Default.OpenAiChatResp);
        return new ComputeExecutionResult(
            item.RequestId,
            Kind,
            parsed?.Choices?.FirstOrDefault()?.Message?.Content ?? string.Empty,
            Embeddings: null,
            PromptTokens: parsed?.Usage?.PromptTokens ?? 0,
            CompletionTokens: parsed?.Usage?.CompletionTokens ?? 0);
    }

    public async IAsyncEnumerable<string> StreamTextAsync(
        ComputeWorkItem item,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var result = await ExecuteAsync(item, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(result.OutputText))
        {
            yield return result.OutputText;
        }
    }

    private NvidiaPairPinTicket ConsumePinTicketLocked(byte[] candidateBytes, DateTimeOffset now)
    {
        if (_activePin is null) { throw new CryptographicException("No active NVIDIA PAIR PIN pairing ticket exists."); }
        if (now >= _activePin.Ticket.ExpiresAtUtc) { _activePin = null; throw new CryptographicException("TicketExpired: NVIDIA PAIR 6-digit PIN pairing ticket expired after 5 minutes."); }
        if (_activePin.FailedAttempts >= _activePin.Ticket.MaxFailedAttempts) { _activePin = null; throw new CryptographicException("TicketBurned: NVIDIA PAIR 6-digit PIN ticket invalidated after 3 failed attempts."); }

        if (candidateBytes.Length != 6 || !CryptographicOperations.FixedTimeEquals(candidateBytes, _activePin.ExpectedPinAscii))
        {
            _activePin.FailedAttempts++;
            if (_activePin.FailedAttempts < _activePin.Ticket.MaxFailedAttempts) { throw new CryptographicException("Invalid 6-digit NVIDIA PAIR PIN."); }
            _activePin = null;
            throw new CryptographicException("TicketBurned: NVIDIA PAIR 6-digit PIN ticket permanently burned on 3rd failed attempt.");
        }

        var matched = _activePin.Ticket;
        _activePin = null;
        return matched;
    }

    private HttpRequestMessage BuildChatRequest(ComputeWorkItem item)
    {
        var payload = new OpenAiChatReq(
            Model: item.ModelId,
            Messages: [.. item.Inputs.Select(static i => new OpenAiChatMsg("user", i))],
            MaxTokens: item.MaxTokens,
            Temperature: item.Temperature,
            Stream: false);
        var req = new HttpRequestMessage(HttpMethod.Post, new Uri(_pairRouterUri, "/v1/chat/completions"))
        {
            Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload, ComputeBackendOpenAiJsonContext.Default.OpenAiChatReq)),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return req;
    }

    private sealed class ActivePinState(NvidiaPairPinTicket ticket, byte[] expectedPinAscii)
    {
        public NvidiaPairPinTicket Ticket { get; } = ticket;
        public byte[] ExpectedPinAscii { get; } = expectedPinAscii;
        public int FailedAttempts { get; set; }
    }
}
