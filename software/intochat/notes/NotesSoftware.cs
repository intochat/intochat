using IntoChat.Software.Notes.Contracts;
using IntoChat.Capabilities;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Notes.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Notes;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class NotesSoftware : ISoftware<NotesOptions, NotesOptionsValidator>
{
    public const string ManifestName = "notes";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Notes",
        Description = "Notes and ambient/meeting recorder with >=20s auto-memory indexing and <20s ephemeral dictation.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(NotesSoftware),
        NeuronTypes = [typeof(NotesRecorder), typeof(NotesScreen)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(INotesRecorder).Assembly,
        Provides = [new CapabilityId("notes", 1)],
        ProvidedCapabilities = ["notes.record", "notes.dictate", "notes.upsert"],
    };

    public static void BindOptions(NotesOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(NotesScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(NotesScreen), static () => NotesScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(NotesScreen));
        services.AddScreen<NotesScreen>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, NotesSettingsContributor>());
    }
}
