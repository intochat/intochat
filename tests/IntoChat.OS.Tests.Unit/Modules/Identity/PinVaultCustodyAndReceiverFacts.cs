using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Identity;

public sealed class PinVaultCustodyAndReceiverFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CustodyEnvelopeWrapper_WrapsUnwrapsAndRejectsTamperOrWrongHardwareKey()
    {
        using var custody = new EphemeralRamMasterKeyCustody();
        var wrapper = new CustodyEnvelopeWrapper(custody);
        var opensslCiphertext = Encoding.UTF8.GetBytes("Salted__12345678\x01\x02\x03\x04pin-vault3-inner-ciphertext");

        using var wrapIn = new MemoryStream(opensslCiphertext);
        using var wrapOut = new MemoryStream();
        await wrapper.WrapStreamAsync(wrapIn, wrapOut, Ct);

        var wrapped = wrapOut.ToArray();
        Assert.True(wrapped.Length > opensslCiphertext.Length);
        Assert.Equal("ICPV1", Encoding.ASCII.GetString(wrapped.AsSpan(0, 5)));
        Assert.NotEqual(opensslCiphertext, wrapped);

        using var unwrapIn = new MemoryStream(wrapped);
        using var unwrapOut = new MemoryStream();
        await wrapper.UnwrapStreamAsync(unwrapIn, unwrapOut, Ct);
        Assert.Equal(opensslCiphertext, unwrapOut.ToArray());

        // Single-bit tamper fails AEAD authentication with zero payload output.
        var tampered = wrapped.ToArray();
        tampered[^1] ^= 0x01;
        using var badIn = new MemoryStream(tampered);
        using var badOut = new MemoryStream();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => wrapper.UnwrapStreamAsync(badIn, badOut, Ct));
        Assert.Equal(0, badOut.Length);

        // Different hardware custody fails unwrap.
        using var otherCustody = new EphemeralRamMasterKeyCustody();
        var otherWrapper = new CustodyEnvelopeWrapper(otherCustody);
        using var wrongKeyIn = new MemoryStream(wrapped);
        using var wrongKeyOut = new MemoryStream();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => otherWrapper.UnwrapStreamAsync(wrongKeyIn, wrongKeyOut, Ct));
        Assert.Equal(0, wrongKeyOut.Length);
    }

    [Fact]
    public async Task PinVaultCliLauncher_RunsLightweightCustodyWrapAndFailsClosedOnTamperOrInvalidArgs()
    {
        var fastKdf = PortableCustodyKdfParameters.ForTesting(8_192, 1, 1);
        var token = new DeterministicFido2Token(RandomNumberGenerator.GetBytes(32));
        var tempRoot = Path.Combine(AppContext.BaseDirectory, $"pv-cli-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            const string Passphrase = "sovereign-portable-pinvault-test!";
            var headerJson = PortableFido2Argon2Custody.EnrollNew(
                Passphrase,
                fastKdf,
                token,
                enforceProductionFloor: false).SerializeHeaderJson();
            await File.WriteAllTextAsync(Path.Combine(tempRoot, "custody.icp2"), headerJson, Ct);

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyLocal,
                    [IntoChatOSNames.HomeKey] = tempRoot,
                    [IntoChatOSNames.MasterKeyConfigurationKey] = "unit-test-master-key-32-bytes-ok!",
                })
                .Build();

            var payload = Encoding.UTF8.GetBytes("Salted__abcdefg-pin-vault-payload");
            using var wrapIn = new MemoryStream(payload);
            using var wrapOut = new MemoryStream();
            var wrapExit = await PinVaultCliLauncher.RunCustodyWrapAsync(["--custody-wrap", "wrap"], wrapIn, wrapOut, config, Ct);
            Assert.Equal(0, wrapExit);

            var wrapped = wrapOut.ToArray();
            using var unwrapIn = new MemoryStream(wrapped);
            using var unwrapOut = new MemoryStream();
            var unwrapExit = await PinVaultCliLauncher.RunCustodyWrapAsync(["unwrap"], unwrapIn, unwrapOut, config, Ct);
            Assert.Equal(0, unwrapExit);
            Assert.Equal(payload, unwrapOut.ToArray());

            // Tampered input returns non-zero with 0 bytes written to stdout.
            var tampered = wrapped.ToArray();
            tampered[^5] ^= 0xFF;
            using var badIn = new MemoryStream(tampered);
            using var badOut = new MemoryStream();
            var badExit = await PinVaultCliLauncher.RunCustodyWrapAsync(["--custody-wrap", "unwrap"], badIn, badOut, config, Ct);
            Assert.NotEqual(0, badExit);
            Assert.Equal(0, badOut.Length);

            // Unknown subcommand exits 64.
            using var emptyIn = new MemoryStream();
            using var emptyOut = new MemoryStream();
            Assert.Equal(64, await PinVaultCliLauncher.RunCustodyWrapAsync(["--custody-wrap", "bogus"], emptyIn, emptyOut, config, Ct));

            // Sovereign topology without hardware custody fails closed.
            var sovereignNoHw = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                })
                .Build();
            using var sovIn = new MemoryStream(payload);
            using var sovOut = new MemoryStream();
            Assert.Equal(69, await PinVaultCliLauncher.RunCustodyWrapAsync(["wrap"], sovIn, sovOut, sovereignNoHw, Ct));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task PinnedSecretReceiverServer_StreamsStdinIntoLockedRamAndResolvesViaVaultAndConnectionBinder()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        var tempRoot = Path.Combine(AppContext.BaseDirectory, $"pv-recv-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var home = new SovereignHome(SovereignPersistenceMode.InstalledMainOs, tempRoot, IsInMemory: false, MasterKeyCustodyKind.Tpm);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IntoChatOSNames.HomeKey] = tempRoot,
                })
                .Build();

            var endpoint = PinVaultReceiverEndpoint.Resolve(config, home);
            Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), endpoint.Address, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/tmp", endpoint.Address, StringComparison.OrdinalIgnoreCase);

            using var receiverVault = new PinnedSecretReceiverVault();
            await using var server = new PinVaultReceiverServer(receiverVault, endpoint, retryOnLiveContention: false);
            await server.StartAsync(Ct);

            try
            {
                const string secretValue = "ghp_super_secret_pinvault_token_12345";
                using var stdin = new MemoryStream(Encoding.UTF8.GetBytes(secretValue));
                await PinVaultReceiverClient.SendFromStreamAsync("github-pat", stdin, endpoint, Ct);

                Assert.True(receiverVault.IsUnlockedInRam("github-pat"));
                Assert.Equal(["github-pat"], receiverVault.GetUnlockedEntryNames());

                var resolved = await receiverVault.ResolveAsync(new VaultSecretRef("pinvault://github-pat"), Ct);
                Assert.Equal(secretValue, resolved);

                // Invalid entry name rejected.
                using var badStdin = new MemoryStream("abc"u8.ToArray());
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    PinVaultReceiverClient.SendFromStreamAsync("../escape", badStdin, endpoint, Ct));

                // Coexists with OnePasswordCredentialVault without scheme collision in SecretsBackendHosting + LocalVaultPort + ConnectionSecretBinder.
                var services = new ServiceCollection();
                var custody = new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32));
                services.AddSingleton<IMasterKeyCustody>(custody);
                services.AddSingleton<IConfiguration>(config);
                services.AddSingleton(receiverVault);
                services.AddSingleton<ICredentialVault>(receiverVault);
                services.AddOnePasswordCredentialVault(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        [OnePasswordConnectOptions.SectionName + ":Host"] = "http://localhost:18080",
                        [OnePasswordConnectOptions.SectionName + ":Token"] = "test-op-jwt",
                    })
                    .Build());
                services.AddPinVaultCredentialVault(config);
                await using var sp = services.BuildServiceProvider();

                await using var os = TestOS.Local(o => o.Services = sp);
                os.Register<VaultNeuron>();

                var port = new LocalVaultPort(
                    (_, fullKey) =>
                    {
                        var sep = fullKey.IndexOf('/', StringComparison.Ordinal);
                        return os.Get<IVault>(new NeuronId(new BrainId(fullKey[..sep]), IVault.Type, fullKey[(sep + 1)..]));
                    },
                    custody,
                    edge: os.Edge,
                    callers: os.Callers,
                    externalResolvers: sp.GetServices<ExternalSecretResolver>());

                var brain = new BrainId("brain-pv");
                var key = ConnectionKeys.For(brain.Value, "github", "main");
                var recording = new RecordingConnection("github", "main");
                var grains = new FakeGrainFactory(new Dictionary<string, IGrainWithStringKey>(StringComparer.Ordinal));
                var neurons = new AuthorityNeurons(
                    grains,
                    sp,
                    connectionOverride: _ => recording,
                    connectionInboundOverride: _ => recording);
                var binder = new ConnectionSecretBinder(neurons, port, callers: os.Callers);

                using (os.Edge.Enter(os.Edge.Person("alice", "acc-1", brain)))
                {
                    var view = await binder.BindAsync(
                        brain,
                        "github",
                        "main",
                        "pat",
                        "pinvault://github-pat",
                        probe: false,
                        ct: Ct);

                    Assert.Equal(ConnectionStatus.Connected, view.Status);
                    Assert.Equal(secretValue, recording.LastConnectedValue);
                }
            }
            finally
            {
                await server.StopAsync(Ct);
            }
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task SuspendAndUsbYank_ImmediatelyZeroizeAllUnlockedPinVaultBuffers()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var vaultA = new PinnedSecretReceiverVault();
        using var vaultB = new PinnedSecretReceiverVault();
        vaultA.StoreSecret("ci-gate", "secret-token-alpha"u8);
        vaultB.StoreSecret("deploy-key", "secret-token-beta"u8);
        Assert.True(vaultA.IsUnlockedInRam("ci-gate"));
        Assert.True(vaultB.IsUnlockedInRam("deploy-key"));

        // 1. SuspendSecurityCoordinator s2idle freeze zeroizes all unlocked PinVault buffers immediately.
        var tempRoot = Path.Combine(AppContext.BaseDirectory, $"pv-suspend-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var sysPowerPath = Path.Combine(tempRoot, "state");
            await File.WriteAllTextAsync(sysPowerPath, string.Empty, Ct);
            var coordinator = new SuspendSecurityCoordinator(
                bootMode: SovereignBootMode.Installed,
                pinVault: vaultA);

            var outcome = await coordinator.HandleLidStateChangedAsync(
                lidClosed: true,
                externalMonitorDocked: false,
                sysPowerStatePath: sysPowerPath,
                ct: Ct);
            Assert.Equal(LidSleepOutcome.EnteredS2IdleFreezeAndLocked, outcome);
            Assert.False(vaultA.IsUnlockedInRam("ci-gate"));
            Assert.False(vaultB.IsUnlockedInRam("deploy-key"));
            Assert.Null(await vaultA.ResolveAsync(new VaultSecretRef("pinvault://ci-gate"), Ct));
            Assert.Null(await vaultB.ResolveAsync(new VaultSecretRef("pinvault://deploy-key"), Ct));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }

        // 2. Re-populate and verify UsbYankEmergencyKillSwitch zeroizes synchronously.
        vaultA.StoreSecret("ci-gate", "secret-token-gamma"u8);
        Assert.True(vaultA.IsUnlockedInRam("ci-gate"));

        using var ephemeralCustody = new EphemeralRamMasterKeyCustody();
        var poweredOff = false;
        var killSwitch = new UsbYankEmergencyKillSwitch(
            ephemeralCustody,
            "/devices/pci0000:00/0000:00:14.0/usb1/1-2",
            powerOffAction: () => poweredOff = true,
            pinVault: vaultA);

        Assert.True(killSwitch.EvaluateDatagram("ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-2\0\0"u8));
        Assert.True(poweredOff);
        Assert.False(vaultA.IsUnlockedInRam("ci-gate"));
        Assert.Null(await vaultA.ResolveAsync(new VaultSecretRef("pinvault://ci-gate"), Ct));
    }

    [Fact]
    public async Task PinVaultStatusReader_And_DesktopProjection_CombineCliMetadataWithLiveRamZeroSecret()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var vault = new PinnedSecretReceiverVault();
        vault.StoreSecret("ci-gate", "ultra-secret-never-in-ui"u8);

        const string CliJson = """
            {"version":1,"entries":[{"name":"ci-gate","receiver_present":true},{"name":"deploy-key","receiver_present":false},{"name":"legacy","receiver_present":null}]}
            """;

        var reader = new PinVaultStatusReader(
            vault,
            statusJsonReader: _ => Task.FromResult<string?>(CliJson));

        var snapshot = await reader.ReadAsync(Ct);
        Assert.Equal(1, snapshot.Version);
        Assert.Equal(3, snapshot.Entries.Length);

        var ci = Assert.Single(snapshot.Entries, static e => e.Name == "ci-gate");
        Assert.True(ci.ReceiverPresent);
        Assert.True(ci.UnlockedInRam);

        var deploy = Assert.Single(snapshot.Entries, static e => e.Name == "deploy-key");
        Assert.False(deploy.ReceiverPresent);
        Assert.False(deploy.UnlockedInRam);

        var legacy = Assert.Single(snapshot.Entries, static e => e.Name == "legacy");
        Assert.Null(legacy.ReceiverPresent);
        Assert.False(legacy.UnlockedInRam);

        // Zeroizing wipes RAM state immediately in reader snapshot without needing CLI re-poll.
        vault.ZeroizeAll();
        var afterZeroize = await reader.ReadAsync(Ct);
        Assert.All(afterZeroize.Entries, static e => Assert.False(e.UnlockedInRam));

        // Desktop projection serializes zero-secret PinVaultStatusSnapshot cleanly via ShellUiJsonContext.
        vault.StoreSecret("ci-gate", "ultra-secret-never-in-ui"u8);
        var brain = new FakeShellBrain();
        var caller = IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", new BrainId("owner"));
        var result = await AppUiEndpoints.ReadDesktopProjection(brain, "owner", Ct, caller, pinVaultReader: reader);
        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var json = JsonSerializer.Serialize((DesktopShellProjection)valueResult.Value!, ShellUiJsonContext.Default.DesktopShellProjection);

        Assert.Contains("\"pinVault\":", json, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"ci-gate\"", json, StringComparison.Ordinal);
        Assert.Contains("\"unlockedInRam\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ultra-secret-never-in-ui", json, StringComparison.Ordinal);

        // GuestSurface sessions in the same brain must receive PinVault == null (no entry names or RAM state).
        var guestBrain = "try-guest-pinvault";
        var guestCaller = IntoChat.OS.Tests.TestEdge.Authority.Guest(guestBrain, guestBrain, new BrainId(guestBrain));
        var guestResult = await AppUiEndpoints.ReadDesktopProjection(brain, guestBrain, Ct, guestCaller, pinVaultReader: reader);
        var guestValueResult = Assert.IsAssignableFrom<IValueHttpResult>(guestResult);
        var guestProjection = Assert.IsType<DesktopShellProjection>(guestValueResult.Value);
        Assert.Null(guestProjection.PinVault);
    }

    [Fact]
    public void IsAuthorizedUnixPeer_FailsClosedWhenPlatformOrPeerVerificationCannotAttestUid()
    {
        using var _ = PinVaultZeroizationRegistry.EnterIsolatedTestScope();
        using var vault = new PinnedSecretReceiverVault();
        var endpoint = new PinVaultReceiverEndpointSpec(PinVaultReceiverTransportKind.UnixDomainSocket, "/nonexistent/pin-receiver.sock");

        using var dummySocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var denyServer = new PinVaultReceiverServer(vault, endpoint, unixPeerValidator: static _ => false);
        Assert.False(denyServer.IsAuthorizedUnixPeer(dummySocket));

        var defaultServer = new PinVaultReceiverServer(vault, endpoint);
        // A non-Unix socket or non-Linux/macOS/FreeBSD host must never fall back to trusting the peer.
        Assert.False(defaultServer.IsAuthorizedUnixPeer(dummySocket));
    }

    private sealed class DeterministicFido2Token(byte[] deviceSecret) : IFido2HmacSecretProvider
    {
        public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin = default)
        {
            var credId = HMACSHA256.HashData(deviceSecret, Encoding.UTF8.GetBytes($"cred|{rpId}"));
            return new Fido2EnrollmentCredential(credId, credId, "/dev/hidraw0");
        }

        public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin = default)
        {
            byte[] payload = [.. Encoding.UTF8.GetBytes(rpId), .. credentialId, .. salt32];
            return HMACSHA256.HashData(deviceSecret, payload);
        }
    }

    private sealed class FakeShellBrain : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => throw new NotSupportedException($"Optional neuron {typeof(T).Name} not registered.");
        public T Get<T>(string key) where T : class => throw new NotSupportedException($"Optional neuron {typeof(T).Name} not registered.");
    }

    private sealed class FakeGrainFactory(IReadOnlyDictionary<string, IGrainWithStringKey> grains) : IGrainFactory
    {
        public TGrainInterface GetGrain<TGrainInterface>(string primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithStringKey
            => grains.TryGetValue(primaryKey, out var grain) ? (TGrainInterface)grain : throw new KeyNotFoundException(primaryKey);
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(Guid primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithGuidCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(long primaryKey, string keyExtension, string? grainClassNamePrefix = null) where TGrainInterface : IGrainWithIntegerCompoundKey => throw new NotSupportedException();
        public TGrainInterface GetGrain<TGrainInterface>(GrainId grainId) where TGrainInterface : IAddressable => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId) => throw new NotSupportedException();
        public IAddressable GetGrain(GrainId grainId, GrainInterfaceType interfaceType) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, string grainPrimaryKey) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, Guid grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IGrain GetGrain(Type grainInterfaceType, long grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey) => throw new NotSupportedException();
        public IAddressable GetGrain(Type grainInterfaceType, IdSpan grainPrimaryKey, string keyExtension) => throw new NotSupportedException();
        public TGrainObserverInterface CreateObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver => throw new NotSupportedException();
        public void DeleteObjectReference<TGrainObserverInterface>(IGrainObserver obj) where TGrainObserverInterface : IGrainObserver { }
    }

    private sealed class RecordingConnection(string connectorId, string connectionId) : IConnection, IConnectionInbound
    {
        private ConnectionView _view = new(connectorId, connectionId, "pat", ConnectionStatus.Disconnected, "ada", null, null, "Disconnected");
        public string? LastConnectedValue { get; private set; }
        public Task<ConnectionView> Read() => Task.FromResult(_view);
        public Task<ConnectionView> Connect(string authMethodId, string value)
        {
            LastConnectedValue = value;
            _view = _view with { Status = ConnectionStatus.Connected, AuthMethodId = authMethodId, Detail = "Connected" };
            return Task.FromResult(_view);
        }
        public Task<ConnectionView> AcceptGrant(OAuthGrant grant)
        {
            _view = _view with { Status = ConnectionStatus.Connected, AuthMethodId = grant.AuthMethodId, Detail = "Connected" };
            return Task.FromResult(_view);
        }
        public Task<ConnectionView> Probe() => Task.FromResult(_view);
        public Task Disconnect() { _view = _view with { Status = ConnectionStatus.Disconnected }; return Task.CompletedTask; }
        public Task<ConnectionView> Adopt(string authMethodId, string? account) => Task.FromResult(_view);
        public Task<Dictionary<string, SealedSecret>> ExportFor(string brainId) => Task.FromResult(new Dictionary<string, SealedSecret>());
        public Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail) => Task.FromResult(_view);
        public Task ShareInto(string brainId, string app) => Task.CompletedTask;
        public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(false);
        public Task UnshareFrom(string brainId, string app) => Task.CompletedTask;
        public Task ShareWith(string principalId) => Task.CompletedTask;
        public Task<bool> IsSharedWith(string principalId) => Task.FromResult(false);
        public Task UnshareWith(string principalId) => Task.CompletedTask;
    }
}
