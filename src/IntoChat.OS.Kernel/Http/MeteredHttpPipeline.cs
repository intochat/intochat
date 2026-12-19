using System.Globalization;
using DigitalBrain;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Modules;

namespace IntoChat.OS.Kernel.Http;

public static class MeteredHttpPipeline
{
    public static IServiceCollection AddMeteredHttpPipelines(
        this IServiceCollection services,
        IEnumerable<OsModule> modules)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(modules);

        var registered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            if (module.Type == typeof(OsModule)) { continue; }
            foreach (var need in ModuleManifest.Of(module.Type).Needs)
            {
                if (need.Kind == NeedKind.Http && !string.IsNullOrWhiteSpace(need.Name)
                    && need.TargetNeuronType is null && registered.Add(need.Name))
                {
                    RegisterMeteredClient(services, need.Name, need.BaseAddressSetting, need.RequestsPerMinute ?? 120);
                }
            }
        }

        return services;
    }

    private static void RegisterMeteredClient(IServiceCollection services, string name, string? baseAddressKey, int rpm)
        => _ = services.AddHttpClient(name, (provider, client) =>
        {
            if (!string.IsNullOrWhiteSpace(baseAddressKey)
                && provider.GetService<IConfiguration>()?[baseAddressKey] is { Length: > 0 } rawUri
                && Uri.TryCreate(rawUri, UriKind.Absolute, out var uri))
            {
                client.BaseAddress = uri;
            }

            _ = client.DefaultRequestHeaders.TryAddWithoutValidation(
                "X-IntoChat-RateLimit-RPM", rpm.ToString(CultureInfo.InvariantCulture));
        });
}
