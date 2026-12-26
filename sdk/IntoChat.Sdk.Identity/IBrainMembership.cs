namespace IntoChat.Sdk.Identity;

public interface IBrainMembership
{
    Task<string[]> BrainsOf(string personId, CancellationToken cancellationToken = default);
}
