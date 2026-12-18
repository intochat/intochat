using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Mesh.Hosting;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Release;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.AppHost;

/// <summary>
/// Fluent <c>IAW</c>-style Aspire cockpit builder separating pure <c>DigitalBrain</c> cognitive declarations
/// from <c>IntoChat.OS.Host</c> deployment commands (<c>deploy-usb</c>, <c>boot-os-vm</c>, and explicit-start 2-brain Mesh labs).
/// </summary>
public sealed class DigitalBrainAspireCockpit
{
    private readonly IDistributedApplicationBuilder _builder;
    private readonly IntoChatOSHostingOptions? _hosting;
    private IResourceBuilder<IntoChatOSResource>? _os;
    private AIProfile _profile;

    public DigitalBrainAspireCockpit(
        IDistributedApplicationBuilder builder,
        string name,
        AIProfile initialProfile,
        IntoChatOSHostingOptions? hosting = null)
    {
        _builder = builder;
        Name = name;
        _profile = initialProfile;
        _hosting = hosting;
    }

    public string Name { get; }

    public IResourceBuilder<IntoChatOSResource> Os => _os ??= BuildOs();

    public AIProfile EffectiveProfile => _profile;

    public ModelCard? FastModel { get; private set; }

    public ModelCard? BalancedModel { get; private set; }

    public ModelCard? ReasoningModel { get; private set; }

    public ModelCard? CompassModel { get; private set; }

    public DigitalBrainAspireCockpit WithFast(ModelCard model)
    {
        FastModel = model;
        ApplyRole(ModelRole.Fast, model);
        return this;
    }

    public DigitalBrainAspireCockpit WithBalanced(ModelCard model)
    {
        BalancedModel = model;
        ApplyRole(ModelRole.Chat, model);
        return this;
    }

    public DigitalBrainAspireCockpit WithReasoning(ModelCard model)
    {
        ReasoningModel = model;
        ApplyRole(ModelRole.Think, model);
        return this;
    }

    public DigitalBrainAspireCockpit WithCompass(ModelCard embeddingModel)
    {
        CompassModel = embeddingModel;
        ApplyRole(ModelRole.Embed, embeddingModel);
        return this;
    }

    private void ApplyRole(ModelRole role, ModelCard card)
    {
        if (_os is not null)
        {
            throw new InvalidOperationException($"Configure AI model roles before accessing '{nameof(Os)}'.");
        }

        _profile = _profile.With(role, card);
    }

    private IResourceBuilder<IntoChatOSResource> BuildOs()
        => _builder.AddIntoChatOS(Name, _profile, _hosting);
}

public static class FluentCockpitHostingExtensions
{
    public static DigitalBrainAspireCockpit AddDigitalBrain(
        this IDistributedApplicationBuilder builder,
        string name,
        AIProfile? baseProfile = null,
        IntoChatOSHostingOptions? hosting = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new DigitalBrainAspireCockpit(builder, name, baseProfile ?? AIProfile.SovereignJarvis, hosting);
    }

    public static IResourceBuilder<TResource> WithSovereignDeveloperCommands<TResource>(
        this IResourceBuilder<TResource> kernel,
        string usbDriveRoot = @"F:\IntoChat")
        where TResource : IResource
    {
        ArgumentNullException.ThrowIfNull(kernel);

        kernel.WithCommand(
            name: "deploy-usb",
            displayName: "Deploy Portable USB (F:\\)",
            executeCommand: async context =>
            {
                if (!SovereignHome.IsPathOnRemovableDrive(usbDriveRoot))
                {
                    return CommandResults.Failure($"Removable USB drive '{usbDriveRoot}' is not mounted or is not a Removable volume.");
                }

                var release = context.Services.GetRequiredService<ISovereignRelease>();
                var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
                context.Logger.LogInformation("Publishing Native AOT Portable IntoChat OS to {UsbTarget}...", usbDriveRoot);
                var exitCode = await release.PublishPortableUsbAsync(usbDriveRoot, repoRoot, context.CancellationToken).ConfigureAwait(false);
                return exitCode == 0
                    ? CommandResults.Success()
                    : CommandResults.Failure($"dotnet publish exited with code {exitCode}.");
            },
            commandOptions: new CommandOptions
            {
                IconName = "UsbStick",
                Description = "Publishes Native AOT Desktop & Kernel directly onto the removable USB drive.",
            });

        kernel.WithCommand(
            name: "boot-os-vm",
            displayName: "Boot Sovereign OS QEMU VM",
            executeCommand: async context =>
            {
                var release = context.Services.GetRequiredService<ISovereignRelease>();
                var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
                var spec = await release.PrepareBootVmAsync(
                    repoRoot,
                    SovereignBootMode.Ephemeral,
                    "x86_64",
                    gpuPassthroughBdf: null,
                    context.CancellationToken).ConfigureAwait(false);
                var args = release.PreviewBootVmArguments(spec);
                return CommandResults.Success(JsonSerializer.Serialize(new
                {
                    command = args[0],
                    arguments = args.Skip(1).ToArray(),
                    spec.OsImagePath,
                    spec.BootMode,
                }));
            },
            commandOptions: new CommandOptions
            {
                IconName = "Desktop",
                Description = "Prepares the Sovereign OS image inside QEMU motherboard emulation and returns the QEMU command line.",
            });
        return kernel;
    }

    public static IResourceBuilder<ExecutableResource> AddExplicitPeerFriendBrain(
        this IDistributedApplicationBuilder builder,
        string name = "peer-friend",
        int httpPort = 5320,
        int meshPort = 7444)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var peerHome = Path.Combine(Path.GetTempPath(), $"intochat-aspire-{name}");
        return builder.AddExecutable(
                name,
                "dotnet",
                workingDirectory: Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "IntoChat.OS.Kernel")),
                args: ["run", "--no-launch-profile"])
            .WithHttpEndpoint(port: httpPort, name: "http", env: "PORT")
            .WithEnvironment("ASPNETCORE_URLS", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"http://127.0.0.1:{httpPort}"))
            .WithEnvironment("IntoChatOS__Topology", "local")
            .WithEnvironment("IntoChatOS__Home", peerHome)
            .WithSovereignMesh(meshPort: meshPort)
            .WithOtlpExporter()
            .WithExplicitStart();
    }
}
