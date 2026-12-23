namespace IntoChat.Components;

public enum Role
{
    Viewer,

    Editor,
}

public interface IFriendCheck
{
    Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default);
}
