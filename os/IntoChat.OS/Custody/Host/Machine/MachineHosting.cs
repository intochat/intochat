using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Machine;

public static class MachineHosting
{
    public const string IdFileKey = "IntoChatOS:Machine:IdFile";

    public static IServiceCollection AddMachineId(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(provider => new MachineId(IdFile(
            provider.GetService<IConfiguration>()?[IdFileKey], provider.GetRequiredService<SovereignHome>())));
        return services;
    }

    internal static string IdFile(string? configured, SovereignHome sovereignHome)
    {
        if (!string.IsNullOrWhiteSpace(configured)) { return configured; }
        if (sovereignHome.IsInMemory) { return Path.Combine(sovereignHome.RootPath, "machine-id"); }
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntoChatOS", "machine-id");
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS()) { return Path.Combine(home, "Library", "Application Support", "IntoChatOS", "machine-id"); }
        var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(string.IsNullOrWhiteSpace(data) ? Path.Combine(home, ".local", "share") : data, "intochat-os", "machine-id");
    }
}
