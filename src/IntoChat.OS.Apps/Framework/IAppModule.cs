using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Framework;

/// <summary>
/// Native-AOT-safe compile-time contract for standardized IntoChat OS apps:
/// every app exposes a single <see cref="AppBundle"/>, a concrete screen type,
/// and the brain neuron contracts it orchestrates.
/// </summary>
public interface IAppModule
{
    string AppId { get; }
    AppBundle Bundle { get; }
    Type ScreenType { get; }
    Type[] RequiredNeurons { get; }
}

/// <summary>
/// Startup guard verifying every registered <see cref="IAppModule"/> has a non-empty
/// bundle and screen type, preventing dead launcher tiles ("This app view is unavailable").
/// </summary>
public static class AppRegistryValidator
{
    public static int ValidateModules(IEnumerable<IAppModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            if (string.IsNullOrWhiteSpace(module.AppId))
            {
                throw new InvalidOperationException($"AppModule '{module.GetType().Name}' has an empty AppId.");
            }
            if (!seen.Add(module.AppId))
            {
                throw new InvalidOperationException($"Duplicate AppModule registration for '{module.AppId}'.");
            }
            ArgumentNullException.ThrowIfNull(module.Bundle);
            ArgumentNullException.ThrowIfNull(module.ScreenType);
        }

        return seen.Count;
    }
}
