using System.Security.Cryptography;
using DigitalBrain.Engine;
using IntoChat.Host.Execution;
using IntoChat.Host.Observability;
using IntoChat.Software;

namespace IntoChat.Host.Provisioning;

public sealed record DiscoveredSoftware(
    SoftwareDescriptor Descriptor,
    string PackageDirectory,
    string ManifestPath);

public sealed class SoftwareProvisioner
{
    public const string ManifestFileName = "package.manifest.json";

    private readonly StageZeroSoftwareLock _lock;
    private readonly ISandboxProvider _sandboxProvider;
    private readonly LocalFlightRecorder? _recorder;

    public SoftwareProvisioner(
        StageZeroSoftwareLock? softwareLock = null,
        ISandboxProvider? sandboxProvider = null,
        LocalFlightRecorder? recorder = null)
    {
        _lock = softwareLock ?? new StageZeroSoftwareLock();
        _sandboxProvider = sandboxProvider ?? new TieredSandboxProvider();
        _recorder = recorder;
    }

    public IReadOnlyList<DiscoveredSoftware> Discover(
        string softwareRootDirectory,
        IReadOnlyDictionary<SoftwareId, SoftwareOverride>? overrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareRootDirectory);
        if (!System.IO.Directory.Exists(softwareRootDirectory)) { return []; }

        var results = new List<DiscoveredSoftware>();
        foreach (var manifestPath in System.IO.Directory.EnumerateFiles(softwareRootDirectory, ManifestFileName, SearchOption.AllDirectories))
        {
            var raw = File.ReadAllBytes(manifestPath);
            var baseDescriptor = SoftwareManifestCodec.DeserializeDescriptor(raw);
            SoftwareOverride? @override = null;
            overrides?.TryGetValue(baseDescriptor.Id, out @override);
            if (@override is { Enabled: false }) { continue; }
            var effective = SoftwareManifestCodec.ApplyOverride(baseDescriptor, @override);
            var packageDir = Path.GetDirectoryName(manifestPath) ?? softwareRootDirectory;
            VerifyIntegrity(effective, packageDir);
            results.Add(new DiscoveredSoftware(effective, packageDir, manifestPath));
        }

        return [.. results.OrderBy(static item => item.Descriptor.Id.FullName, StringComparer.Ordinal)];
    }

    public IReadOnlyList<SoftwareDescriptor> SyncLock(IReadOnlyList<DiscoveredSoftware> discovered)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        var descriptors = discovered.Select(static d => d.Descriptor).ToArray();
        _lock.Write(descriptors);
        return descriptors;
    }

    public static void VerifyIntegrity(SoftwareDescriptor descriptor, string packageDirectory)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        foreach (var binary in descriptor.Binaries)
        {
            if (string.IsNullOrWhiteSpace(binary.Sha256) || Uri.IsWellFormedUriString(binary.UrlOrRelativePath, UriKind.Absolute))
            {
                continue;
            }
            var fullPath = Path.Combine(packageDirectory, binary.UrlOrRelativePath);
            if (!File.Exists(fullPath)) { continue; }
            var actual = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(fullPath)));
            if (!string.Equals(actual, binary.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"SHA-256 mismatch for '{binary.UrlOrRelativePath}' in '{descriptor.Id}'.");
            }
        }
        if (!string.IsNullOrWhiteSpace(descriptor.MerkleRootCid) && descriptor.MerkleRootCid.Trim().Length < 8)
        {
            throw new InvalidDataException($"Invalid MerkleRootCid for '{descriptor.Id}'.");
        }
    }

    public async Task<HostProcessResult> SuperviseMcpProcessAsync(
        SoftwareDescriptor descriptor,
        string worktreeDirectory,
        Uri? loopbackProxyUri = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var mcp = descriptor.Mcp ?? throw new InvalidOperationException($"Software '{descriptor.Id}' has no MCP configuration.");
        if (mcp.Transport != SoftwareMcpTransport.Stdio)
        {
            return new HostProcessResult(0, mcp.CommandOrEndpoint, string.Empty);
        }

        var plan = _sandboxProvider.Resolve(descriptor, worktreeDirectory, loopbackProxyUri, mcp.EnvironmentSecrets);
        var pid = 0;
        var request = new HostProcessRequest(mcp.CommandOrEndpoint, mcp.Arguments)
        {
            WorkingDirectory = plan.WorkingDirectory,
            Environment = plan.Environment,
            KillWithParent = true,
            OnStarted = (startedPid, _) => pid = startedPid,
            OnOutputLine = line => _recorder?.RecordProcessOutput(descriptor.Id.FullName, pid, "stdout", line),
            OnErrorLine = line => _recorder?.RecordProcessOutput(descriptor.Id.FullName, pid, "stderr", line),
        };
        return await HostProcess.RunAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public static KnowledgeMergeReport MergeKnowledgePack(
        IReadOnlyList<ISynapse> currentSynapses,
        IReadOnlyList<WeightedSynapse> incomingSynapses,
        IReadOnlySet<NeuronId>? mountedNeurons = null,
        MergeResolutionPolicy policy = MergeResolutionPolicy.PreferPersonalDelta)
        => KnowledgeMerger.Merge(currentSynapses, incomingSynapses, mountedNeurons, policy: policy);
}
