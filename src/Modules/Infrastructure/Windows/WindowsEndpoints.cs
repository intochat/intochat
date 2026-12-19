using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.Sdk;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Windows;

internal sealed record WindowsRootInput(string? Path);

internal sealed record WindowsFolderGrantInput(
    string? AppKey,
    string? Slot,
    string? HostPath,
    FolderAccess Access = FolderAccess.Read,
    bool Enabled = true);

internal sealed record WindowsDeviceResponse(string MachineId, string MachineName);

internal sealed record WindowsThisPcInfo(bool Supported, string? MachineId, string? MachineName, bool Connected);

internal sealed record WindowsFoldersResponse(WindowsFolderGrant[] Grants, WindowsThisPcInfo ThisPc, string? DefaultDownloadsPath);

internal sealed record WindowsErrorResponse(string Error);

internal static class WindowsEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/windows").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        group.MapGet("/device", ([FromServices] MachineId thisMachine) =>
            OperatingSystem.IsWindows()
                ? Results.Ok(new WindowsDeviceResponse(thisMachine.Value, Environment.MachineName))
                : Results.NotFound());
        group.MapGet("/{machineId}/roots", (string machineId, [FromServices] MachineId thisMachine, [FromServices] IServiceProvider grains) =>
            WithMachine(machineId, thisMachine, grains, async machine => Results.Ok(await machine.Roots().ConfigureAwait(false))));
        group.MapPost("/{machineId}/roots/allow", (string machineId, WindowsRootInput input, [FromServices] MachineId thisMachine, [FromServices] IServiceProvider grains) =>
            ChangeRootAsync(machineId, input, thisMachine, grains, allow: true));
        group.MapPost("/{machineId}/roots/revoke", (string machineId, WindowsRootInput input, [FromServices] MachineId thisMachine, [FromServices] IServiceProvider grains) =>
            ChangeRootAsync(machineId, input, thisMachine, grains, allow: false));
        group.MapGet("/folders", GetFoldersAsync);
        group.MapPost("/folders/grants", GrantFolderAsync);
        group.MapDelete("/folders/grants/{appKey}", RevokeFolderGrantsAsync);
    }

    private static async Task<IResult> GetFoldersAsync(
        [FromServices] MachineId thisMachine,
        [FromServices] IOptions<WindowsOptions> options,
        [FromServices] IServiceProvider grains,
        LocalWindowsDeviceBootstrap? bootstrap = null,
        CancellationToken cancellationToken = default)
    {
        var brainId = BrainScope.CurrentId();
        if (OperatingSystem.IsWindows() && options.Value.AutoEnrollThisPc && bootstrap is not null)
        {
            await bootstrap.EnsureEnrolledAsync(brainId, cancellationToken).ConfigureAwait(false);
        }
        var grants = await SiloNeurons.Get<IWindowsFolderGateway>(grains, IWindowsFolderGateway.Key(brainId))
            .ListGrantsAsync(cancellationToken).ConfigureAwait(false);
        var connected = OperatingSystem.IsWindows() && (await SiloNeurons.Get<IConnection>(grains,
            ConnectionKeys.IdFor(ConnectionKeys.For(brainId, WindowsModule.ManifestName, thisMachine.Value))).Read().ConfigureAwait(false)).Status == ConnectionStatus.Connected;
        var pc = new WindowsThisPcInfo(
            OperatingSystem.IsWindows(),
            OperatingSystem.IsWindows() ? thisMachine.Value : null,
            OperatingSystem.IsWindows() ? Environment.MachineName : null,
            connected);
        return Results.Ok(new WindowsFoldersResponse(grants, pc, OperatingSystem.IsWindows() ? options.Value.ResolveDefaultDownloadsPath() : null));
    }

    private static async Task<IResult> GrantFolderAsync(
        WindowsFolderGrantInput input,
        [FromServices] IServiceProvider grains,
        [FromServices] IIdentityClient? identityClient = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.AppKey) || string.IsNullOrWhiteSpace(input.Slot) || string.IsNullOrWhiteSpace(input.HostPath))
        {
            return Results.BadRequest(new WindowsErrorResponse("AppKey, Slot, and HostPath are required."));
        }

        var brainId = BrainScope.CurrentId();
        var gateway = SiloNeurons.Get<IWindowsFolderGateway>(grains, IWindowsFolderGateway.Key(brainId));
        try
        {
            var grant = new WindowsFolderGrant(input.AppKey.Trim(), input.Slot.Trim(), input.HostPath.Trim(), input.Access, input.Enabled);
            await gateway.GrantSlotAsync(grant, cancellationToken).ConfigureAwait(false);
            var grants = await gateway.ListGrantsAsync(cancellationToken).ConfigureAwait(false);
            await SyncAuthorityGrantAsync(brainId, grant.AppKey, grants, identityClient, cancellationToken).ConfigureAwait(false);
            return Results.Ok(grants);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return Results.BadRequest(new WindowsErrorResponse(error.Message));
        }
    }

    private static async Task SyncAuthorityGrantAsync(
        string brainId, string appKey, WindowsFolderGrant[] grants, IIdentityClient? identityClient, CancellationToken ct)
    {
        if (identityClient is null) { return; }
        var hasEnabled = Array.Exists(grants, e => e.Enabled && string.Equals(e.AppKey, appKey, StringComparison.OrdinalIgnoreCase));
        if (hasEnabled)
        {
            var tuple = Grant.Tuple($"brain:{brainId}", $"app:{appKey}", FolderTarget(brainId), GrantRelations.Run) with
            {
                Id = FolderAuthorityGrantId(brainId, appKey),
            };
            await identityClient.GrantAsOwner(brainId, tuple).WaitAsync(ct).ConfigureAwait(false);
            return;
        }
        await identityClient.RevokeAsOwner(brainId, FolderAuthorityGrantId(brainId, appKey)).WaitAsync(ct).ConfigureAwait(false);
    }

    private static async Task<IResult> RevokeFolderGrantsAsync(
        string appKey,
        [FromServices] IServiceProvider grains,
        [FromServices] IIdentityClient? identityClient = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(appKey)) { return Results.BadRequest(new WindowsErrorResponse("AppKey is required.")); }
        var brainId = BrainScope.CurrentId();
        var gateway = SiloNeurons.Get<IWindowsFolderGateway>(grains, IWindowsFolderGateway.Key(brainId));
        await gateway.RevokeAppAsync(appKey, cancellationToken).ConfigureAwait(false);
        if (identityClient is not null)
        {
            await identityClient.RevokeAsOwner(brainId, FolderAuthorityGrantId(brainId, appKey)).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        return Results.Ok(await gateway.ListGrantsAsync(cancellationToken).ConfigureAwait(false));
    }

    private static string FolderAuthorityGrantId(string brainId, string appKey)
        => $"windows-folder:{brainId}:{appKey.Trim().ToLowerInvariant()}";

    private static string FolderTarget(string brainId)
        => $"{IWindowsFolderGateway.TypeName}/{brainId}/{IWindowsFolderGateway.DefaultKey}";

    private static Task<IResult> ChangeRootAsync(string machineId, WindowsRootInput input, MachineId thisMachine, IServiceProvider grains, bool allow)
        => WithMachine(machineId, thisMachine, grains, async machine =>
        {
            if (string.IsNullOrWhiteSpace(input.Path) || !Path.IsPathFullyQualified(input.Path))
            {
                return Results.BadRequest(new WindowsErrorResponse("Enter a full folder path on the connected Windows computer."));
            }
            try
            {
                if (allow) { await machine.AllowRoot(input.Path).ConfigureAwait(false); }
                else { await machine.RevokeRoot(input.Path).ConfigureAwait(false); }
                return Results.Ok(await machine.Roots().ConfigureAwait(false));
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(new WindowsErrorResponse("The folder is unavailable on the connected Windows computer."));
            }
        });

    private static async Task<IResult> WithMachine(string machineId, MachineId thisMachine, IServiceProvider grains, Func<IWindows, Task<IResult>> action)
    {
        if (!OperatingSystem.IsWindows() || machineId != thisMachine.Value) { return Results.NotFound(); }
        var key = ConnectionKeys.For(BrainScope.CurrentId(), "windows", machineId);
        if ((await SiloNeurons.Get<IConnection>(grains, ConnectionKeys.IdFor(key)).Read().ConfigureAwait(false)).Status != ConnectionStatus.Connected)
        {
            return Results.Conflict(new WindowsErrorResponse("Connect this Windows computer before choosing allowed folders."));
        }
        return await action(SiloNeurons.Get<IWindows>(grains, key)).ConfigureAwait(false);
    }
}
