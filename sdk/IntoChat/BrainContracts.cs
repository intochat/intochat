using IntoChat.Signals.Watch;

namespace IntoChat.Host.Brains;

public interface IIntoChatOSBrains
{
    ISignalWatch Open(string brainId);
}
