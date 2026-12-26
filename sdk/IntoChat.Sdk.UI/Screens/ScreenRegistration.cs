using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Sdk.UI;

public sealed record ScreenPackage(
    Type ScreenType,
    string Alias,
    string Title,
    string? Icon = null,
    string? Category = null,
    int Dock = -1,
    AppLaunch Launch = AppLaunch.Windowed);

public static class ScreenRegistrationExtensions
{
    public static IServiceCollection AddScreen<TScreen>(this IServiceCollection services)
        where TScreen : class, IScreen
    {
        ArgumentNullException.ThrowIfNull(services);

        var screenType = typeof(TScreen);
        var attr = screenType.GetCustomAttributes(typeof(ScreenAttribute), inherit: false)
            .OfType<ScreenAttribute>()
            .FirstOrDefault();

        var alias = attr?.Alias ?? screenType.Name;
        var title = attr?.Title ?? screenType.Name;
        var package = new ScreenPackage(
            screenType,
            alias,
            title,
            attr?.Icon,
            attr?.Category,
            attr?.Dock ?? -1,
            attr?.Launch ?? AppLaunch.Windowed);

        services.AddSingleton(package);
        return services;
    }
}
