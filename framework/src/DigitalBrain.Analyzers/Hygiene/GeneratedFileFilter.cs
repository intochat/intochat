using System;

namespace DigitalBrain.Analyzers.Hygiene;

internal static class GeneratedFileFilter
{
    public static bool IsGeneratedPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) { return false; }
        var normalized = path!.Replace('\\', '/');
        if (normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".AssemblyAttributes.cs", StringComparison.OrdinalIgnoreCase);
    }
}
