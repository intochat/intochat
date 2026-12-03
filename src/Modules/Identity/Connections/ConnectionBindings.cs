using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Components;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Callers;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Grants;

namespace IntoChat.OS.Modules.Identity.Connections;

// R146/R155 + R6.3: an app shared into another brain uses a shared connection only as the owner's
// connection (IConnection.IsSharedWith / ShareInto) or standing IOffers record it.
internal sealed class ConnectionBindings(
    AuthorityNeurons neurons,
    IIdentityClient identity,
    ICallerAmbient callers,
    EdgeAuthority edge,
    IServiceProvider? services = null) : IConnectionBindings
{
    public async ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Only an app, or an agent as the assistant, is bound; and only for the person it acts for.
        if (callers.Current is not { } caller || CapabilityGrantPolicy.AppOf(caller) is not { } app || caller.For is not { } person) { return false; }

        var callerBrain = caller.Brain.Value;
        var parsed = ConnectionKeys.Parse(connectionKey);
        var connectionBrain = parsed.BrainId;
        if ((await identity.Membership(callerBrain, person.Principal))?.AccountId != person.Account) { return false; }
        if (await identity.OwnerOfBrain(connectionBrain) is not { } account
            || (await identity.Membership(callerBrain, account.OwnerPrincipalId))?.AccountId != account.AccountId) { return false; }

        // The lookup is the gate's own, made as the kernel in the connection's brain, so the call filter it serves does not
        // evaluate it again under the caller being decided.
        return await edge.AsKernel(new BrainId(connectionBrain), async () =>
        {
            var connection = neurons.Connection(connectionKey);
            var shared = BrainKey.BelongsTo(app, callerBrain)
                ? await connection.IsSharedWith(AppPrincipal.Id(app))
                : await connection.IsSharedInto(callerBrain, app);
            if (shared) { return true; }

            if (services is null) { return false; }
            try
            {
                var offersId = new NeuronId(new BrainId(connectionBrain), "component.offers", IOffers.DefaultKey);
                var offers = SiloNeurons.Get<IOffers>(services, offersId);
                var resource = new NeuronId(new BrainId(connectionBrain), parsed.ConnectorId, $"connection/{parsed.ConnectorId}/{parsed.ConnectionId}");
                return await offers.RoleOf(resource, person.Account, cancellationToken) is not null;
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException)
            {
                return false;
            }
        }).ConfigureAwait(false);
    }
}
