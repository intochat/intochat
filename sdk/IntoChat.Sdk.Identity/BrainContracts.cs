using IntoChat.Signals.Watch;

namespace IntoChat.Sdk.Identity;

public interface IIntoChatOSBrains
{
    ISignalWatch Open(string brainId);
}
