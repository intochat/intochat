using IntoChat.Sdk.Connectors.Http;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Release.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Hosting;

public sealed record RollingKernelUpgradeReport(
    bool Succeeded,
    bool RolledBack,
    string Summary,
    string? TargetRevision,
    string? PreviousRevision,
    bool OsATouched,
    string[] Steps);

public interface IRollingReplicaOperator
{
    Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
        string repoRoot,
        string revision,
        IReadOnlyList<string> instances,
        CancellationToken ct);

    Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct);

    Task<bool> AwaitInstanceReadyAndScorecardAsync(
        string gatewayBaseUrl,
        string instanceName,
        TimeSpan timeout,
        CancellationToken ct);
}

internal sealed class AspireRollingReplicaOperator(
    IConfiguration configuration,
    IEgress egress,
    ResourceCommandService? commands,
    TimeProvider? timeProvider = null,
    ILogger? logger = null,
    DistributedApplicationModel? appModel = null,
    string? gatewayBaseUrl = null) : IRollingReplicaOperator
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public Task<CandidateVerificationReport> VerifyCandidateAsync(string repoRoot, CancellationToken ct)
        => new CandidateVerifier(configuration, egress, logger).VerifyAsync(repoRoot, ct);

    public Task<IReadOnlyDictionary<string, string>> StageRevisionAsync(
        string repoRoot,
        string revision,
        IReadOnlyList<string> instances,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var buildDir = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot)
            ?? throw new DirectoryNotFoundException("Could not find Release build output directory for IntoChat.Runtime.");
        IReadOnlyDictionary<string, string> staged = StagedKernelStore.StageRevision(repoRoot, revision, buildDir, instances);
        return Task.FromResult(staged);
    }

    public async Task<bool> RestartInstanceAsync(string instanceName, CancellationToken ct)
    {
        if (commands is null)
        {
            return false;
        }

        if (TryResolveDirectReplicaBaseUrl(instanceName) is { } directBaseUrl)
        {
            await DrainReplicaAsync(directBaseUrl, instanceName, ct).ConfigureAwait(false);
        }

        var result = await commands.ExecuteCommandAsync(instanceName, KnownResourceCommands.RestartCommand, ct).ConfigureAwait(false);
        return result.Success;
    }

    public async Task<bool> AwaitInstanceReadyAndScorecardAsync(
        string gatewayBaseUrl,
        string instanceName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var http = egress.Client(CandidateVerificationExtensions.CandidateEgressClient);
        http.Timeout = TimeSpan.FromSeconds(5);
        var deadline = _timeProvider.GetUtcNow() + timeout;
        var readyUrl = $"{gatewayBaseUrl.TrimEnd('/')}{KernelGatewayHosting.InstancePath(instanceName)}";
        var presenceToken = ResolveLoopbackPresenceToken();

        while (_timeProvider.GetUtcNow() <= deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (await ProbeReadyAndScorecardAsync(http, readyUrl, gatewayBaseUrl, instanceName, presenceToken, ct).ConfigureAwait(false))
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), _timeProvider, ct).ConfigureAwait(false);
        }

        return false;
    }

    private async Task DrainReplicaAsync(string directBaseUrl, string instanceName, CancellationToken ct)
    {
        using var http = egress.Client(CandidateVerificationExtensions.CandidateEgressClient);
        http.Timeout = TimeSpan.FromSeconds(5);
        try
        {
            using var drainResp = await http.PostAsync($"{directBaseUrl.TrimEnd('/')}/drain", null, ct).ConfigureAwait(false);
            if (drainResp.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(gatewayBaseUrl))
            {
                await WaitUntilRemovedFromGatewayAsync(http, gatewayBaseUrl, instanceName, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger?.LogDebug(ex, "Pre-restart /drain skipped or timed out for '{InstanceName}'.", instanceName);
        }
    }

    private async Task<bool> ProbeReadyAndScorecardAsync(HttpClient http, string readyUrl, string gwBaseUrl, string instanceName, string? presenceToken, CancellationToken ct)
    {
        try
        {
            using var readyResp = await http.GetAsync(readyUrl, ct).ConfigureAwait(false);
            if ((int)readyResp.StatusCode != 200) { return false; }

            var scorecardBase = TryResolveDirectReplicaBaseUrl(instanceName) ?? gwBaseUrl;
            using var scorecardReq = new HttpRequestMessage(HttpMethod.Get, $"{scorecardBase.TrimEnd('/')}/ai/gi/scorecard");
            if (!string.IsNullOrWhiteSpace(presenceToken))
            {
                scorecardReq.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, presenceToken);
                scorecardReq.Headers.TryAddWithoutValidation(PresenceProof.LegacyHeaderName, presenceToken);
            }

            using var scorecardResp = await http.SendAsync(scorecardReq, ct).ConfigureAwait(false);
            return scorecardResp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger?.LogDebug(ex, "Waiting for {InstanceName} readiness probe at {ReadyUrl}.", instanceName, readyUrl);
            return false;
        }
    }

    private async Task WaitUntilRemovedFromGatewayAsync(HttpClient http, string gwBaseUrl, string instanceName, CancellationToken ct)
    {
        var readyUrl = $"{gwBaseUrl.TrimEnd('/')}{KernelGatewayHosting.InstancePath(instanceName)}";
        var deadline = _timeProvider.GetUtcNow() + KernelGatewayHosting.DrainDelay + TimeSpan.FromSeconds(2);
        while (_timeProvider.GetUtcNow() <= deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (!await IsReadyAtGatewayAsync(http, readyUrl, ct).ConfigureAwait(false))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), _timeProvider, ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool> IsReadyAtGatewayAsync(HttpClient http, string readyUrl, CancellationToken ct)
    {
        try
        {
            using var probe = await http.GetAsync(readyUrl, ct).ConfigureAwait(false);
            return (int)probe.StatusCode == 200;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private string? TryResolveDirectReplicaBaseUrl(string instanceName)
    {
        var resource = appModel?.Resources
            .OfType<IResourceWithEndpoints>()
            .FirstOrDefault(r => string.Equals(r.Name, instanceName, StringComparison.OrdinalIgnoreCase));
        if (resource is null)
        {
            return null;
        }

        foreach (var endpointName in new[] { "http", "https" })
        {
            var annotation = resource.Annotations
                .OfType<EndpointAnnotation>()
                .FirstOrDefault(e => string.Equals(e.Name, endpointName, StringComparison.OrdinalIgnoreCase));
            if (annotation?.AllocatedEndpoint?.UriString is { Length: > 0 } uri)
            {
                return uri.TrimEnd('/');
            }
        }

        return null;
    }

    private string? ResolveLoopbackPresenceToken()
    {
        var configured = configuration[PresenceProof.ConfigurationKey];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var home = SovereignHome.Resolve(configuration);
        var (path, _) = PresenceFile.Locate(key => configuration[key], home.IsInMemory ? null : home.RootPath, home.Requested is not null);
        return PresenceFile.ReadToken(path);
    }
}
