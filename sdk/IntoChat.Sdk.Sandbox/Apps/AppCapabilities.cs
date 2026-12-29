using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;

namespace IntoChat.Sdk.Sandbox.Apps;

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
