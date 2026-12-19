using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

public static class PinVaultProviderRegistry
{
    public static Action<IServiceCollection, IConfiguration?>? Registrar { get; private set; }

    public static void Register(Action<IServiceCollection, IConfiguration?> registrar)
        => Registrar = registrar ?? throw new ArgumentNullException(nameof(registrar));
}
