using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Access;
namespace IntoChat.Sdk.Identity.Friends;

public enum Role
{
    Viewer,

    Editor,
}

public interface IFriendCheck
{
    Task<bool> IsFriend(BrainId owner, string account, CancellationToken ct = default);
}
