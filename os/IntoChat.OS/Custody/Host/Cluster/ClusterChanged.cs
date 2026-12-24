namespace IntoChat.Host.Cluster;

[Signal("orleans.cluster.changed")]
public sealed record ClusterChanged(ClusterSnapshot Snapshot) : DigitalBrain.Signal;
