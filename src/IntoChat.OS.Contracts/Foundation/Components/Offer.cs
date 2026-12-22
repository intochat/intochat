namespace DigitalBrain.Components;

public enum Role
{
    Viewer,

    Editor,
}

public sealed record Offer(NeuronId Resource, string To, Role Role);

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class OfferedAttribute : Attribute;

public interface IFriendCheck
{
    Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default);
}
