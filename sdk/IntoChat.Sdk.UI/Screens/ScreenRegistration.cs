using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Sdk.UI.Screens;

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
