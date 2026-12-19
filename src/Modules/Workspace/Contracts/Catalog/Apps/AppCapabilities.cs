using DigitalBrain.Capabilities;

namespace IntoChat.OS.Modules.Apps;

public static class AppCapabilities
{
    public static bool Satisfies(IEnumerable<string>? provided, string required)
    {
        if (!CapabilityId.TryParse(required, out var need)) { return false; }
        foreach (var declared in provided ?? [])
        {
            var text = declared.Contains('@', StringComparison.Ordinal) ? declared : declared + "@1";
            if (CapabilityId.TryParse(text, out var offered) && offered.Satisfies(need)) { return true; }
        }
        return false;
    }
}
