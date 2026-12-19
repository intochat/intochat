using Azure;
using Azure.ResourceManager.AppContainers;
using Azure.ResourceManager.AppContainers.Models;

namespace IntoChat.OS.Modules.Microsoft.Azure;

internal sealed class ArmRevisions(ContainerAppResource app) : AppRevisions
{
    public override async Task<IReadOnlyList<AppRevision>> List(CancellationToken ct)
    {
        List<AppRevision> revisions = [];
        await foreach (var revision in app.GetContainerAppRevisions().GetAllAsync(cancellationToken: ct))
        {
            revisions.Add(new AppRevision(revision.Data.Name, revision.Data.IsActive == true, revision.Data.Replicas ?? 0));
        }

        return revisions;
    }

    public override async Task Deactivate(string name, CancellationToken ct)
        => await (await app.GetContainerAppRevisionAsync(name, ct)).Value.DeactivateRevisionAsync(ct);

    public override async Task Activate(string name, CancellationToken ct)
        => await (await app.GetContainerAppRevisionAsync(name, ct)).Value.ActivateRevisionAsync(ct);

    public override async Task<(string? Latest, string? LatestReady)> Heads(CancellationToken ct)
    {
        var data = (await app.GetAsync(ct)).Value.Data;
        return (data.LatestRevisionName, data.LatestReadyRevisionName);
    }

    public override async Task EnsureMultipleMode(CancellationToken ct)
    {
        var current = (await app.GetAsync(ct)).Value.Data;
        if (current.Configuration?.ActiveRevisionsMode == ContainerAppActiveRevisionsMode.Multiple)
        {
            return;
        }

        var patch = new ContainerAppData(current.Location)
        {
            Configuration = new ContainerAppConfiguration { ActiveRevisionsMode = ContainerAppActiveRevisionsMode.Multiple },
        };
        _ = await app.UpdateAsync(WaitUntil.Completed, patch, ct);
    }

    public override Task SetTrafficToLatest(CancellationToken ct)
        => SetTraffic(new ContainerAppRevisionTrafficWeight { IsLatestRevision = true, Weight = 100 }, ct);

    public override Task SetTrafficToRevision(string revisionName, CancellationToken ct)
        => SetTraffic(new ContainerAppRevisionTrafficWeight { RevisionName = revisionName, Weight = 100 }, ct);

    private async Task SetTraffic(ContainerAppRevisionTrafficWeight weight, CancellationToken ct)
    {
        var current = (await app.GetAsync(ct)).Value.Data;
        if (current.Configuration?.Ingress is null)
        {
            return;
        }

        var ingress = new ContainerAppIngressConfiguration();
        ingress.Traffic.Add(weight);
        var patch = new ContainerAppData(current.Location) { Configuration = new ContainerAppConfiguration { Ingress = ingress } };
        _ = await app.UpdateAsync(WaitUntil.Completed, patch, ct);
    }
}
