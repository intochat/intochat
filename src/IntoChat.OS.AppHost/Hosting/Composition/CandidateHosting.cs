using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Aspire.Hosting;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Microsoft.Orleans;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// The isolated candidate runtime for the self-hosting verification loop: a second brain (<c>candidate</c>) and kernel
/// (<c>kernel-candidate</c>) with its own home directory, Orleans cluster id and service id, and a fixed host port (5082) so
/// the stable <c>kernel</c> on :5080 keeps serving the owner's real brain untouched. Registered <c>WithExplicitStart()</c>.
/// </summary>
public static class CandidateHosting
{
    public const string CandidateBrainName = "candidate";
    public const string CandidateKernelName = "kernel-candidate";
    public const string CandidatePortKey = "IntoChatOS:Candidate:Port";
    public const string CandidateEnabledKey = "IntoChatOS:Candidate:Enabled";
    public const int DefaultCandidatePort = 5082;
    public const string CandidateClusterId = "os-candidate";
    public const string CandidateServiceId = "os-candidate";

    /// <summary>Adds the isolated candidate brain + kernel resource bound to a distinct port. Never shares the stable kernel's home or Orleans identity.</summary>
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

        var candidateOs = builder.AddIntoChatOSBrain(CandidateBrainName, new IntoChatOSHostingOptions
        {
            ServiceId = CandidateServiceId,
            ClusterId = CandidateClusterId,
        })
            .WithHosting<OrleansModuleHosting, OrleansOptions>(profile.Orleans)
            .WithHosting<AspireModuleHosting>()
            .WithHttpIdentity();
        candidateOs.Profile = profile;
        // The candidate is headless and runs no heavy local containers; it reads the real owner state never (its own home).
        foreach (var module in new[] { "flutter", "shell", "devices", "artcraft", "playwright", "sandbox", "roslyn", "webtools", "mesh" })
        {
            candidateOs.SetDefaultSetting(LocalRunDefaults.EnabledKey(module), "false");
        }
        candidateOs.SetDefaultSetting($"{DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection("orleans")}:Azurite:Enabled", "false");

        var port = builder.Configuration.GetValue(CandidatePortKey, DefaultCandidatePort);
        var kernel = builder.AddIntoChatKernel(candidateOs.Resource, kernelProjectPath, CandidateKernelName, options)
            .WithExplicitStart();
        foreach (var endpoint in kernel.Resource.Annotations.OfType<EndpointAnnotation>().Where(static e => e.Name == "http"))
        {
            endpoint.Port = port;
            endpoint.IsProxied = true;
        }
        kernel.WithEnvironment("Orleans__ClusterId", CandidateClusterId)
            .WithEnvironment("Orleans__ServiceId", CandidateServiceId)
            .WithEnvironment("IntoChatOS__Candidate", "true")
            .WithEnvironment("IntoChatOS__Candidate__Port", port.ToString(CultureInfo.InvariantCulture));
        var annotation = new CandidateResourceAnnotation(port, CandidateClusterId, CandidateServiceId);
        kernel.WithAnnotation(annotation);
        kernel.WithVerifyCandidateCommand(annotation);
        return kernel;
    }

    public static bool ShouldStartCandidate(IDistributedApplicationBuilder builder)
        => builder.Configuration.GetValue<bool>(CandidateEnabledKey);
}

/// <summary>Marks an isolated candidate kernel resource and the coordinates the verification loop uses to reach it.</summary>
public sealed record CandidateResourceAnnotation(int Port, string ClusterId, string ServiceId) : IResourceAnnotation;
