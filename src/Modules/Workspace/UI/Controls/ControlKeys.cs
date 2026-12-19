using DigitalBrain;

namespace IntoChat.OS.Modules.UI.Controls;

internal static class ControlKeys
{
    internal static string Of(NeuronId id)
    {
        var slash = id.Key.LastIndexOf('/');
        return slash < 0 ? id.Key : id.Key[(slash + 1)..];
    }
}
