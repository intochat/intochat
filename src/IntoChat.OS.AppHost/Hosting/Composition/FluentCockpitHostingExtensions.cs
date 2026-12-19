using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using IntoChat.Mesh.Hosting;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Release;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.AppHost;

internal sealed record BootVmPreviewPayload(string Command, string[] Arguments, string OsImagePath, SovereignBootMode BootMode);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BootVmPreviewPayload))]
internal sealed partial class CockpitJsonContext : JsonSerializerContext;

public sealed class DigitalBrainAspireCockpit(
    IDistributedApplicationBuilder builder,
    string name,
    AIProfile initialProfile,
    IntoChatOSHostingOptions? hosting = null)
{
    private IResourceBuilder<IntoChatOSResource>? _os;
    private AIProfile _profile = initialProfile;

    public string Name { get; } = name;
    public IResourceBuilder<IntoChatOSResource> Os => _os ??= builder.AddIntoChatOS(Name, _profile, hosting);
    public AIProfile EffectiveProfile => _profile;
    public ModelCard? FastModel { get; private set; }
    public ModelCard? BalancedModel { get; private set; }
    public ModelCard? ReasoningModel { get; private set; }
    public ModelCard? CompassModel { get; private set; }

    public DigitalBrainAspireCockpit WithFast(ModelCard model) => SetModel(model, ModelRole.Fast, m => FastModel = m);
    public DigitalBrainAspireCockpit WithBalanced(ModelCard model) => SetModel(model, ModelRole.Chat, m => BalancedModel = m);
    public DigitalBrainAspireCockpit WithReasoning(ModelCard model) => SetModel(model, ModelRole.Think, m => ReasoningModel = m);
    public DigitalBrainAspireCockpit WithCompass(ModelCard embeddingModel) => SetModel(embeddingModel, ModelRole.Embed, m => CompassModel = m);

    private DigitalBrainAspireCockpit SetModel(ModelCard model, ModelRole role, Action<ModelCard> assign)
    {
        if (_os is not null)
        {
            throw new InvalidOperationException($"Configure AI model roles before accessing '{nameof(Os)}'.");
        }

        assign(model);
        _profile = _profile.With(role, model);
        return this;
    }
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
        kernel.WithCommand("deploy-usb", "Deploy Portable USB (F:\\)", context => DeployUsbAsync(context, usbDriveRoot),
            new CommandOptions { IconName = "UsbStick", Description = "Publishes Native AOT Desktop & Kernel directly onto the removable USB drive." });
        kernel.WithCommand("boot-os-vm", "Boot Sovereign OS QEMU VM", BootOsVmAsync,
            new CommandOptions { IconName = "Desktop", Description = "Prepares the Sovereign OS image inside QEMU motherboard emulation and returns the QEMU command line." });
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
        return builder.AddExecutable(name, "dotnet", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "IntoChat.OS.Kernel")), ["run", "--no-launch-profile"])
            .WithHttpEndpoint(port: httpPort, name: "http", env: "PORT")
            .WithEnvironment("ASPNETCORE_URLS", string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{httpPort}"))
            .WithEnvironment("IntoChatOS__Topology", "local")
            .WithEnvironment("IntoChatOS__Home", peerHome)
            .WithSovereignMesh(meshPort: meshPort)
            .WithEnvironment("IntoChatOS__Modules__ai__Options__Telemetry__EnableSensitiveData", builder.ExecutionContext.IsRunMode ? "true" : "false")
            .WithEnvironment("OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT", builder.ExecutionContext.IsRunMode ? "true" : "false")
            .WithOtlpExporter()
            .WithExplicitStart();
    }

    private static async Task<ExecuteCommandResult> DeployUsbAsync(ExecuteCommandContext context, string usbDriveRoot)
    {
        if (!SovereignHome.IsPathOnRemovableDrive(usbDriveRoot))
        {
            return CommandResults.Failure($"Removable USB drive '{usbDriveRoot}' is not mounted or is not a Removable volume.");
        }

        var release = context.Services.GetRequiredService<ISovereignRelease>();
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        context.Logger.LogInformation("Publishing Native AOT Portable IntoChat OS to {UsbTarget}...", usbDriveRoot);
        var exitCode = await release.PublishPortableUsbAsync(usbDriveRoot, repoRoot, context.CancellationToken).ConfigureAwait(false);
        return exitCode == 0 ? CommandResults.Success() : CommandResults.Failure($"dotnet publish exited with code {exitCode}.");
    }

    private static async Task<ExecuteCommandResult> BootOsVmAsync(ExecuteCommandContext context)
    {
        var release = context.Services.GetRequiredService<ISovereignRelease>();
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var spec = await release.PrepareBootVmAsync(repoRoot, SovereignBootMode.Ephemeral, "x86_64", null, context.CancellationToken).ConfigureAwait(false);
        var args = release.PreviewBootVmArguments(spec);
        return CommandResults.Success(JsonSerializer.Serialize(new BootVmPreviewPayload(args[0], [.. args.Skip(1)], spec.OsImagePath, spec.BootMode), CockpitJsonContext.Default.BootVmPreviewPayload));
    }
}
