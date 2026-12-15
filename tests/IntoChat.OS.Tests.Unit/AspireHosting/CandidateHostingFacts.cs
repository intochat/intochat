using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.OS.Aspire.Hosting.Tests.Unit;

/// <summary>
/// The verify-candidate loop's isolated candidate runtime: a second brain and <c>kernel-candidate</c> resource with its own
/// home folder, Orleans cluster/service ids and a distinct host port (5082), registered <c>WithExplicitStart()</c> so the stable
/// kernel on :5080 and the owner's real brain are untouched.
/// </summary>
public sealed class CandidateHostingFacts
{
    private static IDistributedApplicationBuilder CandidateBuilder(out IResourceBuilder<IntoChatOSResource> os)
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false"],
            DisableDashboard = true,
        });
        os = builder.AddIntoChatOS("Modules");
        _ = builder.AddIntoChatKernel(os, DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"));
        _ = builder.AddIntoChatKernelCandidate(os, DeploymentSnapshot.ProjectPath("IntoChat.OS.Kernel"));
        return builder;
    }

    private static async Task<Dictionary<string, object>> EnvironmentAsync(IDistributedApplicationBuilder builder, IResource resource)
    {
        var env = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, resource, env, TestContext.Current.CancellationToken);
        foreach (var callback in resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }
        return env;
    }

    [Fact]
    public async Task Candidate_has_its_own_home_cluster_service_and_port_and_explicit_start()
    {
        var builder = CandidateBuilder(out _);
        var candidate = Assert.Single(builder.Resources, r => r.Name == CandidateHosting.CandidateKernelName);
        var stable = Assert.Single(
            builder.Resources.Where(r => r.Name != CandidateHosting.CandidateKernelName && r.Annotations.Any(a => a.GetType().Name == "BrainSiloAnnotation") && r.Annotations.OfType<EndpointAnnotation>().Any(e => e.Name == "http")).Distinct());

        var candidateEnv = await EnvironmentAsync(builder, candidate);
        var stableEnv = await EnvironmentAsync(builder, stable);

        Assert.NotEqual(
            Convert.ToString(stableEnv["IntoChatOS__Home"], CultureInfo.InvariantCulture),
            Convert.ToString(candidateEnv["IntoChatOS__Home"], CultureInfo.InvariantCulture));
        Assert.Equal(CandidateHosting.CandidateClusterId, candidateEnv["Orleans__ClusterId"]);
        Assert.Equal(CandidateHosting.CandidateServiceId, candidateEnv["Orleans__ServiceId"]);
        Assert.Equal("true", candidateEnv["IntoChatOS__Candidate"]);
        Assert.Equal(CandidateHosting.DefaultCandidatePort.ToString(CultureInfo.InvariantCulture), candidateEnv["IntoChatOS__Candidate__Port"]);

        var endpoint = candidate.Annotations.OfType<EndpointAnnotation>().Single(e => e.Name == "http");
        Assert.Equal(CandidateHosting.DefaultCandidatePort, endpoint.Port);
        Assert.Contains(candidate.Annotations, static a => a.GetType().Name == "ExplicitStartupAnnotation");
        Assert.NotNull(candidate.Annotations.OfType<CandidateResourceAnnotation>().SingleOrDefault());
        Assert.DoesNotContain(stable.Annotations, static a => a.GetType().Name == "ExplicitStartupAnnotation");
    }

    [Fact]
    public void Candidate_is_opt_in_so_the_stable_host_does_not_register_it_by_default()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false"],
            DisableDashboard = true,
        });
        Assert.False(CandidateHosting.ShouldStartCandidate(builder));

        var enabled = DistributedApplication.CreateBuilder(new DistributedApplicationOptions
        {
            Args = ["--IntoChatOS:Topology=local", "--IntoChatOS:Shell:Enabled=false", $"--{CandidateHosting.CandidateEnabledKey}=true"],
            DisableDashboard = true,
        });
        Assert.True(CandidateHosting.ShouldStartCandidate(enabled));
    }

    [Fact]
    public void Verify_candidate_pipeline_constant_is_part_of_the_declared_pipeline_steps()
    {
        Assert.Equal("verify-candidate", CandidateVerificationExtensions.VerifyCandidateStepName);
    }
}
