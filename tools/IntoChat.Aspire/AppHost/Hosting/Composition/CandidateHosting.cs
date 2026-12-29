using System.Globalization;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public static class CandidateHosting
{
    public const string CandidateBrainName = "candidate";
    public const string CandidateKernelName = "kernel-candidate";
    public const string CandidatePortKey = "IntoChatOS:Candidate:Port";
    public const string CandidateEnabledKey = "IntoChatOS:Candidate:Enabled";
    public const int DefaultCandidatePort = 5082;
    public const string CandidateClusterId = "os-candidate";
    public const string CandidateServiceId = "os-candidate";

    private static readonly SoftwareId[] DisabledCandidateSoftware =
    [
        new("intochat", "ui"),
        new("intochat", "ino"),
        new("artcraft", "suite"),
        new("microsoft", "playwright"),
        new("intochat", "mesh"),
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
    {
        var candidateOs = builder.AddIntoChatOSBrain(CandidateBrainName, new IntoChatOSHostingOptions
        {
            ServiceId = CandidateServiceId,
            ClusterId = CandidateClusterId,
        });
        AspireSoftwareProjector.ProjectOrleansSoftware(candidateOs, useAzurite: false);
        KernelGatewayHosting.ConfigureBridge(candidateOs);
        candidateOs.WithHttpIdentity();
        return ApplyCandidateDefaults(candidateOs, profile);
    }

    private static IntoChatOSBuilder ApplyCandidateDefaults(IntoChatOSBuilder candidateOs, DeploymentProfile profile)
    {
        candidateOs.Profile = profile;
        foreach (var software in DisabledCandidateSoftware)
        {
            candidateOs.SetDefaultSetting(SoftwareConfiguration.EnabledKey(software), "false");
        }

        candidateOs.SetDefaultSetting($"{SoftwareConfiguration.Section("microsoft", "orleans")}:Azurite:Enabled", "false");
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
