using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Microsoft.Orleans;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public static class CandidateHosting
{
    public const string CandidateBrainName = "candidate";
    public const string CandidateKernelName = "kernel-candidate";
    public const string CandidatePortKey = "IntoChatOS:Candidate:Port";
    public const string CandidateEnabledKey = "IntoChatOS:Candidate:Enabled";
    public const int DefaultCandidatePort = 5082;
    public const string CandidateClusterId = "os-candidate";
    public const string CandidateServiceId = "os-candidate";

    private static readonly string[] DisabledCandidateModules =
    [
        "flutter", "devices", "artcraft", "playwright", "mesh",
    ];

    public static IResourceBuilder<ExecutableResource> AddIntoChatKernelCandidate(
        this IDistributedApplicationBuilder builder,
        IResourceBuilder<IntoChatOSResource> os,
        string kernelProjectPath,
        IntoChatKernelOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentException.ThrowIfNullOrWhiteSpace(kernelProjectPath);

        var profile = os.Resource.Composition.Profile
            ?? throw new InvalidOperationException("AddIntoChatKernelCandidate needs the deployment from builder.AddIntoChatOS(name).");
        var candidateOs = ConfigureCandidateBrain(builder, profile);
        var port = builder.Configuration.GetValue(CandidatePortKey, DefaultCandidatePort);
        var kernel = builder.AddIntoChatKernel(candidateOs.Resource, kernelProjectPath, CandidateKernelName, options)
            .WithExplicitStart();
        BindCandidatePortAndEnvironment(kernel, port);
        var annotation = new CandidateResourceAnnotation(port, CandidateClusterId, CandidateServiceId);
        kernel.WithAnnotation(annotation);
        kernel.WithVerifyCandidateCommand(annotation);
        return kernel;
    }

    public static bool ShouldStartCandidate(IDistributedApplicationBuilder builder)
        => builder.Configuration.GetValue<bool>(CandidateEnabledKey);

    private static IntoChatOSBuilder ConfigureCandidateBrain(IDistributedApplicationBuilder builder, DeploymentProfile profile)
        => ApplyCandidateDefaults(builder.AddIntoChatOSBrain(CandidateBrainName, new IntoChatOSHostingOptions
        {
            ServiceId = CandidateServiceId,
            ClusterId = CandidateClusterId,
        })
            .WithHosting<OrleansModuleHosting, OrleansOptions>(profile.Orleans)
            .WithHosting<AspireModuleHosting>()
            .WithHttpIdentity(), profile);

    private static IntoChatOSBuilder ApplyCandidateDefaults(IntoChatOSBuilder candidateOs, DeploymentProfile profile)
    {
        candidateOs.Profile = profile;
        foreach (var module in DisabledCandidateModules)
        {
            candidateOs.SetDefaultSetting(LocalRunDefaults.EnabledKey(module), "false");
        }

        candidateOs.SetDefaultSetting($"{ModuleConfiguration.ModuleOptionsSection("orleans")}:Azurite:Enabled", "false");
        return candidateOs;
    }

    private static void BindCandidatePortAndEnvironment(IResourceBuilder<ExecutableResource> kernel, int port)
    {
        foreach (var endpoint in kernel.Resource.Annotations.OfType<EndpointAnnotation>().Where(static e => e.Name == "http"))
        {
            endpoint.Port = port;
            endpoint.IsProxied = true;
        }

        kernel.WithEnvironment("Orleans__ClusterId", CandidateClusterId)
            .WithEnvironment("Orleans__ServiceId", CandidateServiceId)
            .WithEnvironment("IntoChatOS__Candidate", "true")
            .WithEnvironment("IntoChatOS__Candidate__Port", port.ToString(CultureInfo.InvariantCulture))
            .WithEnvironment("IntoChatOS__Home", Path.Combine(Path.GetTempPath(), "intochat-candidate-home"));
    }
}

public sealed record CandidateResourceAnnotation(int Port, string ClusterId, string ServiceId) : IResourceAnnotation;
