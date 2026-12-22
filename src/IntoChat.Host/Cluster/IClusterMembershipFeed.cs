namespace IntoChat.Host.Cluster;

public interface IClusterMembershipFeed
{
    ClusterSnapshot Current { get; }
    IAsyncDisposable Subscribe(Func<ClusterSnapshot?, Task> changed);
}
