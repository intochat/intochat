namespace IntoChat.Host.Brains;

public interface IBrainMembership
{
    Task<string[]> BrainsOf(string personId, CancellationToken cancellationToken = default);
}
