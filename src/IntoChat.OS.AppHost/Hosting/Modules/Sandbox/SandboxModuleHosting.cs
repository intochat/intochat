using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class SandboxModuleHosting : IIntoChatOSModuleHosting
{
    public const string ModuleName = "sandbox";
    public static readonly string ResourceName = ResourceNames.Child(ModuleName, "worker");
    public static readonly string SkillVerifierResourceName = ResourceNames.Child(ModuleName, "skill-verifier");
    private const string LegacyResourceName = "sandbox";
    internal const string ImageName = "intochat-os-sandbox";
    internal const string ImageTag = "local";
    private const string SandboxProject = "src/IntoChat.OS.Sandbox/IntoChat.OS.Sandbox.csproj";
    private static readonly SemaphoreSlim PublishGate = new(1, 1);

    public ModuleId Module { get; } = new(ModuleName);

    public void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (brain.ApplicationBuilder.Configuration[$"{ModuleConfiguration.ModuleSection(ModuleName)}:Enabled"] == "false"
            || RepositoryRoot.Find() is not { } repoRoot)
        {
            return;
        }

        var projectPath = Path.Combine(repoRoot, SandboxProject);
        if (!File.Exists(projectPath))
        {
            return;
        }

        var enrollKey = ResolveEnrollKey(brain);
        var sandbox = CreateSandboxContainer(brain, enrollKey);
        if (!brain.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            brain.ApplicationBuilder.Eventing.Subscribe<BeforeResourceStartedEvent>(
                sandbox.Resource,
                (_, ct) => PublishContainerImageAsync(repoRoot, projectPath, ct));
        }

        var skillVerifier = SkillVerifierHosting.Create(brain, repoRoot, sandbox, enrollKey);
        brain.AddProjection(new SandboxKernelProjection(sandbox, skillVerifier, enrollKey));
    }

    internal static HostProcessRequest CreatePublishRequest(string repoRoot, string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var rid = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var sandboxArtifacts = Path.Combine(repoRoot, "artifacts", "sandbox-container");
        return new HostProcessRequest("dotnet",
        [
            "publish", projectPath, "-c", "Release", "-r", rid, "--no-self-contained", "/t:PublishContainer",
            "-p:EnableSdkContainerSupport=true", "-p:CodeGraphRefresh=false", "-p:DebugType=none",
            $"-p:ArtifactsPath={sandboxArtifacts}", "--nologo",
        ])
        { WorkingDirectory = repoRoot };
    }

    private static string ResolveEnrollKey(IntoChatOSBuilder brain)
    {
        var configured = brain.ApplicationBuilder.Configuration[$"{ModuleConfiguration.ModuleOptionsSection(ModuleName)}:EnrollKey"];
        return string.IsNullOrWhiteSpace(configured) ? Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) : configured;
    }

    private static IResourceBuilder<ContainerResource> CreateSandboxContainer(IntoChatOSBuilder brain, string enrollKey)
        => brain.ApplicationBuilder
            .AddContainer(brain.ChildName(ModuleName, "worker", LegacyResourceName), ImageName, ImageTag)
            .WithImagePullPolicy(ImagePullPolicy.Never)
            .WithDeveloperCertificateTrust(false)
            .WithCertificateTrustScope(CertificateTrustScope.None)
            .WithoutHttpsCertificate()
            .WithHttpEndpoint(targetPort: 8080, name: "http")
            .WithHttpHealthCheck("/health")
            .WithEnvironment("HOME", "/tmp")
            .WithEnvironment("SANDBOX_ENROLL_KEY", enrollKey)
            .WithContainerRuntimeArgs(
                "--read-only",
                "--cap-drop=ALL",
                "--security-opt=no-new-privileges:true",
                "--memory=512m",
                "--cpus=1.0",
                "--tmpfs",
                "/tmp:rw,noexec,nosuid,size=64m",
                "--add-host",
                "host.docker.internal:host-gateway")
            .WithParentRelationship(brain.GetOrAddModuleNode(ModuleName));

    private static async Task PublishContainerImageAsync(string repoRoot, string projectPath, CancellationToken ct)
    {
        await PublishGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await HostProcess.RunAsync(CreatePublishRequest(repoRoot, projectPath), ct).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Building sandbox container image '{ImageName}:{ImageTag}' failed (exit {result.ExitCode}).\n{result.Error}\n{result.Output}");
            }
        }
        finally
        {
            PublishGate.Release();
        }
    }

    private sealed class SandboxKernelProjection(
        IResourceBuilder<ContainerResource> sandbox,
        IResourceBuilder<DotnetProjectResource>? skillVerifier,
        string enrollKey)
        : IntoChatOSModuleProjection
    {
        private bool _boundKernelUrl;

        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            var optionsPrefix = ModuleConfiguration.ModuleOptionsSection(new ModuleId(ModuleName));
            builder
                .WithEnvironment(ModuleConfiguration.EnvironmentName(optionsPrefix, "Url"), sandbox.GetEndpoint("http"))
                .WithEnvironment(ModuleConfiguration.EnvironmentName(optionsPrefix, "EnrollKey"), enrollKey);

            if (skillVerifier is not null)
            {
                builder.WithEnvironment(
                    ModuleConfiguration.EnvironmentName(optionsPrefix, "SkillVerifierUrl"),
                    skillVerifier.GetEndpoint("http"));
            }

            if (!_boundKernelUrl && builder.Resource is IResourceWithEndpoints kernel)
            {
                _boundKernelUrl = true;
                var kernelHttp = kernel.GetEndpoint("http");
                var instance = sandbox.ApplicationBuilder.CreateResourceBuilder(kernelHttp.Resource);
                sandbox.WithReference(kernelHttp)
                    .WaitFor(instance)
                    .WithEnvironment("SANDBOX_KERNEL_URL", kernelHttp);
            }
        }
    }
}
