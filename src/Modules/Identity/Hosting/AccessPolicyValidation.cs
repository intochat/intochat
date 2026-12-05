using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Modules.Identity.Hosting;

/// <summary>
/// Fail-closed startup verification for access control and grain call filtering.
/// Ensures the silo cannot start with missing or inappropriately disabled access policies or call filters.
/// </summary>
public sealed class AccessPolicyValidation(IServiceProvider services) : IStartupTask, IHostedService
{
    public Task Execute(CancellationToken cancellationToken) => ValidateAsync();

    public Task StartAsync(CancellationToken cancellationToken) => ValidateAsync();

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private Task ValidateAsync()
    {
        // 1. Eagerly initialize presence proof (so local Open hosts mint run/presence on boot) and IBrainAccess check
        _ = services.GetService<IPresenceProof>();
        _ = services.GetService<DigitalBrain.Runtime.Http.Surface.IBrainAccess>();

        // 2. Grain call filter verification (fail closed)
        var grainFilters = services.GetServices<IIncomingGrainCallFilter>().ToArray();
        if (!grainFilters.OfType<SiloAccessCallFilter>().Any())
        {
            throw new InvalidOperationException("Fail-closed security check: SiloAccessCallFilter is not registered as an IIncomingGrainCallFilter on the silo.");
        }

        // 3. The one grant admission path: the AccessGate runs GrantAccessAdmissionStage for every neuron operation (fail closed)
        if (!services.GetServices<DigitalBrain.Access.IAccessAdmissionStage>().OfType<GrantAccessAdmissionStage>().Any())
        {
            throw new InvalidOperationException("Fail-closed security check: GrantAccessAdmissionStage is not registered as an IAccessAdmissionStage.");
        }

        // 4. Grant policy source check (fail closed)
        if (services.GetService<IGrantPolicySource>() is null)
        {
            throw new InvalidOperationException("Fail-closed security check: GrantAccessAdmissionStage is registered but IGrantPolicySource is missing.");
        }

        return Task.CompletedTask;
    }
}
