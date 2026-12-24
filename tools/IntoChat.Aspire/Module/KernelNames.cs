namespace IntoChat.Aspire;

internal static class KernelNames
{
    public const string Os = "os";
    public const string Legacy = "OperatingSystem";
    public const string Front = "os-gateway";
    public const string LegacyFront = "OperatingSystem-front";

    public static bool IsKernel(string? name)
        => string.Equals(name, Os, StringComparison.OrdinalIgnoreCase) || string.Equals(name, Legacy, StringComparison.OrdinalIgnoreCase);

    public static bool Same(string? left, string? right)
        => string.Equals(left, right, StringComparison.OrdinalIgnoreCase) || (IsKernel(left) && IsKernel(right));

    public static bool IsInstance(string? name, string role)
        => name is not null && ((role == Os && name == Os)
            || (name.Length == role.Length + 2 && name.StartsWith(role + "-", StringComparison.Ordinal) && char.IsAsciiLetterLower(name[^1])));

    public static bool IsSelfLive(string modelName, string? instanceId, string? self)
        => new[] { modelName, instanceId }
            .OfType<string>()
            .Any(name => BeginsWith(name, Os) || BeginsWith(name, Legacy) || (!string.IsNullOrEmpty(self) && BeginsWith(name, self)));

    private static bool BeginsWith(string name, string kernelBase)
        => name.StartsWith(kernelBase, StringComparison.OrdinalIgnoreCase)
            && (name.Length == kernelBase.Length || name[kernelBase.Length] is '-' or '_' or '.');

    public static string RoleOf(string instance) => instance == Os ? Os : instance[..^2];
}
