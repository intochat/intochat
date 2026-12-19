using Aspire.Hosting.ApplicationModel;
using IntoChat.OS.Aspire.Hosting;

namespace IntoChat.OS.Modules.Flutter.Aspire.Hosting;

public static class ShellHostingExtensions
{
    internal const string PresenceDefinesArgPrefix = "--dart-define-from-file=";
    internal const string PresenceDefineName = "INTOCHAT_PRESENCE_TOKEN";

    public static IntoChatOSModuleBuilder<FlutterModuleHosting> RunDesktopApp(
        this IntoChatOSModuleBuilder<FlutterModuleHosting> module,
        Action<FlutterHostOptions>? configure = null)
        => ConfigureFlutterHost(module, FlutterHostKind.Window, configure);

    public static IntoChatOSModuleBuilder<FlutterModuleHosting> RunWebApp(
        this IntoChatOSModuleBuilder<FlutterModuleHosting> module,
        Action<FlutterHostOptions>? configure = null)
        => ConfigureFlutterHost(module, FlutterHostKind.Web, configure);

    public static IntoChatOSBuilder WithShellFront(this IntoChatOSBuilder brain, IResourceBuilder<IResourceWithEndpoints> front)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(front);
        brain.GetOrAddState(static b => new ShellHostingState(b), out _).BindFront(front);
        return brain;
    }

    public static IResourceBuilder<IntoChatOSResource> WithShellFront(
        this IResourceBuilder<IntoChatOSResource> os,
        IResourceBuilder<IResourceWithEndpoints> front)
    {
        ArgumentNullException.ThrowIfNull(os);
        os.Resource.Composition.WithShellFront(front);
        return os;
    }

    internal static string ResolveFlutterWorkingDirectory(string appHostDirectory, string? configured)
        => ShellHostingState.ResolveFlutterWorkingDirectory(appHostDirectory, configured);

    internal static string? TryGetPresenceToken(IntoChatOSBuilder? brain)
        => brain is not null && brain.TryGetState<ShellHostingState>(out var state) && state.HasShellHost
            ? state.PresenceToken
            : null;

    private static IntoChatOSModuleBuilder<FlutterModuleHosting> ConfigureFlutterHost(
        IntoChatOSModuleBuilder<FlutterModuleHosting> module,
        FlutterHostKind kind,
        Action<FlutterHostOptions>? configure)
    {
        ArgumentNullException.ThrowIfNull(module);
        var options = new FlutterHostOptions();
        if (kind == FlutterHostKind.Web)
        {
            options.DeviceTarget = ShellNames.DefaultWebDeviceTarget;
        }

        FlutterHostOptions.Overlay(options, module.IntoChatOSBuilder.ApplicationBuilder.Configuration);
        options.Kind = kind;
        configure?.Invoke(options);
        module.GetOrAddProjection(static brain => new ShellHostingState(brain)).EnsureFlutterHost(kind, options);
        return module;
    }
}
