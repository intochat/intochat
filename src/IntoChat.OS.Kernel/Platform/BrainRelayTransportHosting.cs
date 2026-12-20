using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans;

namespace IntoChat.OS.Kernel.Platform;

public static class BrainRelayTransportHosting
{
    public const string HttpClientName = "IntoChatOS.BrainRelay";
    public const string CircleBlobRecipientsHeader = "X-IntoChat-Recipients";
    public const string CircleBlobContentSha256Header = "X-IntoChat-Content-Sha256";

    public static IServiceCollection AddKernelBrainRelayTransport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        ConfigureRelayOptions(services);
        _ = services.AddHttpClient(HttpClientName, static client => client.Timeout = TimeSpan.FromSeconds(60));
        services.TryAddSingleton(TimeProvider.System);
        RegisterDirectoriesAndProviders(services);
        services.TryAddSingleton(BuildSealedTransport);
        services.TryAddSingleton<IBrainTransport>(static sp => sp.GetRequiredService<SealedRelayBrainTransport>());
        services.TryAddSingleton(BuildEnvelopeReceiver);
        services.TryAddSingleton<IBrainEnvelopeReceiver>(static sp => sp.GetRequiredService<BrainEnvelopeReceiver>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BrainRelayPollService>());
        return services;
    }

    private static void ConfigureRelayOptions(IServiceCollection services)
        => _ = services.AddOptions<BrainRelayOptions>()
            .Configure<IServiceProvider>(static (options, sp) => sp.GetService<IConfiguration>()?.GetSection(BrainRelayOptions.SectionName).Bind(options))
            .PostConfigure<IServiceProvider>(static (options, sp) =>
            {
                var explicitPollLoop = sp.GetService<IConfiguration>()?.GetSection(BrainRelayOptions.SectionName)[nameof(BrainRelayOptions.EnablePollLoop)];
                if (!string.IsNullOrWhiteSpace(explicitPollLoop)) { options.EnablePollLoopExplicitlyConfigured = true; }
                if (!options.AutoBindDeviceCredentials || options.RelayBaseUri is not null || sp.GetService<IServiceAssertionSigner>() is { IsConfigured: true }) { return; }
                if (sp.GetService<IDeviceLinkCredentialsProvider>()?.TryGetServerUri() is not { } serverUri) { return; }
                options.RelayBaseUri = serverUri;
                if (!options.EnablePollLoopExplicitlyConfigured) { options.EnablePollLoop = true; }
            });

    private static void RegisterDirectoriesAndProviders(IServiceCollection services)
    {
        services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<IOptions<BrainRelayOptions>>().Value;
            var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
            var capacity = opts.ReplayCacheCapacity > 0 ? opts.ReplayCacheCapacity : BrainEnvelopeReplayCache.DefaultCapacity;
            return new BrainEnvelopeReplayCache(capacity, skew + skew);
        });
        services.TryAddSingleton(static sp => new KernelBrainKeyDirectory(sp, sp.GetService<ICallerAmbient>(), sp.GetService<IOptions<BrainRelayOptions>>()));
        services.TryAddSingleton<IBrainKeyDirectory>(static sp => sp.GetRequiredService<KernelBrainKeyDirectory>());
        services.TryAddSingleton(static sp => new KernelBrainRelayClientProvider(
            sp.GetRequiredService<IHttpClientFactory>(), sp.GetRequiredService<IOptions<BrainRelayOptions>>(),
            sp.GetService<TimeProvider>(), sp.GetService<IServiceAssertionSigner>(), sp.GetService<ICallerAmbient>(),
            sp.GetService<IDeviceLinkCredentialsProvider>(), sp.GetService<ILogger<KernelBrainRelayClientProvider>>()));
        services.TryAddSingleton<IBrainRelayClientProvider>(static sp => sp.GetRequiredService<KernelBrainRelayClientProvider>());
    }

    private static SealedRelayBrainTransport BuildSealedTransport(IServiceProvider sp)
    {
        var opts = sp.GetRequiredService<IOptions<BrainRelayOptions>>().Value;
        var callers = sp.GetRequiredService<ICallerAmbient>();
        var relayProvider = sp.GetRequiredService<KernelBrainRelayClientProvider>();
        var directMesh = sp.GetService<MeshDirectEnvelopeTransport>();
        var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
        BrainId? localBrain = !string.IsNullOrWhiteSpace(opts.LocalBrainId) ? new BrainId(opts.LocalBrainId) : null;
        return new SealedRelayBrainTransport(
            sp.GetRequiredService<IBrainKeySigner>(), sp.GetRequiredService<IBrainKeyDirectory>().GetPinnedKeysAsync, callers,
            (envelope, ct) => RelayWaitAsync(directMesh, relayProvider, envelope, ct).AsTask(),
            (envelope, ct) => PostRelayAsync(directMesh, relayProvider, envelope, ct).AsTask(),
            brain => IsRemoteBrain(brain, directMesh, relayProvider, localBrain, callers),
            localBrain, sp.GetService<TimeProvider>() ?? TimeProvider.System, skew, sp.GetRequiredService<BrainEnvelopeReplayCache>(), IsFriendHandshakeCall);
    }

    private static async ValueTask<BrainEnvelope> RelayWaitAsync(
        MeshDirectEnvelopeTransport? directMesh, KernelBrainRelayClientProvider relayProvider, BrainEnvelope envelope, CancellationToken ct)
    {
        if (directMesh is not null && directMesh.HasDirectMeshRoute(envelope.To)
            && await directMesh.TryDeliverDirectAsync(envelope, ct).ConfigureAwait(false) is { } directReply)
        {
            return directReply;
        }

        var client = relayProvider.TryGetClient()
            ?? throw new InvalidOperationException("Cannot send remote brain envelope: neither a direct :7443 Sovereign Mesh peer route nor IntoChatOS:BrainRelay:RelayBaseUri is configured.");
        return await client.SendAndWaitReplyAsync(envelope, ct).ConfigureAwait(false);
    }

    private static async ValueTask PostRelayAsync(
        MeshDirectEnvelopeTransport? directMesh, KernelBrainRelayClientProvider relayProvider, BrainEnvelope envelope, CancellationToken ct)
    {
        if (directMesh is not null && directMesh.HasDirectMeshRoute(envelope.To)
            && await directMesh.TryDeliverDirectAsync(envelope, ct).ConfigureAwait(false) is not null)
        {
            return;
        }

        var client = relayProvider.TryGetClient()
            ?? throw new InvalidOperationException("Cannot post one-way remote brain envelope: neither a direct :7443 Sovereign Mesh peer route nor IntoChatOS:BrainRelay:RelayBaseUri is configured.");
        await client.SendOneWayAsync(envelope, ct).ConfigureAwait(false);
    }

    private static bool IsRemoteBrain(
        BrainId brain, MeshDirectEnvelopeTransport? directMesh, KernelBrainRelayClientProvider relayProvider, BrainId? localBrain, ICallerAmbient callers)
    {
        if (brain.IsSystem) { return false; }
        var hasDirectP2p = directMesh is not null && directMesh.HasDirectMeshRoute(brain);
        if (!relayProvider.IsConfigured && !hasDirectP2p) { return false; }
        if (localBrain is { } configuredLocal) { return brain != configuredLocal; }
        return callers.Current?.Brain is { IsSystem: false } active && brain != active;
    }

    private static BrainEnvelopeReceiver BuildEnvelopeReceiver(IServiceProvider sp)
    {
        var opts = sp.GetRequiredService<IOptions<BrainRelayOptions>>().Value;
        var directory = sp.GetRequiredService<IBrainKeyDirectory>();
        var kernelDirectory = sp.GetService<KernelBrainKeyDirectory>();
        var skew = opts.MaxClockSkew > TimeSpan.Zero ? opts.MaxClockSkew : BrainEnvelopeSealer.DefaultMaxClockSkew;
        BrainId? localBrain = !string.IsNullOrWhiteSpace(opts.LocalBrainId) ? new BrainId(opts.LocalBrainId) : null;
        Func<BrainId, BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup = kernelDirectory is not null
            ? kernelDirectory.GetPinnedKeysForAsync
            : (_, sender, ct) => directory.GetPinnedKeysAsync(sender, ct);
        Func<BrainId, BrainId, string, CancellationToken, ValueTask<bool>> verifyCallerAccount = kernelDirectory is not null
            ? kernelDirectory.VerifyCallerAccountForAsync
            : static (_, _, _, _) => ValueTask.FromResult(false);
        return new BrainEnvelopeReceiver(
            brain => !brain.IsSystem && (localBrain is null || brain == localBrain.Value),
            sp.GetRequiredService<IBrainKeySigner>(),
            keyLookup,
            sp.GetRequiredService<EdgeAuthority>(),
            (target, call, ct) => ResolveLocalDispatcher(sp).InvokeAsync(target, call, ct),
            (target, call) => ResolveLocalDispatcher(sp).PostAsync(target, call),
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            skew,
            verifyCallerAccount,
            sp.GetRequiredService<BrainEnvelopeReplayCache>(),
            verifyViaOffer: null,
            allowUnpinnedHandshake: IsAllowedUnpinnedFriendHandshake);
    }

    internal static bool IsFriendHandshakeCall(NeuronId target, RuntimeInvocation call, Caller caller)
        => target == FriendsDefaults.Id(target.Brain.Value)
            && string.Equals(call.Method, nameof(IFriends.Accepted), StringComparison.Ordinal)
            && caller.Via is { } via
            && via == FriendsDefaults.Id(caller.Brain.Value);

    internal static bool IsAllowedUnpinnedFriendHandshake(BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderPublicKeys)
    {
        if (request.Target != FriendsDefaults.Id(envelope.To.Value)
            || !string.Equals(request.Call.Method, nameof(IFriends.Accepted), StringComparison.Ordinal)
            || request.ViaProvenance is not { } viaProof
            || viaProof.Via != FriendsDefaults.Id(envelope.From.Value)
            || request.Call.Arguments is not { Length: >= 3 })
        {
            return false;
        }

        try
        {
            if (RuntimeProtocol.Deserialize(request.Call.Arguments[2], typeof(BrainPublicKeys)) is not BrainPublicKeys argPublicKeys) { return false; }
            BrainPublicKeyValidation.ValidateNistP256(argPublicKeys);
            return senderPublicKeys.Matches(argPublicKeys);
        }
        catch (Exception error) when (error is JsonException or CryptographicException or NotSupportedException)
        {
            return false;
        }
    }

    private static OrleansNeuronDispatcher ResolveLocalDispatcher(IServiceProvider services)
        => services.GetService<OrleansNeuronDispatcher>()
            ?? new OrleansNeuronDispatcher(services.GetRequiredService<IGrainFactory>(), services.GetService<IHostedNeuronTypes>());
}
