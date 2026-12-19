using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Yarp;
using IntoChat.Aspire.Hosting;
using IntoChat.Mesh.Hosting;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Modules.Devices.Aspire.Hosting;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using IntoChat.OS.Modules.Microsoft.Orleans;

namespace IntoChat.OS.Aspire.Hosting;

public sealed class IntoChatKernelOptions
{
    public string? HomeOverride { get; set; }
}

public static class OperatingSystemHosting
{
    public const string KernelBinaryConfigurationKey = "IntoChatOS:KernelBinary";
    public const string KernelBinaryEnvironmentVariable = "INTOCHATOS__KERNEL_BINARY";

    public static IResourceBuilder<IntoChatOSResource> AddIntoChatOS(
        this IDistributedApplicationBuilder builder,
        string name,
        IntoChatOSHostingOptions? hosting = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var profile = DeploymentProfile.From(builder);
        var os = builder.AddIntoChatOSBrain(name, hosting ?? IntoChatOSHostingOptions.Named(builder.Configuration, "os"));
        os.Profile = profile;
        os = os
            .WithHosting<OrleansModuleHosting, OrleansOptions>(profile.Orleans)
            .WithHosting<AspireModuleHosting>()
            .WithHosting<MeshModuleHosting>()
            .WithHttpIdentity();
        if (profile.ShellEnabled && os.ShowsShortNames)
        {
            os = os.WithHosting<FlutterModuleHosting, FlutterModuleOptions>(flutter => flutter.RunDesktopApp());
        }

        return os.Resource;
    }

    public static IResourceBuilder<TResource> WithIntoChatKernel<TResource>(
        this IResourceBuilder<TResource> kernel,
        IResourceBuilder<IntoChatOSResource> os,
        IntoChatKernelOptions? options = null)
        where TResource : IResourceWithEnvironment, IResourceWithEndpoints, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(os);

        var brain = os.Resource.Composition;
        var profile = brain.Profile
            ?? throw new InvalidOperationException("WithIntoChatKernel needs the deployment from builder.AddIntoChatOS(name).");
        var builder = brain.ApplicationBuilder;
        AspireBridgeSecrets.Of(builder.Services).AddSource(() => DevicesHostingExtensions.PresenceTokens(brain));
        var cookieProtection = profile.Cloud ? KernelEndpointHosting.EnsureCookieProtectionContainer(builder, brain) : null;
        var isContainer = kernel.Resource is ContainerResource;
        if (!isContainer)
        {
            KernelEndpointHosting.ConfigureLocalKernelEndpoints(kernel, brain, builder, profile);
        }

        KernelEndpointHosting.ApplyKernelEnvironment(kernel, brain, builder, profile, options, isContainer, cookieProtection);
        kernel.WithAllocatedOrleansPorts();
        return kernel;
    }

    public static IResourceBuilder<YarpResource>? AddIntoChatGateway(this IDistributedApplicationBuilder builder, IResourceBuilder<IntoChatOSResource> os, params IResourceBuilder<IResourceWithEndpoints>[] kernels)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(kernels);

        var profile = os.Resource.Composition.Profile
            ?? throw new InvalidOperationException("AddIntoChatGateway needs the deployment from builder.AddIntoChatOS(name).");
        if (!profile.FrontEnabled || kernels.Length == 0) { return null; }

        var front = AspireModuleHosting.AddFront(
            builder,
            ResourceNames.OsFrontFor(builder),
            ResourceNames.OsRoleFor(builder),
            profile.UiPort,
            kernels.Select(kernel => kernel.GetEndpoint("https")));
        front.WithIconName(ResourceNames.OsGatewayIcon);
        if (builder.ExecutionContext.IsRunMode)
        {
            front.WithRollKernelCommand(builder, [.. kernels.Select(static k => k.Resource.Name)]);
        }

        os.WithShellFront(builder.CreateResourceBuilder<IResourceWithEndpoints>(front.Resource));
        return front;
    }

    internal static void ProjectLocalCheckout<T>(IResourceBuilder<T> silo, IDistributedApplicationBuilder builder)
        where T : IResourceWithEnvironment
        => KernelEndpointHosting.ProjectLocalCheckout(silo, builder);

    internal static string? FindCheckoutRoot(string? startDirectory)
        => KernelEndpointHosting.FindCheckoutRoot(startDirectory);
}
