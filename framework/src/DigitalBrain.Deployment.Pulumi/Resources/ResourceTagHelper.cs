using Pulumi;

namespace DigitalBrain.Deployment.Pulumi;

internal static class ResourceTagHelper
{
    public static InputMap<string> ToInputMap(IReadOnlyDictionary<string, string>? tags)
    {
        var map = new InputMap<string>();
        if (tags is null)
        {
            return map;
        }

        foreach (var (key, value) in tags)
        {
            if (!string.IsNullOrWhiteSpace(key) && value is not null)
            {
                map.Add(key, value);
            }
        }

        return map;
    }
}
